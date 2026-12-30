using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Karteikarten_WebApp.Services;

public sealed class UmamiOptionen
{
    public bool Aktiv { get; set; }
    public string BasisUrl { get; set; } = "http://127.0.0.1:3000/";
    public string Domain { get; set; } = "blueprinthub.org";
    public string WebsiteId { get; set; } = "";
    public string Benutzername { get; set; } = "";
    public string Passwort { get; set; } = "";

    /// <summary>
    /// Die Adresse muss auf die Schleifenadresse dieses Rechners zeigen – das ist die Zusage:
    /// die Zahlen verlassen den Server nie. Der Port ist nicht festgelegt (war früher hart
    /// 3000), damit der Browser-Test seinen Umami-Ersatz auf einem freien Port starten kann;
    /// auf diesem Server hält das echte Umami die 3000.
    /// </summary>
    public bool Gueltig => Uri.TryCreate(BasisUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == "http" && uri.Host == "127.0.0.1"
        && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
        && Uri.CheckHostName(Domain) != UriHostNameType.Unknown
        && Guid.TryParse(WebsiteId, out _) && !string.IsNullOrWhiteSpace(Benutzername)
        && !string.IsNullOrWhiteSpace(Passwort);
}

public static class StatistikZugriff
{
    public static bool IstAdm(ClaimsPrincipal benutzer) =>
        benutzer.Identity?.IsAuthenticated == true
        && string.Equals(benutzer.Identity.Name, "ADM", StringComparison.Ordinal);
    /// <summary>Master-Cockpit: ADM und test (Wunsch vom 30.12.2026). Groß- und Kleinschreibung zählt, denn „adm“ ist ein anderes Konto.</summary>
    public static bool DarfCockpit(ClaimsPrincipal benutzer) =>
        benutzer.Identity is { IsAuthenticated: true, Name: "ADM" or "test" };
}

public static class StatistikSeiten
{
    public static readonly IReadOnlyDictionary<string, string> Erlaubt = new Dictionary<string, string>
    {
        ["/"] = "Karteikarten anlegen",
        ["/demo"] = "Karteikarten-Demo",
        ["/notizen"] = "Notizen",
        ["/notizen/oeffentlich"] = "Öffentliche Notizen und Karteikarten",
        ["/spiele"] = "Webspiele",
        ["/spiele/uno"] = "Farbspiel",
        ["/spiele/schnapsen"] = "Schnapsen",
        ["/spiele/schafkopf"] = "Schafkopf",
        ["/werkzeuge"] = "Werkzeuge",
        // Die beiden Musikreiter: erfasst wird nur der Name der Seite, nie eine Beschreibung,
        // ein Liedtext oder eine hochgeladene Datei.
        ["/musik"] = "Musik erzeugen",
        ["/liedumbau"] = "Lied umbauen",
        ["/info"] = "Info",
        ["/privacy"] = "Datenschutz",
        ["/impressum"] = "Impressum",
        ["/nutzungsbedingungen"] = "Nutzungsbedingungen"
    };

    public static string? FuerRazorSeite(string? seite) => seite switch
    {
        "/Index" => "/",
        "/Demo" => "/demo",
        "/Notizen/Index" => "/notizen",
        "/Notizen/Oeffentlich" => "/notizen/oeffentlich",
        "/Spiele/Index" => "/spiele",
        "/Spiele/Uno/Index" => "/spiele/uno",
        "/Spiele/Schnapsen/Index" => "/spiele/schnapsen",
        "/Spiele/Schafkopf/Index" => "/spiele/schafkopf",
        "/Werkzeuge/Index" => "/werkzeuge",
        "/Musik/Index" => "/musik",
        "/Liedumbau/Index" => "/liedumbau",
        "/Info" => "/info",
        "/Privacy" => "/privacy",
        "/Impressum" => "/impressum",
        "/Nutzungsbedingungen" => "/nutzungsbedingungen",
        _ => null
    };
}

public sealed record UmamiErfassung(string Seite);

/// <summary>Die Zeitreihe von Umami: zwei Listen mit Zeitpunkt (x) und Zahl (y).</summary>
public sealed record UmamiPunkt
{
    public required string X { get; init; }
    public required long Y { get; init; }
}

public sealed record UmamiVerlauf
{
    public List<UmamiPunkt>? Pageviews { get; init; }
    public List<UmamiPunkt>? Sessions { get; init; }
}
public sealed record UmamiMetrik
{
    public required string X { get; init; }
    public required long Y { get; init; }
}

public sealed record UmamiZahlen
{
    public required long Pageviews { get; init; }
    public required long Visitors { get; init; }
    public required long Visits { get; init; }
    public required long Bounces { get; init; }
    public required long Totaltime { get; init; }

