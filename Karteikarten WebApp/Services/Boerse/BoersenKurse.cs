using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Stammdaten eines Wertpapiers (aus Yahoo Finance).</summary>
public sealed record BoersenMeta(
    string Symbol, string Name, string Currency, double Div, string Exchange, string Type,
    double? Start, double? End, int PriceHint, double? W52h, double? W52l,
    // Zeitzone der Börse („Europe/Berlin“) – daran hängt, welcher Kalendertag eine Tageskerze ist
    // (BoersenZeitachse).
    string? Zeitzone = null);

/// <summary>Ein Kurs-Schnappschuss in Handelswährung.</summary>
public sealed record BoersenPreis(double Price, double? PrevClose, double? Time);

/// <summary>1-Minuten-Kerze. Pseudo = aktueller Kurs (verschiebt „lastChecked“ nicht).</summary>
public readonly record struct Kerze(double Ts, double Open, double High, double Low, double Close, bool Pseudo = false);

/// <summary>Kurs für die Oberfläche (Feldnamen wie im Börsenspiel-JavaScript).</summary>
public sealed class Kurs
{
    public string Symbol { get; init; } = "";
    public string? Name { get; init; }
    public string? Currency { get; init; }
    public string? Exchange { get; init; }
    public string? Type { get; init; }
    public double? Price { get; init; }
    public double? PrevClose { get; init; }
    public double? Change { get; init; }
    public double? ChangePct { get; init; }
    public double? Time { get; init; }
    public bool Open { get; init; }
    public double? Start { get; init; }
    public double? End { get; init; }
    public double Fx { get; init; } = 1;
    public double? PriceBase { get; init; }
    public int PriceHint { get; init; } = 2;
    public double? W52h { get; init; }
    public double? W52l { get; init; }
    public string? Error { get; init; }
}

/// <summary>Der Kursdienst ist wegen zu vieler Anfragen gesperrt (HTTP 429).</summary>
public sealed class KursdienstPause(string nachricht) : Exception(nachricht);

/// <summary>Holt Kurse, Charts und Suchergebnisse bei Yahoo Finance – mit Zwischenspeicher
/// für alle Nutzer gemeinsam und einer Pause bei Rate-Limits.</summary>
public static partial class BoersenKurse
{
    private const string Basis = "https://query1.finance.yahoo.com";
    private const double PreisTtl = 15;
    private const double MetaTtl = 3600;

    private static readonly HttpClient Http = ErzeugeClient();
    private static readonly ConcurrentDictionary<string, (double Ts, BoersenMeta Meta)> MetaCache = new();
    private static readonly ConcurrentDictionary<string, (double Ts, BoersenPreis Preis)> PreisCache = new();
    private static readonly ConcurrentDictionary<string, (double Ts, List<Kerze> Kerzen)> KerzenCache = new();
    private static readonly ConcurrentDictionary<string, (double Ts, double Kurs)> FxCache = new();
    private static readonly object PauseSperre = new();
    private static double _pauseBis;
    private static int _pauseStufe;

    private static readonly Dictionary<string, (string Waehrung, double Teiler)> Untereinheiten = new()
    {
        ["GBp"] = ("GBP", 100), ["GBX"] = ("GBP", 100), ["ZAc"] = ("ZAR", 100), ["ILA"] = ("ILS", 100),
    };

    public static readonly Dictionary<string, string> ChartIntervalle = new()
    {
        ["1d"] = "5m", ["5d"] = "15m", ["1mo"] = "60m", ["6mo"] = "1d", ["ytd"] = "1d", ["1y"] = "1d", ["5y"] = "1wk", ["max"] = "1mo",
    };

    private static HttpClient ErzeugeClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    public static double Jetzt() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    [GeneratedRegex(@"^[A-Z0-9.\-=^_]{1,24}$")]
    private static partial Regex SymbolMuster();

    /// <summary>Prüft ein Kürzel (z. B. SAP.DE, BTC-EUR, ^GDAXI) und gibt es groß geschrieben zurück.</summary>
    public static string SymbolPruefen(string? s)
    {
        var sym = (s ?? "").Trim().ToUpperInvariant();
        if (sym.Length == 0) throw new ArgumentException("Kein Wertpapier gewählt");
        if (!SymbolMuster().IsMatch(sym)) throw new ArgumentException("Ungültiges Kürzel");
        return sym;
    }

