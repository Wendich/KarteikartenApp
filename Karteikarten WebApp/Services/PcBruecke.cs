using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// PC-Brücke: Das Programm „blueprinthub-pc-bruecke“ läuft auf dem PC eines Nutzers und holt
/// sich per Long-Polling Aufträge ab (die Verbindung geht vom PC aus, kein offener Port nötig).
/// LibreChat spricht den MCP-Endpunkt <c>/internal/librechat/pc/mcp</c> mit dem persönlichen
/// OpenID-Zugriffstoken an; Aufträge landen ausschließlich bei der Brücke desselben Kontos.
/// Schreiben und Befehle bestätigt der Nutzer auf seinem PC (einzeln oder für die Sitzung).
/// </summary>
public sealed class PcBrueckeVermittlung
{
    public const string Version = "1.1.0";
    private static readonly TimeSpan AktivFenster = TimeSpan.FromSeconds(45);

    private readonly ConcurrentDictionary<int, Zustand> _konten = new();

    public sealed record Auftrag(string Id, string Werkzeug, JsonObject Argumente);
    public sealed record Ergebnis(bool Ok, string Text);

    private sealed class Zustand
    {
        public readonly object Sperre = new();
        public Channel<Auftrag> Warteschlange = Channel.CreateUnbounded<Auftrag>();
        public readonly ConcurrentDictionary<string, TaskCompletionSource<Ergebnis>> Offen = new();
        public string Sitzung = "";
        // Abgelöste Sitzungen dürfen die Verbindung nicht zurückholen. Sonst verdrängen sich zwei laufende
        // Brücken gegenseitig: die ältere fragt zwischen zwei Long-Polls erneut an und wirft die neue hinaus.
        public readonly Queue<string> Abgeloest = new();
        public CancellationTokenSource Abloesung = new();
        public DateTime ZuletztGesehen = DateTime.MinValue;
        public string Info = "";
        public int Abholer;
    }

    private Zustand Holen(int id) => _konten.GetOrAdd(id, _ => new Zustand());

    public bool IstVerbunden(int benutzerId, out string info)
    {
        info = "";
        if (!_konten.TryGetValue(benutzerId, out var z))
            return false;
        info = z.Info;
        return z.Abholer > 0 || DateTime.UtcNow - z.ZuletztGesehen < AktivFenster;
    }

    /// <summary>Trennt eine verbundene Brücke (z. B. nach Widerruf des Schlüssels).</summary>
    public void Trennen(int benutzerId)
    {
        if (!_konten.TryRemove(benutzerId, out var z))
            return;
        lock (z.Sperre)
        {
            z.Abloesung.Cancel();
            foreach (var offen in z.Offen.Values)
                offen.TrySetResult(new Ergebnis(false, "Die PC-Brücke wurde getrennt."));
        }
    }

    /// <summary>Long-Poll der Brücke. null = kein Auftrag; wirft <see cref="AbgeloestException"/>,
    /// wenn inzwischen eine andere Brücke desselben Kontos verbunden ist.</summary>
    public async Task<Auftrag?> AbholenAsync(int benutzerId, string sitzung, string info, CancellationToken abbruch)
    {
        var z = Holen(benutzerId);
        CancellationToken ablosung;
        lock (z.Sperre)
        {
            if (z.Abgeloest.Contains(sitzung))
                throw new AbgeloestException();
            if (z.Sitzung != sitzung)
            {
                // Neueste Brücke gewinnt; die alte wird ab jetzt dauerhaft abgewiesen.
                if (z.Sitzung.Length > 0)
                {
                    z.Abgeloest.Enqueue(z.Sitzung);
                    while (z.Abgeloest.Count > 32) z.Abgeloest.Dequeue();
                }
                z.Abloesung.Cancel();
                z.Abloesung = new CancellationTokenSource();
                z.Sitzung = sitzung;
                foreach (var offen in z.Offen.Values)
                    offen.TrySetResult(new Ergebnis(false, "Die PC-Brücke wurde neu gestartet. Bitte erneut versuchen."));
                z.Offen.Clear();
                z.Warteschlange = Channel.CreateUnbounded<Auftrag>();
            }
            z.Info = info;
            z.ZuletztGesehen = DateTime.UtcNow;
            ablosung = z.Abloesung.Token;
        }

        Interlocked.Increment(ref z.Abholer);
        try
        {
            using var verbund = CancellationTokenSource.CreateLinkedTokenSource(abbruch, ablosung);
            verbund.CancelAfter(TimeSpan.FromSeconds(25));
            var kanal = z.Warteschlange;
            try
            {
                return await kanal.Reader.ReadAsync(verbund.Token);
            }
            catch (OperationCanceledException) when (ablosung.IsCancellationRequested)
            {
                throw new AbgeloestException();
            }
            catch (OperationCanceledException) when (!abbruch.IsCancellationRequested)
            {
                return null;
            }
        }
        finally
        {
            Interlocked.Decrement(ref z.Abholer);
            z.ZuletztGesehen = DateTime.UtcNow;
        }
    }