    /// <summary>Dieselben Zahlen für den davorliegenden, gleich langen Zeitraum (Umami 3).</summary>
    public UmamiZahlen? Comparison { get; init; }

    /// <summary>Anteil der Besuche mit nur einer Seite, in Prozent.</summary>
    public double AbsprungProzent => Visits > 0 ? Bounces * 100.0 / Visits : 0;

    /// <summary>Durchschnittliche Dauer eines Besuchs in Sekunden (Umami zählt sie in Sekunden).</summary>
    public double BesuchSekunden => Visits > 0 ? Totaltime / (double)Visits : 0;
}

/// <summary>Ein Tag der Zeitreihe: wie viele Aufrufe und wie viele Besuche.</summary>
public sealed record UmamiTag(DateTime Tag, long Aufrufe, long Besuche);

/// <summary>
/// Alles, was die Seite <c>/statistik</c> zeigt. Die Zeitreihe und die Aufschlüsselungen
/// sind einzeln abgesichert: fällt eine Abfrage aus, bleibt ihre Liste leer, statt den
/// ganzen Bericht scheitern zu lassen.
/// </summary>
public sealed record UmamiBericht(
    UmamiZahlen Zahlen,
    List<UmamiMetrik> Seiten,
    List<UmamiMetrik> Browser,
    List<UmamiMetrik> Betriebssysteme,
    List<UmamiMetrik> Geraete,
    List<UmamiMetrik> Laender,
    List<UmamiMetrik> Herkunft,
    List<UmamiMetrik> Einstieg,
    List<UmamiMetrik> Ausstieg,
    List<UmamiTag> Verlauf);

public sealed class UmamiDienst(HttpClient client, IOptionsMonitor<UmamiOptionen> optionen)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private UmamiOptionen Konfiguration()
    {
        var option = optionen.CurrentValue;
        if (!option.Aktiv || !option.Gueltig)
            throw new InvalidOperationException("Umami ist noch nicht vollständig eingerichtet.");
        return option;
    }

    public async Task<UmamiBericht> BerichtAsync(int tage, CancellationToken abbruch)
    {
        var option = Konfiguration();
        using var login = await client.PostAsJsonAsync(new Uri(new Uri(option.BasisUrl), "api/auth/login"),
            new { username = option.Benutzername, password = option.Passwort }, abbruch);
        login.EnsureSuccessStatusCode();
        using var anmeldung = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync(abbruch), cancellationToken: abbruch);
        if (!anmeldung.RootElement.TryGetProperty("token", out var feld) || feld.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(feld.GetString()))
            throw new JsonException("Umami hat kein gültiges Anmeldetoken geliefert.");
        var token = feld.GetString()!;
        var ende = DateTimeOffset.UtcNow;
        var anfang = ende.AddDays(-tage);
        var basis = $"api/websites/{Guid.Parse(option.WebsiteId):D}";
        var zeitraum = $"startAt={anfang.ToUnixTimeMilliseconds()}&endAt={ende.ToUnixTimeMilliseconds()}";
        var zahlen = await LesenAsync<UmamiZahlen>($"{basis}/stats?{zeitraum}", option, token, abbruch);

