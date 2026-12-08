using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Wetterdaten für einen Ort, zusammengesetzt aus freien, amtlichen Quellen.
///
/// Haupquelle ist Bright Sky (https://brightsky.dev), eine freie JSON-Schnittstelle auf die
/// offenen Daten des Deutschen Wetterdienstes: MOSMIX-Punktvorhersage (stündlich, rund 10 Tage),
/// die Messwerte der nächstgelegenen DWD-Station, die amtlichen DWD-Warnungen und das
/// Regenradar (RADOLAN, 5-Minuten-Schritte). Kein Schlüssel nötig.
/// Für den groben Trend nach Tag 10 kommt Open-Meteo dazu (ausdrücklich als zweite Quelle
/// gekennzeichnet, weil es ein anderes Modell ist).
///
/// Wie bei den Nachrichten: gemeinsamer Zwischenspeicher für alle Besucher, und wenn ein
/// Anbieter nicht antwortet, bleibt der letzte Stand stehen statt einer Fehlerseite.
/// </summary>
public static class Wetter
{
    private const double Ttl = 600;              // 10 Minuten Zwischenspeicher je Ort
    private const int VorhersageTage = 10;       // so weit reicht MOSMIX
    private const int TrendTage = 16;            // Open-Meteo, davon zeigen wir den Rest nach Tag 10