    public bool IstAktuelleSitzung(int benutzerId, string sitzung)
        => _konten.TryGetValue(benutzerId, out var z) && z.Sitzung == sitzung;

    public void Melden(int benutzerId, string sitzung, string id, Ergebnis ergebnis)
    {
        if (_konten.TryGetValue(benutzerId, out var z) && z.Sitzung == sitzung
            && z.Offen.TryRemove(id, out var offen))
            offen.TrySetResult(ergebnis);
    }

    /// <summary>Stellt einen Auftrag zu und wartet auf das Ergebnis (inkl. Bestätigung am PC).</summary>
    public async Task<Ergebnis> AusfuehrenAsync(int benutzerId, string werkzeug, JsonObject argumente,
        CancellationToken abbruch)
    {
        if (!IstVerbunden(benutzerId, out _))
            return new Ergebnis(false,
                "Keine PC-Brücke verbunden. Der Nutzer muss das Programm „BlueprintHub PC-Brücke“ auf seinem PC starten "
                + "(Download: https://blueprinthub.org/Konto/PcBruecke).");
        var z = Holen(benutzerId);
        var auftrag = new Auftrag(Convert.ToHexString(RandomNumberGenerator.GetBytes(12)), werkzeug, argumente);
        var fertig = new TaskCompletionSource<Ergebnis>(TaskCreationOptions.RunContinuationsAsynchronously);
        Channel<Auftrag> kanal;
        lock (z.Sperre)
        {
            z.Offen[auftrag.Id] = fertig;
            kanal = z.Warteschlange;
        }
        await kanal.Writer.WriteAsync(auftrag, abbruch);
        try
        {
            return await fertig.Task.WaitAsync(TimeSpan.FromMinutes(14), abbruch);
        }
        catch (TimeoutException)
        {
            return new Ergebnis(false, "Zeitüberschreitung: Die PC-Brücke hat nicht rechtzeitig geantwortet "
                + "(keine Bestätigung durch den Nutzer?).");
        }
        finally
        {
            z.Offen.TryRemove(auftrag.Id, out _);
        }
    }

    public sealed class AbgeloestException : Exception;
}

public static class PcBruecke
{
    public const string SchluesselPraefix = "bhpc_";
    // Höchstlänge einer Werkzeugausgabe für das Sprachmodell. Lokale Modelle haben wenig Kontext
    // (Qwen 65.000 Tokens); 20.000 Zeichen sind etwa 5.000–7.000 Tokens.
    public const int MaxText = 20_000;
    private const int MaxTextEnde = 6_000;

    public static readonly IReadOnlyDictionary<string, string> Downloads = new Dictionary<string, string>
    {
        ["windows"] = "blueprinthub-pc-bruecke.exe",
        ["linux"] = "blueprinthub-pc-bruecke"
    };

    public static string DownloadOrdner(IWebHostEnvironment umgebung)
        => Path.Combine(umgebung.ContentRootPath, "App_Data", "pc-bruecke");