    public static int PauseSekunden()
    {
        var rest = _pauseBis - Jetzt();
        return rest > 0 ? (int)rest : 0;
    }

    internal static async Task<JsonElement> HoleJsonAsync(string url)
    {
        var rest = PauseSekunden();
        if (rest > 0)
            throw new KursdienstPause($"Kursdienst bremst gerade (zu viele Anfragen) – neuer Versuch in {rest} s");
        using var antwort = await Http.GetAsync(url);
        if (antwort.StatusCode == HttpStatusCode.TooManyRequests)
        {
            int warte;
            lock (PauseSperre)
            {
                _pauseStufe = Math.Min(_pauseStufe + 1, 4);
                warte = Math.Min(60 * (1 << (_pauseStufe - 1)), 600);
                _pauseBis = Jetzt() + warte;
            }
            throw new KursdienstPause($"Kursdienst bremst gerade (zu viele Anfragen) – neuer Versuch in {warte} s");
        }
        if (antwort.StatusCode == HttpStatusCode.NotFound)
            throw new ArgumentException("Wertpapier nicht gefunden");
        // Etwa ein Zeitraum vor dem Börsengang. Das ist kein Ausfall, ein neuer Versuch hilft nicht.
        if (antwort.StatusCode == HttpStatusCode.BadRequest)
            throw new ArgumentException("Für diesen Zeitraum gibt es keine Kurse");
        if (!antwort.IsSuccessStatusCode)
            throw new InvalidOperationException("Kursdienst nicht erreichbar");
        _pauseStufe = 0;
        await using var strom = await antwort.Content.ReadAsStreamAsync();
        using var doc = await JsonDocument.ParseAsync(strom);
        return doc.RootElement.Clone();
    }

