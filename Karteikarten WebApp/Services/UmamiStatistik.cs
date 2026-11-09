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

    public bool Gueltig => Uri.TryCreate(BasisUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == "http" && uri.Host == "127.0.0.1" && uri.Port == 3000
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
        ["/spiele/openttd"] = "OpenTTD",
        ["/werkzeuge"] = "Werkzeuge",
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
        "/Spiele/OpenTtd/Index" => "/spiele/openttd",
        "/Werkzeuge/Index" => "/werkzeuge",
        "/Info" => "/info",
        "/Privacy" => "/privacy",
        "/Impressum" => "/impressum",
        "/Nutzungsbedingungen" => "/nutzungsbedingungen",
        _ => null
    };
}

public sealed record UmamiErfassung(string Seite);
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
}

public sealed record UmamiBericht(UmamiZahlen Zahlen, List<UmamiMetrik> Seiten, List<UmamiMetrik> Browser);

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
        var seiten = await LesenAsync<List<UmamiMetrik>>($"{basis}/metrics?{zeitraum}&type=path&limit=10", option, token, abbruch);
        var browser = await LesenAsync<List<UmamiMetrik>>($"{basis}/metrics?{zeitraum}&type=browser&limit=10", option, token, abbruch);
        return new UmamiBericht(zahlen, seiten, browser);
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