    private static readonly HttpClient Http = ErzeugeClient();
    private static readonly ConcurrentDictionary<string, (double Ts, Bericht Daten)> Cache = new();
    private static readonly JsonSerializerOptions Schreibweise = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static HttpClient ErzeugeClient()
    {
        // Das Regenradar liefert nur mit gzip/br, deshalb die automatische Entpackung.
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("BlueprintHub/1.0 (+https://blueprinthub.org)");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    private static double Jetzt() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    // ---- Datensätze, die als JSON zur Seite gehen (kurze Namen: die Stundenliste ist lang) ----

    public record Station(string Name, double? Entfernung, double? Hoehe);

    public record Messwert(string Zeit, double? T, double? Wind, double? Boe, int? Richtung,
        int? Feuchte, double? Druck, int? Sicht, int? Wolken, string? Zustand, double? Regen60);

    public record Stunde(string Z, double? T, double? N, int? P, double? W, double? B, int? C, string? S, int? So);

    public record Warnung(string Titel, string Text, string? Anweisung, string Schwere, string? Von, string? Bis);

    public record Radar(string Start, int[] Werte);

    public record Trendtag(string D, double? Min, double? Max, double? N, int? P);

    public record Bericht(double Breite, double Laenge, Station? Station, Messwert? Jetzt,
        List<Stunde> Stunden, List<Warnung> Warnungen, Radar? Radar, List<Trendtag> Trend,
        string Abgerufen, bool Veraltet, string? Hinweis);

    /// <summary>Holt alles für einen Ort. Wirft nicht: im Zweifel kommt ein Bericht mit Hinweis zurück.</summary>
    public static async Task<Bericht> HolenAsync(double breite, double laenge, CancellationToken ct = default)
    {
        // Auf drei Nachkommastellen gerundet (gut 100 m) – sonst wäre der Zwischenspeicher wirkungslos.
        var schluessel = $"{Math.Round(breite, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)}," +
                         $"{Math.Round(laenge, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        if (Cache.TryGetValue(schluessel, out var treffer) && Jetzt() - treffer.Ts < Ttl)
            return treffer.Daten;

        var heute = DateTime.UtcNow.Date;
        var ortsteil = $"lat={Z(breite)}&lon={Z(laenge)}";
        var vorhersage = HolenJsonAsync($"https://api.brightsky.dev/weather?{ortsteil}" +
            $"&date={heute:yyyy-MM-dd}&last_date={heute.AddDays(VorhersageTage - 1):yyyy-MM-dd}", ct);
        var aktuell = HolenJsonAsync($"https://api.brightsky.dev/current_weather?{ortsteil}", ct);
        var warnungen = HolenJsonAsync($"https://api.brightsky.dev/alerts?{ortsteil}", ct);
        var radar = HolenJsonAsync($"https://api.brightsky.dev/radar?{ortsteil}&distance=2000&format=plain", ct);
        var trend = HolenJsonAsync("https://api.open-meteo.com/v1/forecast?" +
            $"latitude={Z(breite)}&longitude={Z(laenge)}&forecast_days={TrendTage}&timezone=UTC" +
            "&daily=temperature_2m_max,temperature_2m_min,precipitation_sum,precipitation_probability_max", ct);
        await Task.WhenAll(vorhersage, aktuell, warnungen, radar, trend);

        var stunden = StundenLesen(vorhersage.Result);
        if (stunden.Count == 0)
        {
            // Der DWD-Teil fehlt: lieber den alten Stand zeigen als gar nichts.
            if (treffer.Daten is not null)
                return treffer.Daten with { Veraltet = true, Hinweis = "Die Wetterdaten sind gerade nicht erreichbar – angezeigt wird der letzte bekannte Stand." };
            return new Bericht(breite, laenge, null, null, new(), new(), null, new(),
                DateTimeOffset.UtcNow.ToString("o"), false,
                "Die Wetterdaten sind gerade nicht erreichbar. Bitte später noch einmal versuchen.");
        }

        var bericht = new Bericht(breite, laenge,
            StationLesen(aktuell.Result) ?? StationLesen(vorhersage.Result),
            MesswertLesen(aktuell.Result), stunden,
            WarnungenLesen(warnungen.Result), RadarLesen(radar.Result), TrendLesen(trend.Result),
            DateTimeOffset.UtcNow.ToString("o"), false, null);
        Cache[schluessel] = (Jetzt(), bericht);
        return bericht;
    }

    public static string AlsJson(Bericht b) => JsonSerializer.Serialize(b, Schreibweise);

    private static string Z(double wert) => wert.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonElement?> HolenJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            using var antwort = await Http.GetAsync(url, ct);
            if (!antwort.IsSuccessStatusCode) return null;
            await using var strom = await antwort.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(strom, cancellationToken: ct);
            return doc.RootElement.Clone();
        }
        catch (Exception)
        {
            return null;   // Ein fehlendes Teilstück macht den Bericht nicht wertlos.
        }
    }

    // ---- Auswertung der einzelnen Antworten -------------------------------------------------

    private static double? Zahl(JsonElement e, string feld) =>
        e.TryGetProperty(feld, out var w) && w.ValueKind == JsonValueKind.Number ? w.GetDouble() : null;

    private static int? Ganz(JsonElement e, string feld) =>
        Zahl(e, feld) is { } d ? (int)Math.Round(d) : null;

    private static string? Text(JsonElement e, string feld) =>
        e.TryGetProperty(feld, out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() : null;

    private static List<Stunde> StundenLesen(JsonElement? antwort)
    {
        var liste = new List<Stunde>();
        if (antwort is not { } a || !a.TryGetProperty("weather", out var w) || w.ValueKind != JsonValueKind.Array)
            return liste;
        foreach (var s in w.EnumerateArray())
        {
            var zeit = Text(s, "timestamp");
            if (zeit is null) continue;
            liste.Add(new Stunde(zeit, Zahl(s, "temperature"), Zahl(s, "precipitation"),
                Ganz(s, "precipitation_probability"), Zahl(s, "wind_speed"), Zahl(s, "wind_gust_speed"),
                Ganz(s, "cloud_cover"), Text(s, "icon") ?? Text(s, "condition"), Ganz(s, "sunshine")));
        }
        return liste;
    }

    private static Station? StationLesen(JsonElement? antwort)
    {
        if (antwort is not { } a || !a.TryGetProperty("sources", out var q) || q.ValueKind != JsonValueKind.Array) return null;
        foreach (var s in q.EnumerateArray())
        {
            var name = Text(s, "station_name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            return new Station(Hübsch(name), Zahl(s, "distance") is { } d ? Math.Round(d / 1000.0, 1) : null, Zahl(s, "height"));
        }
        return null;
    }

    /// <summary>DWD schreibt Stationsnamen in Großbuchstaben; das liest sich schlecht.</summary>
    private static string Hübsch(string name)
    {
        var teile = name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", teile.Select(t => t.Length > 1
            ? char.ToUpperInvariant(t[0]) + t[1..]
            : t.ToUpperInvariant()));
    }

    private static Messwert? MesswertLesen(JsonElement? antwort)
    {
        if (antwort is not { } a || !a.TryGetProperty("weather", out var w) || w.ValueKind != JsonValueKind.Object) return null;
        var zeit = Text(w, "timestamp");
        if (zeit is null) return null;
        return new Messwert(zeit, Zahl(w, "temperature"),
            Zahl(w, "wind_speed_30") ?? Zahl(w, "wind_speed_10") ?? Zahl(w, "wind_speed_60"),
            Zahl(w, "wind_gust_speed_30") ?? Zahl(w, "wind_gust_speed_60"),
            Ganz(w, "wind_direction_30") ?? Ganz(w, "wind_direction_10"),
            Ganz(w, "relative_humidity"), Zahl(w, "pressure_msl"), Ganz(w, "visibility"),
            Ganz(w, "cloud_cover"), Text(w, "icon") ?? Text(w, "condition"), Zahl(w, "precipitation_60"));
    }

    private static List<Warnung> WarnungenLesen(JsonElement? antwort)
    {
        var liste = new List<Warnung>();
        if (antwort is not { } a || !a.TryGetProperty("alerts", out var w) || w.ValueKind != JsonValueKind.Array)
            return liste;
        foreach (var s in w.EnumerateArray())
        {
            var titel = Text(s, "headline_de") ?? Text(s, "event_de");
            if (string.IsNullOrWhiteSpace(titel)) continue;
            liste.Add(new Warnung(titel, Text(s, "description_de") ?? "", Text(s, "instruction_de"),
                Text(s, "severity") ?? "minor", Text(s, "onset"), Text(s, "expires")));
        }
        return liste;
    }

    /// <summary>Regenradar: je 5-Minuten-Schritt der Wert über dem Ort, in Hundertstel Millimetern.</summary>
    private static Radar? RadarLesen(JsonElement? antwort)
    {
        if (antwort is not { } a || !a.TryGetProperty("radar", out var r) || r.ValueKind != JsonValueKind.Array) return null;
        string? start = null;
        var werte = new List<int>();
        foreach (var schritt in r.EnumerateArray())
        {
            if (!schritt.TryGetProperty("precipitation_5", out var gitter) || gitter.ValueKind != JsonValueKind.Array) continue;
            var zeilen = gitter.EnumerateArray().ToList();
            if (zeilen.Count == 0) continue;
            // Größter Wert im kleinen Gitter um den Ort: ein Schauer daneben ist auch gleich da.
            var hoechst = 0;
            foreach (var zeile in zeilen)
                foreach (var zelle in zeile.EnumerateArray())
                    if (zelle.ValueKind == JsonValueKind.Number) hoechst = Math.Max(hoechst, zelle.GetInt32());
            start ??= Text(schritt, "timestamp");
            werte.Add(hoechst);
        }
        return start is null || werte.Count == 0 ? null : new Radar(start, werte.ToArray());
    }

    private static List<Trendtag> TrendLesen(JsonElement? antwort)
    {
        var liste = new List<Trendtag>();
        if (antwort is not { } a || !a.TryGetProperty("daily", out var d) || d.ValueKind != JsonValueKind.Object)
            return liste;
        if (!d.TryGetProperty("time", out var zeiten) || zeiten.ValueKind != JsonValueKind.Array) return liste;
        var tage = zeiten.EnumerateArray().Select(x => x.GetString()).ToList();
        var max = Spalte(d, "temperature_2m_max");
        var min = Spalte(d, "temperature_2m_min");
        var regen = Spalte(d, "precipitation_sum");
        var wahrscheinlich = Spalte(d, "precipitation_probability_max");
        for (var i = 0; i < tage.Count; i++)
        {
            if (tage[i] is not { } tag) continue;
            liste.Add(new Trendtag(tag, Wert(min, i), Wert(max, i), Wert(regen, i),
                Wert(wahrscheinlich, i) is { } p ? (int)Math.Round(p) : null));
        }
        return liste;

        static List<double?> Spalte(JsonElement d, string feld) =>
            d.TryGetProperty(feld, out var s) && s.ValueKind == JsonValueKind.Array
                ? s.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? (double?)x.GetDouble() : null).ToList()
                : new List<double?>();

        static double? Wert(List<double?> spalte, int i) => i < spalte.Count ? spalte[i] : null;
    }
}