    private static double? Zahl(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static async Task<JsonElement> ChartRohAsync(string sym, string intervall, string zeitraum)
    {
        var d = await HoleJsonAsync($"{Basis}/v8/finance/chart/{Uri.EscapeDataString(sym)}?interval={intervall}&range={zeitraum}&includePrePost=false");
        if (d.TryGetProperty("chart", out var chart) && chart.TryGetProperty("result", out var res)
            && res.ValueKind == JsonValueKind.Array && res.GetArrayLength() > 0)
            return res[0];
        throw new ArgumentException($"Keine Kursdaten für {sym}");
    }

    private static readonly ConcurrentDictionary<string, (double Ts, List<(double Ex, double Betrag)> Liste)> DivCache = new();

    /// <summary>Dividenden des letzten Jahres je Aktie (Ex-Tag, Betrag in der Handelswährung). 6 Std. zwischengespeichert.</summary>
    public static async Task<List<(double Ex, double Betrag)>> DividendenAsync(string sym)
    {
        var jetzt = Jetzt();
        if (DivCache.TryGetValue(sym, out var c) && jetzt - c.Ts < 6 * 3600) return c.Liste;
        var d = await HoleJsonAsync($"{Basis}/v8/finance/chart/{Uri.EscapeDataString(sym)}?interval=1d&range=1y&events=div");
        var liste = new List<(double, double)>();
        if (d.TryGetProperty("chart", out var chart) && chart.TryGetProperty("result", out var res)
            && res.ValueKind == JsonValueKind.Array && res.GetArrayLength() > 0)
        {
            var r = res[0];
            var (_, teiler) = Einheit(r.TryGetProperty("meta", out var m) ? Text(m, "currency") : null);
            if (r.TryGetProperty("events", out var ev) && ev.TryGetProperty("dividends", out var divs) && divs.ValueKind == JsonValueKind.Object)
                foreach (var e in divs.EnumerateObject())
                    if (Zahl(e.Value, "date") is double ex && Zahl(e.Value, "amount") is double betrag && betrag > 0)
                        liste.Add((ex, betrag / teiler));
        }
        liste.Sort();
        DivCache[sym] = (jetzt, liste);
        return liste;
    }

    private static (string, double) Einheit(string? waehrung)
    {
        var w = string.IsNullOrEmpty(waehrung) ? "EUR" : waehrung;
        return Untereinheiten.TryGetValue(w, out var u) ? u : (w, 1.0);
    }

    private static BoersenMeta MetaLesen(string sym, JsonElement m)
    {
        var (waehrung, div) = Einheit(Text(m, "currency"));
        JsonElement regulaer = default;
        if (m.ValueKind == JsonValueKind.Object && m.TryGetProperty("currentTradingPeriod", out var tp))
            tp.TryGetProperty("regular", out regulaer);
        var h = Zahl(m, "fiftyTwoWeekHigh");
        var l = Zahl(m, "fiftyTwoWeekLow");
        return new BoersenMeta(
            Text(m, "symbol") ?? sym,
            Text(m, "longName") ?? Text(m, "shortName") ?? sym,
            waehrung, div,
            Text(m, "fullExchangeName") ?? Text(m, "exchangeName") ?? "",
            Text(m, "instrumentType") ?? "",
            Zahl(regulaer, "start"), Zahl(regulaer, "end"),
            (int)(Zahl(m, "priceHint") ?? 2),
            h > 0 ? h / div : null, l > 0 ? l / div : null,
            Text(m, "exchangeTimezoneName"));
    }

    private static void PreisAusMeta(string sym, JsonElement m, double div, double jetzt, bool ueberschreiben)
    {
        var preis = Zahl(m, "regularMarketPrice");
        if (preis is null) return;
        var vortag = Zahl(m, "chartPreviousClose") ?? Zahl(m, "previousClose");
        var p = new BoersenPreis(preis.Value / div, vortag / div, Zahl(m, "regularMarketTime"));
        if (ueberschreiben) PreisCache[sym] = (jetzt, p);
        else PreisCache.TryAdd(sym, (jetzt, p));
    }

    public static async Task<BoersenMeta> MetaAsync(string sym, bool erzwingen = false)
    {
        var jetzt = Jetzt();
        var vorhanden = MetaCache.TryGetValue(sym, out var c);
        // Handelszeiten ändern sich täglich → nach Ablauf der Handelsperiode neu holen.
        if (vorhanden && !erzwingen && jetzt - c.Ts < MetaTtl
            && !(c.Meta.End is double ende && jetzt > ende + 60 && jetzt - c.Ts > 600))
            return c.Meta;
        JsonElement r;
        try { r = await ChartRohAsync(sym, "1d", "1d"); }
        catch when (vorhanden) { return c.Meta; }
        var m = r.TryGetProperty("meta", out var mm) ? mm : default;
        var meta = MetaLesen(sym, m);
        MetaCache[sym] = (jetzt, meta);
        PreisAusMeta(sym, m, meta.Div, jetzt, ueberschreiben: false);
        return meta;
    }

    /// <summary>Kurse mehrerer Symbole über den Spark-Endpunkt (max. 20 je Aufruf).</summary>
    public static async Task<Dictionary<string, BoersenPreis>> PreiseAsync(IEnumerable<string> symbole)
    {
        var liste = symbole.Distinct().ToList();
        var jetzt = Jetzt();
        var noetig = liste.Where(s => !PreisCache.TryGetValue(s, out var c) || jetzt - c.Ts > PreisTtl).ToList();
        for (var i = 0; i < noetig.Count; i += 20)
        {
            var teil = noetig.Skip(i).Take(20).ToList();
            JsonElement d;
            try
            {
                d = await HoleJsonAsync($"{Basis}/v8/finance/spark?symbols={string.Join(",", teil.Select(Uri.EscapeDataString))}&range=1d&interval=5m");
            }
            catch { continue; }
            foreach (var s in teil)
            {
                if (!d.TryGetProperty(s, out var v) || v.ValueKind != JsonValueKind.Object) continue;
                var div = MetaCache.TryGetValue(s, out var mc) ? mc.Meta.Div : 1.0;
                var schluss = new List<double>();
                double? letzteZeit = null;
                if (v.TryGetProperty("close", out var cl) && cl.ValueKind == JsonValueKind.Array)
                {
                    var zeiten = v.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.Array ? ts : default;
                    var n = 0;
                    foreach (var x in cl.EnumerateArray())
                    {
                        if (x.ValueKind == JsonValueKind.Number)
                        {
                            schluss.Add(x.GetDouble());
                            if (zeiten.ValueKind == JsonValueKind.Array && n < zeiten.GetArrayLength() && zeiten[n].ValueKind == JsonValueKind.Number)
                                letzteZeit = zeiten[n].GetDouble();
                        }
                        n++;
                    }
                }
                var preis = Zahl(v, "fulldayPrice") ?? (schluss.Count > 0 ? schluss[^1] : null);
                if (preis is null) continue;
                var vortag = Zahl(v, "chartPreviousClose") ?? Zahl(v, "previousClose");
                PreisCache[s] = (jetzt, new BoersenPreis(preis.Value / div, vortag / div, letzteZeit));
            }
        }
        var aus = new Dictionary<string, BoersenPreis>();
        foreach (var s in liste)
            if (PreisCache.TryGetValue(s, out var c))
                aus[s] = c.Preis;
        return aus;
    }

    /// <summary>Umrechnungskurs: 1 Einheit „von“ = x Einheiten „nach“.</summary>
    public static async Task<double> FxAsync(string? von, string nach)
    {
        if (string.IsNullOrEmpty(von) || von == nach) return 1.0;
        var schluessel = von + nach;
        var jetzt = Jetzt();
        var vorhanden = FxCache.TryGetValue(schluessel, out var c);
        if (vorhanden && jetzt - c.Ts < 120) return c.Kurs;
        try
        {
            var r = await ChartRohAsync($"{von}{nach}=X", "1d", "1d");
            var kurs = Zahl(r.GetProperty("meta"), "regularMarketPrice") ?? 0;
            if (kurs <= 0) throw new InvalidOperationException();
            FxCache[schluessel] = (jetzt, kurs);
            return kurs;
        }
        catch when (vorhanden) { return c.Kurs; }
        catch { throw new InvalidOperationException($"Kein Wechselkurs {von}→{nach}"); }
    }

    public static bool IstOffen(BoersenMeta m, double? jetzt = null)
    {
        var t = jetzt ?? Jetzt();
        return m.Start is double s && m.End is double e && s <= t && t < e;
    }

    public static async Task<Kurs> KursAsync(string sym, string basis)
    {
        var meta = await MetaAsync(sym);
        var preise = await PreiseAsync([sym]);
        if (!preise.TryGetValue(sym, out var p) && PauseSekunden() == 0)
        {
            meta = await MetaAsync(sym, erzwingen: true);
            if (PreisCache.TryGetValue(sym, out var c)) p = c.Preis;
        }
        if (p is null) throw new ArgumentException($"Kein Kurs für {sym}");
        return await KursBauenAsync(sym, meta, p, basis);
    }

    private static async Task<Kurs> KursBauenAsync(string sym, BoersenMeta meta, BoersenPreis p, string basis)
    {
        var fx = await FxAsync(meta.Currency, basis);
        var aenderung = p.PrevClose is double v && v != 0 ? p.Price - v : 0.0;
        return new Kurs
        {
            Symbol = sym, Name = meta.Name, Currency = meta.Currency, Exchange = meta.Exchange, Type = meta.Type,
            Price = p.Price, PrevClose = p.PrevClose, Change = aenderung,
            ChangePct = p.PrevClose is double v2 && v2 != 0 ? aenderung / v2 * 100 : 0.0,
            Time = p.Time, Open = IstOffen(meta), Start = meta.Start, End = meta.End,
            Fx = fx, PriceBase = p.Price * fx, PriceHint = meta.PriceHint, W52h = meta.W52h, W52l = meta.W52l,
        };
    }

    public static async Task<Dictionary<string, Kurs>> KurseAsync(IEnumerable<string> symbole, string basis)
    {
        var liste = symbole.Distinct().ToList();
        var aus = new Dictionary<string, Kurs>();
        if (liste.Count == 0) return aus;
        var metas = new Dictionary<string, BoersenMeta>();
        var ergebnisse = await Task.WhenAll(liste.Select(async s =>
        {
            try { return (s, await MetaAsync(s)); } catch { return (s, (BoersenMeta?)null); }
        }));
        foreach (var (s, m) in ergebnisse)
            if (m is not null) metas[s] = m;
        var preise = await PreiseAsync(metas.Keys);
        foreach (var s in liste)
        {
            if (metas.TryGetValue(s, out var m) && preise.TryGetValue(s, out var p))
            {
                try { aus[s] = await KursBauenAsync(s, m, p, basis); }
                catch (Exception e) { aus[s] = new Kurs { Symbol = s, Error = e.Message }; }
            }
            else aus[s] = new Kurs { Symbol = s, Error = "Kurs nicht verfügbar" };
        }
        return aus;
    }

    /// <summary>1-Minuten-Kerzen der letzten Stunden bzw. Tage (je nach „seit“).</summary>
    public static async Task<List<Kerze>> KerzenAsync(string sym, double seit)
    {
        var zeitraum = Jetzt() - seit < 20 * 3600 ? "1d" : "5d";
        var jetzt = Jetzt();
        var schluessel = sym + "|" + zeitraum;
        var vorhanden = KerzenCache.TryGetValue(schluessel, out var c);
        if (vorhanden && jetzt - c.Ts < PreisTtl) return c.Kerzen;
        JsonElement r;
        try { r = await ChartRohAsync(sym, "1m", zeitraum); }
        catch when (vorhanden) { return c.Kerzen; }
        var m = r.TryGetProperty("meta", out var mm) ? mm : default;
        var meta = MetaLesen(sym, m);
        var div = meta.Div;
        var aus = KerzenLesen(r, div);
        KerzenCache[schluessel] = (jetzt, aus);
        MetaCache[sym] = (jetzt, meta);
        PreisAusMeta(sym, m, div, jetzt, ueberschreiben: true);
        return aus;
    }

    /// <summary>Die OHLC-Reihe aus einer Chart-Antwort. Lücken (null-Werte) werden übersprungen.</summary>
    private static List<Kerze> KerzenLesen(JsonElement r, double div)
    {
        var aus = new List<Kerze>();
        if (!r.TryGetProperty("timestamp", out var ts) || ts.ValueKind != JsonValueKind.Array
            || !r.TryGetProperty("indicators", out var ind) || !ind.TryGetProperty("quote", out var qa)
            || qa.ValueKind != JsonValueKind.Array || qa.GetArrayLength() == 0) return aus;
        var q = qa[0];
        double? Wert(string feld, int i) =>
            q.TryGetProperty(feld, out var a) && a.ValueKind == JsonValueKind.Array && i < a.GetArrayLength()
            && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : null;
        for (var i = 0; i < ts.GetArrayLength(); i++)
        {
            if (Wert("open", i) is not double o || Wert("high", i) is not double h
                || Wert("low", i) is not double l || Wert("close", i) is not double cl) continue;
            aus.Add(new Kerze(ts[i].GetDouble(), o / div, h / div, l / div, cl / div));
        }
        return aus;
    }

    /// <summary>
    /// Kerzen eines frei gewählten, auch lange zurückliegenden Zeitraums – die Grundlage des
    /// Probelaufs. <paramref name="von"/> und <paramref name="bis"/> sind Unix-Sekunden,
    /// <paramref name="intervall"/> ist eines von 5m, 15m, 60m, 1d, 1wk, 1mo. Yahoo liefert
    /// Intraday-Takte nur für die jüngste Vergangenheit; dann kommt eine leere Liste zurück.
    /// </summary>
    public static async Task<(List<Kerze> Kerzen, BoersenMeta Meta)> VerlaufAsync(
        string sym, double von, double bis, string intervall, double ttl = 600)
    {
        var schluessel = $"{sym}|{intervall}|{(long)von}|{(long)bis}";
        var jetzt = Jetzt();
        if (VerlaufCache.TryGetValue(schluessel, out var c) && jetzt - c.Ts < ttl) return (c.Kerzen, c.Meta);
        // Massentest und Live legen die Kurse ab: Derselbe Zeitraum wird dann nur einmal am Tag geholt.
        var ablage = Ablage is { } o ? Path.Combine(o, string.Concat(schluessel.Select(z => char.IsLetterOrDigit(z) || z is '.' or '-' ? z : '_')) + ".json") : null;
        JsonElement d;
        if (ablage is not null && File.Exists(ablage)) d = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(ablage));
        else
        {
            d = await HoleJsonAsync($"{Basis}/v8/finance/chart/{Uri.EscapeDataString(sym)}"
                + $"?interval={intervall}&period1={(long)von}&period2={(long)bis}&includePrePost=false");
            if (ablage is not null)
            {
                Directory.CreateDirectory(Ablage!);
                var neu = $"{ablage}.{Environment.ProcessId}";
                await File.WriteAllTextAsync(neu, d.GetRawText());
                File.Move(neu, ablage, overwrite: true);
            }
        }
        if (!d.TryGetProperty("chart", out var chart) || !chart.TryGetProperty("result", out var res)
            || res.ValueKind != JsonValueKind.Array || res.GetArrayLength() == 0)
            throw new ArgumentException($"Keine Kursdaten für {sym} in diesem Zeitraum");
        var r = res[0];
        var m = r.TryGetProperty("meta", out var mm) ? mm : default;
        var meta = MetaLesen(sym, m);
        var kerzen = KerzenLesen(r, meta.Div);
        // Bei Stundenkursen liefert der Dienst bis heute, auch wenn ein früheres Ende verlangt ist.
        kerzen.RemoveAll(k => k.Ts > bis);
        VerlaufCache[schluessel] = (jetzt, kerzen, meta);
        if (VerlaufCache.Count > 60) VerlaufCache.Clear();
        return (kerzen, meta);
    }