    public static string Hash(string schluessel)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(schluessel.Trim())));

    /// <summary>Erzeugt einen neuen Schlüssel (ersetzt den alten) und gibt ihn einmalig zurück.</summary>
    public static async Task<string> NeuerSchluesselAsync(AppDbContext db, int benutzerId)
    {
        var schluessel = SchluesselPraefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        var vorhanden = await db.PcBrueckeSchluessel.SingleOrDefaultAsync(p => p.BenutzerId == benutzerId);
        if (vorhanden is null)
            db.PcBrueckeSchluessel.Add(new PcBrueckeSchluessel
                { BenutzerId = benutzerId, Hash = Hash(schluessel), Erstellt = DateTime.UtcNow });
        else
        {
            vorhanden.Hash = Hash(schluessel);
            vorhanden.Erstellt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        return schluessel;
    }

    private static string Base64Url(byte[] daten)
        => Convert.ToBase64String(daten).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<int?> BrueckeAnmeldenAsync(HttpContext kontext, AppDbContext db)
    {
        var kopf = kontext.Request.Headers.Authorization.ToString();
        if (!kopf.StartsWith("Bearer " + SchluesselPraefix, StringComparison.Ordinal))
            return null;
        var hash = Hash(kopf["Bearer ".Length..]);
        var eintrag = await db.PcBrueckeSchluessel.AsNoTracking().SingleOrDefaultAsync(p => p.Hash == hash);
        if (eintrag is null || !await db.Benutzer.AnyAsync(b => b.Id == eintrag.BenutzerId))
            return null;
        return eintrag.BenutzerId;
    }

    private static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static bool B(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static string Kuerzen(string? text, int max)
        => text is null ? "" : text.Length <= max ? text : text[..max];

    // Kürzt lange Ausgaben in der Mitte: Anfang und Ende (dort stehen meist Fehlermeldungen
    // und Testergebnisse) bleiben erhalten, dazwischen ein Hinweis für das Modell.
    public static string FuerModellKuerzen(string? text)
    {
        if (text is null) return "";
        if (text.Length <= MaxText) return text;
        var anfang = MaxText - MaxTextEnde - 300; // 300 Zeichen Platz für den Hinweis
        var ausgelassen = text.Length - anfang - MaxTextEnde;
        var hinweis = $"\n\n[… {ausgelassen} Zeichen ausgelassen, die Ausgabe war zu lang. "
            + "Lies gezielt nach: datei_suchen, datei_lesen mit ab_zeile/zeilen, oder Befehle mit "
            + "| head -n 50, | tail -n 50, | grep …]\n\n";
        return text[..anfang] + hinweis + text[^MaxTextEnde..];
    }

    public static void Endpunkte(WebApplication app)
    {
        // ---------- Brücke (öffentlich erreichbar, Anmeldung per Brückenschlüssel) ----------
        app.MapPost("/pc-bruecke/api/abholen", async (HttpContext kontext, AppDbContext db,
            PcBrueckeVermittlung vermittlung) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            var id = await BrueckeAnmeldenAsync(kontext, db);
            if (id is null)
                return Results.Json(new { fehler = "Ungültiger oder widerrufener Schlüssel." }, statusCode: 401);
            JsonObject? daten;
            try { daten = await JsonNode.ParseAsync(kontext.Request.Body) as JsonObject; }
            catch (JsonException) { daten = null; }
            var sitzung = Kuerzen(S(daten?["sitzung"]), 64);
            if (sitzung.Length < 8)
                return Results.BadRequest(new { fehler = "Sitzungskennung fehlt." });
            var info = $"System: {Kuerzen(S(daten?["system"]), 120)}; "
                + $"Arbeitsordner: {Kuerzen(S(daten?["ordner"]), 400)}; "
                + $"Shell: {Kuerzen(S(daten?["shell"]), 60)}; "
                + $"Brückenversion: {Kuerzen(S(daten?["version"]), 20)}";
            try
            {
                var auftrag = await vermittlung.AbholenAsync(id.Value, sitzung, info, kontext.RequestAborted);
                if (auftrag is null)
                    return Results.NoContent();
                return Results.Json(new JsonObject
                {
                    ["id"] = auftrag.Id,
                    ["werkzeug"] = auftrag.Werkzeug,
                    ["argumente"] = auftrag.Argumente.DeepClone()
                });
            }
            catch (PcBrueckeVermittlung.AbgeloestException)
            {
                return Results.Json(new { fehler = "Eine andere PC-Brücke dieses Kontos ist jetzt verbunden." },
                    statusCode: 409);
            }
            catch (OperationCanceledException)
            {
                return Results.NoContent();
            }
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("pc-bruecke");

        app.MapPost("/pc-bruecke/api/ergebnis", async (HttpContext kontext, AppDbContext db,
            PcBrueckeVermittlung vermittlung) =>
        {
            var id = await BrueckeAnmeldenAsync(kontext, db);
            if (id is null)
                return Results.Json(new { fehler = "Ungültiger oder widerrufener Schlüssel." }, statusCode: 401);
            JsonObject? daten;
            try { daten = await JsonNode.ParseAsync(kontext.Request.Body) as JsonObject; }
            catch (JsonException) { return Results.BadRequest(); }
            var sitzung = S(daten?["sitzung"]) ?? "";
            if (!vermittlung.IstAktuelleSitzung(id.Value, sitzung))
                return Results.Json(new { fehler = "Eine andere PC-Brücke dieses Kontos ist jetzt verbunden." },
                    statusCode: 409);
            vermittlung.Melden(id.Value, sitzung, S(daten?["id"]) ?? "",
                new PcBrueckeVermittlung.Ergebnis(B(daten?["ok"]),
                    FuerModellKuerzen(S(daten?["text"]))));
            return Results.NoContent();
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("pc-bruecke");

        app.MapGet("/pc-bruecke/download/{system}", (string system, IWebHostEnvironment umgebung) =>
        {
            if (!Downloads.TryGetValue(system.ToLowerInvariant(), out var name))
                return Results.NotFound();
            var pfad = Path.Combine(DownloadOrdner(umgebung), name);
            return File.Exists(pfad)
                ? Results.File(pfad, "application/octet-stream", name)
                : Results.NotFound();
        }).AllowAnonymous().RequireRateLimiting("demo");

        // ---------- MCP-Endpunkt für LibreChat (nur intern) ----------
        app.MapMethods("/internal/librechat/pc/mcp", ["GET", "DELETE"], (HttpContext kontext) =>
        {
            kontext.Response.Headers.Allow = "POST";
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }).AllowAnonymous();

        app.MapPost("/internal/librechat/pc/mcp", async (HttpContext kontext, AppDbContext db,
            LokaleKi lokal, PcBrueckeVermittlung vermittlung) =>
        {
            var anmeldung = await kontext.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            var principal = anmeldung.Principal;
            if (!anmeldung.Succeeded || principal is null
                || !principal.GetPresenters().Contains(LibreChatIdentitaet.ClientId)
                || !int.TryParse(principal.GetClaim(Claims.Subject), out var benutzerId))
            {
                await kontext.ChallengeAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
                return;
            }
            var benutzer = await db.Benutzer.AsNoTracking().SingleOrDefaultAsync(b => b.Id == benutzerId);
            if (!principal.HasScope("website_api") || benutzer is null || !lokal.DarfNutzen(benutzer.Benutzername))
            {
                kontext.Response.StatusCode = StatusCodes.Status403Forbidden;
                await kontext.Response.WriteAsJsonAsync(new { error = new { message = "Kein Zugriff auf die PC-Brücke." } });
                return;
            }

            JsonNode? eingang;
            try { eingang = await JsonNode.ParseAsync(kontext.Request.Body, cancellationToken: kontext.RequestAborted); }
            catch (JsonException)
            {
                await JsonAntwort(kontext, Fehler(null, -32700, "Parse error"));
                return;
            }

            if (eingang is JsonArray stapel)
            {
                var antworten = new JsonArray();
                foreach (var teil in stapel)
                    if (await VerarbeitenAsync(teil as JsonObject, benutzerId, vermittlung, kontext.RequestAborted) is { } a)
                        antworten.Add(a);
                if (antworten.Count == 0) { kontext.Response.StatusCode = StatusCodes.Status202Accepted; return; }
                await JsonAntwort(kontext, antworten);
                return;
            }
            var antwort = await VerarbeitenAsync(eingang as JsonObject, benutzerId, vermittlung, kontext.RequestAborted);
            if (antwort is null) { kontext.Response.StatusCode = StatusCodes.Status202Accepted; return; }
            await JsonAntwort(kontext, antwort);
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("librechat-intern");
    }

    private static async Task JsonAntwort(HttpContext kontext, JsonNode inhalt)
    {
        kontext.Response.ContentType = "application/json; charset=utf-8";
        kontext.Response.Headers.CacheControl = "no-store";
        await kontext.Response.WriteAsync(inhalt.ToJsonString(), kontext.RequestAborted);
    }

    private static JsonObject Fehler(JsonNode? id, int code, string text) => new()
    {
        ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = text }
    };

    private static JsonObject Antwort(JsonNode? id, JsonNode ergebnis) => new()
    {
        ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = ergebnis
    };

    private const string Anleitung =
        "Diese Werkzeuge arbeiten auf dem eigenen PC des Nutzers (Windows oder Linux) über die BlueprintHub PC-Brücke. "
        + "Relative Pfade beziehen sich auf den vom Nutzer gewählten Arbeitsordner; außerhalb davon sind Dateizugriffe gesperrt. "
        + "Rufe zuerst pc_info auf, um System, Shell und Arbeitsordner zu erfahren. "
        + "Schreiben und Befehle muss der Nutzer am PC bestätigen; lehnt er ab, frage nach statt es erneut zu versuchen. "
        + "Lies nur die nötigen Dateiausschnitte, der Kontext ist begrenzt. Für kleine Änderungen datei_ersetzen statt datei_schreiben verwenden. "
        + "Große Inhalte in Teilen schreiben (höchstens etwa 150 Zeilen pro Aufruf), sonst wird der Aufruf abgeschnitten. "
        + "Vor jedem Einfügen mit datei_suchen prüfen, ob der Code schon existiert, und nie denselben Block zweimal einfügen. "
        + "Nach einem Abbruch oder „weitermachen“ zuerst den aktuellen Stand prüfen (bei Git: git status und git diff --stat), statt von vorn zu beginnen. "
        + "Melde nur als erledigt, was ein Tool-Ergebnis bestätigt; ein nach deiner Änderung fehlschlagender Test gilt als von dir verursacht. "
        + "Keine interaktiven Befehle (Editoren, Pager) und nichts Zerstörerisches ohne ausdrücklichen Wunsch des Nutzers. "
        + "Unter Linux ist sudo erlaubt (ab Brückenversion 1.1.0): Der Nutzer tippt das Passwort selbst im Fenster der Brücke ein, "
        + "frage ihn nie im Chat danach. Paketmanager möglichst ohne Rückfragen aufrufen (pacman/yay --noconfirm, apt -y, dnf -y).";

    private static readonly JsonArray Werkzeuge = (JsonArray)JsonNode.Parse("""
    [
      {"name":"pc_info","description":"Zeigt Betriebssystem, Shell und Arbeitsordner des verbundenen PCs.",
       "inputSchema":{"type":"object","properties":{}}},
      {"name":"ordner_auflisten","description":"Listet Dateien und Unterordner (Größe in Bytes). Ohne pfad: Arbeitsordner.",
       "inputSchema":{"type":"object","properties":{
         "pfad":{"type":"string","description":"Ordner, relativ zum Arbeitsordner"},
         "rekursiv":{"type":"boolean","description":"Unterordner einbeziehen (max. 400 Einträge, ohne .git/node_modules/bin/obj)"}}}},
      {"name":"datei_lesen","description":"Liest eine Textdatei zeilenweise mit Zeilennummern.",
       "inputSchema":{"type":"object","required":["pfad"],"properties":{
         "pfad":{"type":"string"},
         "ab_zeile":{"type":"integer","description":"Erste Zeile (ab 1), Standard 1"},
         "zeilen":{"type":"integer","description":"Anzahl Zeilen, Standard 200, max. 600"}}}},
      {"name":"datei_suchen","description":"Sucht einen Text (ohne Groß/Klein) in Dateien des Arbeitsordners und gibt Treffer mit Datei:Zeile aus.",
       "inputSchema":{"type":"object","required":["text"],"properties":{
         "text":{"type":"string"},
         "pfad":{"type":"string","description":"Unterordner, Standard Arbeitsordner"}}}},
      {"name":"datei_schreiben","description":"Erstellt oder überschreibt eine Textdatei vollständig (Bestätigung durch den Nutzer).",
       "inputSchema":{"type":"object","required":["pfad","inhalt"],"properties":{
         "pfad":{"type":"string"},"inhalt":{"type":"string"}}}},
      {"name":"datei_ersetzen","description":"Ersetzt in einer Datei genau eine Fundstelle von alt durch neu (Bestätigung durch den Nutzer). alt muss exakt und eindeutig vorkommen.",
       "inputSchema":{"type":"object","required":["pfad","alt","neu"],"properties":{
         "pfad":{"type":"string"},"alt":{"type":"string"},"neu":{"type":"string"}}}},
      {"name":"befehl_ausfuehren","description":"Führt einen Shell-Befehl aus (Linux: bash, Windows: PowerShell) und liefert Exit-Code und Ausgabe (Bestätigung durch den Nutzer). Unter Linux darf der Befehl sudo enthalten; das Passwort gibt der Nutzer am PC ein.",
       "inputSchema":{"type":"object","required":["befehl"],"properties":{
         "befehl":{"type":"string"},
         "arbeitsverzeichnis":{"type":"string","description":"Relativ zum Arbeitsordner, Standard Arbeitsordner"},
         "timeout_sekunden":{"type":"integer","description":"Standard 120, max. 1800"}}}}
    ]
    """)!;

    public static async Task<JsonObject?> VerarbeitenAsync(JsonObject? anfrage, int benutzerId,
        PcBrueckeVermittlung vermittlung, CancellationToken abbruch)
    {
        if (anfrage is null)
            return Fehler(null, -32600, "Invalid Request");
        var id = anfrage["id"];
        var methode = S(anfrage["method"]) ?? "";
        if (id is null)
            return null; // Benachrichtigung (z. B. notifications/initialized)

        switch (methode)
        {
            case "initialize":
                var version = S(anfrage["params"]?["protocolVersion"]) ?? "2025-06-18";
                return Antwort(id, new JsonObject
                {
                    ["protocolVersion"] = version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "blueprinthub-pc-bruecke", ["version"] = PcBrueckeVermittlung.Version },
                    ["instructions"] = Anleitung
                });
            case "ping":
                return Antwort(id, new JsonObject());
            case "tools/list":
                return Antwort(id, new JsonObject { ["tools"] = Werkzeuge.DeepClone() });
            case "tools/call":
                var name = S(anfrage["params"]?["name"]) ?? "";
                if (!Werkzeuge.Any(w => S(w?["name"]) == name))
                    return Fehler(id, -32602, "Unbekanntes Werkzeug: " + name);
                var argumente = anfrage["params"]?["arguments"] as JsonObject ?? new JsonObject();
                PcBrueckeVermittlung.Ergebnis ergebnis;
                if (name == "pc_info" && vermittlung.IstVerbunden(benutzerId, out var info))
                    ergebnis = new(true, info);
                else
                    ergebnis = await vermittlung.AusfuehrenAsync(benutzerId, name,
                        (JsonObject)argumente.DeepClone(), abbruch);
                return Antwort(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = ergebnis.Text }),
                    ["isError"] = !ergebnis.Ok
                });
            default:
                return Fehler(id, -32601, "Method not found: " + methode);
        }
    }
}