        // Aufschlüsselungen. „path“, „referrer“, „browser“, „os“, „device“, „country“,
        // „entry“ und „exit“ sind in Umami 3.4 geprüft; „url“ und „host“ gibt es dort nicht.
        async Task<List<UmamiMetrik>> Metrik(string typ)
            => await WeichLesenAsync<List<UmamiMetrik>>(
                   $"{basis}/metrics?{zeitraum}&type={typ}&limit=10", option, token, abbruch) ?? [];

        var seiten = await Metrik("path");
        var browser = await Metrik("browser");
        var betriebssysteme = await Metrik("os");
        var geraete = await Metrik("device");
        var laender = await Metrik("country");
        var herkunft = await Metrik("referrer");
        var einstieg = await Metrik("entry");
        var ausstieg = await Metrik("exit");

        // Zeitreihe: bei einem Tag stundenweise, sonst tageweise.
        var einheit = tage <= 1 ? "hour" : "day";
        var reihe = await WeichLesenAsync<UmamiVerlauf>(
            $"{basis}/pageviews?{zeitraum}&unit={einheit}&timezone=Europe%2FBerlin",
            option, token, abbruch);
        var verlauf = Verlauf(reihe);

        return new UmamiBericht(zahlen, seiten, browser, betriebssysteme, geraete, laender,
            herkunft, einstieg, ausstieg, verlauf);
    }

    /// <summary>Fügt Aufrufe und Besuche je Zeitpunkt zusammen, der älteste zuerst.</summary>
    private static List<UmamiTag> Verlauf(UmamiVerlauf? reihe)
    {
        if (reihe is null)
            return [];
        var besuche = new Dictionary<DateTime, long>();
        foreach (var punkt in reihe.Sessions ?? [])
            if (DateTime.TryParse(punkt.X, out var wann))
                besuche[wann] = punkt.Y;
        var zeilen = new List<UmamiTag>();
        foreach (var punkt in reihe.Pageviews ?? [])
            if (DateTime.TryParse(punkt.X, out var wann))
                zeilen.Add(new UmamiTag(wann, punkt.Y, besuche.GetValueOrDefault(wann)));
        return zeilen.OrderBy(z => z.Tag).ToList();
    }

    /// <summary>
    /// Wie <see cref="LesenAsync{T}"/>, aber ohne den ganzen Bericht umzubringen: eine
    /// Aufschlüsselung, die diese Umami-Fassung nicht kennt, fehlt dann einfach.
    /// </summary>
    private async Task<T?> WeichLesenAsync<T>(string pfad, UmamiOptionen option, string token,
        CancellationToken abbruch)
    {
        try
        {
            return await LesenAsync<T>(pfad, option, token, abbruch);
        }
        catch (Exception fehler) when (fehler is HttpRequestException or JsonException
                                           or NotSupportedException)
        {
            return default;
        }
    }

    private async Task<T> LesenAsync<T>(string pfad, UmamiOptionen option, string token, CancellationToken abbruch)
    {
        using var anfrage = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(option.BasisUrl), pfad));
        anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var antwort = await client.SendAsync(anfrage, abbruch);
        antwort.EnsureSuccessStatusCode();
        return await antwort.Content.ReadFromJsonAsync<T>(Json, abbruch)
            ?? throw new JsonException("Umami hat eine leere Antwort geliefert.");
    }

    public async Task ErfassenAsync(string seite, HttpContext kontext, CancellationToken abbruch)
    {
        var option = Konfiguration();
        if (!StatistikSeiten.Erlaubt.TryGetValue(seite, out var titel))
            throw new ArgumentException("Diese Seite wird nicht statistisch erfasst.", nameof(seite));

        using var antwort = await client.PostAsJsonAsync(new Uri(new Uri(option.BasisUrl), "api/send"), new
        {
            type = "event",
            payload = new
            {
                website = option.WebsiteId,
                hostname = option.Domain,
                url = seite,
                title = titel,
                ip = kontext.Connection.RemoteIpAddress?.ToString(),
                userAgent = kontext.Request.Headers.UserAgent.ToString()[..Math.Min(kontext.Request.Headers.UserAgent.ToString().Length, 512)]
            }
        }, abbruch);
        antwort.EnsureSuccessStatusCode();
    }
}