    /// <summary>Ordner für geholte Kurse; nur im Rechenprogramm von Massentest und Live gesetzt.</summary>
    internal static string? Ablage;

    private static readonly ConcurrentDictionary<string, (double Ts, List<Kerze> Kerzen, BoersenMeta Meta)> VerlaufCache = new();

    /// <summary>
    /// Tageskerzen der letzten drei Jahre, eine Stunde zwischengespeichert. Der Zeitraum ist auf
    /// ganze Tage gerundet, damit der Zwischenspeicher über den Tag hält und nicht bei jedem
    /// Motordurchlauf eine neue Anfrage entsteht.
    /// </summary>
    public static async Task<List<Kerze>> TageskerzenAsync(string sym)
    {
        var heute = Math.Floor(Jetzt() / 86400) * 86400;
        var (k, _) = await VerlaufAsync(sym, heute - 1100 * 86400, heute + 86400, "1d", ttl: 3600);
        return k;
    }

    /// <summary>
    /// Kerzen im Takt eines Agenten – die Kursreihe, auf der sein Lerner denkt.
    ///
    /// Bis zum 25.12.2026 gab es das nicht: Jeder Agent lernte auf Tageskerzen, und ein Fonds aus
    /// einem feineren Takt ließ sich deshalb gar nicht kaufen. Ein Lernfenster von 2400
    /// Stunden-Takten hätte dort plötzlich 2400 Börsentage geheißen – also etwas ganz anderes.
    ///
    /// Beim Tagestakt kommt wörtlich dasselbe heraus wie bei <see cref="TageskerzenAsync"/>, und für
    /// gebündelte Tagestakte („3 Tage“) wird dieselbe zwischengespeicherte Reihe gebündelt. Nur die
    /// feinen Takte holen eine eigene Reihe – so weit zurück, wie der Kursdienst für diesen Abstand
    /// hergibt (bei Stundenkerzen rund zwei Jahre).
    /// </summary>
    public static async Task<List<Kerze>> TaktkerzenAsync(string sym, BoersenTakt.Info takt)
    {
        if (takt.Intervall == "1d")
            return BoersenTakt.Buendeln(await TageskerzenAsync(sym), takt.Buendel);

        var jetzt = Jetzt();
        // MaxTageZurueck steht bei Wochen- und Monatskerzen auf 100 000 („keine Grenze“). Daraus
        // würde ein Startdatum im 18. Jahrhundert – gedeckelt auf zwanzig Jahre, das ist mehr
        // Lernstoff, als ein Lernfenster je braucht.
        var tage = Math.Min(takt.MaxTageZurueck, 7300);
        var von = jetzt - tage * 86400.0;
        // Kürzer vorhalten als eine Tagesreihe: Eine Stundenkerze ist nach einer Stunde veraltet,
        // und der Motor läuft alle 20 Sekunden – ohne das liefe der Agent einem alten Kurs nach.
        var ttl = Math.Clamp(takt.KalenderSek / 4, 300, 3600);
        var (k, _) = await VerlaufAsync(sym, von, jetzt + 86400, takt.Intervall, ttl: ttl);
        return BoersenTakt.Buendeln(k, takt.Buendel);
    }

    /// <summary>Die letzte Kerze, die nicht nach <paramref name="ziel"/> liegt (Liste ist aufsteigend).</summary>
    private static double? SchlussVor(List<Kerze> kerzen, double ziel)
    {
        int lo = 0, hi = kerzen.Count - 1, treffer = -1;
        while (lo <= hi)
        {
            var m = (lo + hi) / 2;
            if (kerzen[m].Ts <= ziel) { treffer = m; lo = m + 1; }
            else hi = m - 1;
        }
        return treffer >= 0 ? kerzen[treffer].Close : null;
    }

    /// <summary>
    /// Der Kurs von vor <paramref name="sekunden"/> Sekunden, in der Handelswährung – die Grundlage
    /// für Sätze mit Zeitraum („in den letzten 3 Tagen um 5 Prozent gefallen“). Kurze Zeiträume
    /// kommen aus den Minutenkerzen, längere aus den Tageskerzen. null heißt: so weit reicht die
    /// Kursreihe nicht, der Satz kann gerade nicht greifen.
    /// </summary>
    public static async Task<double?> KursVorAsync(string sym, double sekunden)
    {
        var ziel = Jetzt() - sekunden;
        if (sekunden <= 2 * 86400)
        {
            var fein = await KerzenAsync(sym, ziel);
            if (SchlussVor(fein, ziel) is double k) return k;
        }
        return SchlussVor(await TageskerzenAsync(sym), ziel);
    }

    public static async Task<object> ChartAsync(string sym, string? zeitraum)
    {
        var rng = zeitraum is not null && ChartIntervalle.ContainsKey(zeitraum) ? zeitraum : "1d";
        var r = await ChartRohAsync(sym, ChartIntervalle[rng], rng);
        var m = r.TryGetProperty("meta", out var mm) ? mm : default;
        var meta = MetaLesen(sym, m);
        var punkte = new List<double[]>();
        if (r.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.Array
            && r.TryGetProperty("indicators", out var ind) && ind.TryGetProperty("quote", out var qa)
            && qa.ValueKind == JsonValueKind.Array && qa.GetArrayLength() > 0
            && qa[0].TryGetProperty("close", out var cl) && cl.ValueKind == JsonValueKind.Array)
        {
            for (var i = 0; i < ts.GetArrayLength() && i < cl.GetArrayLength(); i++)
                if (cl[i].ValueKind == JsonValueKind.Number)
                    punkte.Add([ts[i].GetDouble(), cl[i].GetDouble() / meta.Div]);
        }
        var vortag = Zahl(m, "chartPreviousClose");
        return new { points = punkte, prevClose = vortag is double v && rng == "1d" ? v / meta.Div : (double?)null, currency = meta.Currency };
    }

    private static readonly HashSet<string> Suchtypen = ["EQUITY", "ETF", "MUTUALFUND", "CRYPTOCURRENCY", "CURRENCY"];

    public static async Task<List<object>> SucheAsync(string? begriff)
    {
        var q = (begriff ?? "").Trim();
        if (q.Length == 0) return [];
        if (q.Length > 60) q = q[..60];
        var d = await HoleJsonAsync($"{Basis}/v1/finance/search?q={Uri.EscapeDataString(q)}&quotesCount=15&newsCount=0&listsCount=0&enableFuzzyQuery=true");
        var aus = new List<object>();
        if (!d.TryGetProperty("quotes", out var quotes) || quotes.ValueKind != JsonValueKind.Array) return aus;
        foreach (var e in quotes.EnumerateArray())
        {
            var typ = Text(e, "quoteType");
            var sym = Text(e, "symbol");
            if (typ is null || !Suchtypen.Contains(typ) || string.IsNullOrEmpty(sym)) continue;
            aus.Add(new
            {
                symbol = sym,
                name = Text(e, "longname") ?? Text(e, "shortname") ?? sym,
                exchange = Text(e, "exchDisp") ?? Text(e, "exchange") ?? "",
                type = Text(e, "typeDisp") ?? typ,
            });
        }
        return aus;
    }
}
