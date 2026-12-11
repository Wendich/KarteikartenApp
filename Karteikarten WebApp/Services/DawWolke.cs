using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Die openDAW-Sicherung: openDAW legt seine Projekte sonst nur im Browser ab (OPFS,
/// Ordner „projects/v1/&lt;Nummer&gt;“). Das ist an genau diesen Browser auf genau diesem
/// Rechner gebunden – ein zweiter PC sieht nichts davon, und „Browserdaten löschen“
/// nimmt alles mit. openDAW bringt dafür selbst eine Sicherung auf einen eigenen Server
/// mit („Custom Server“) und liefert als Vorlage eine PHP-Datei. Diese Seite kann kein
/// PHP, deshalb ist hier dasselbe Protokoll in C# nachgebaut – mit einem Unterschied:
/// die Dateien liegen im Ordner des <b>angemeldeten Kontos</b>.
///
/// Das Protokoll (acestep-fremd, aus packages/app/studio/src/custom-server/opendaw-server.php):
///
///   GET  ?action=alive                      → {"version":1}
///   GET  ?action=exists&amp;path=…              → {"exists":true|false}
///   GET  ?action=download&amp;path=…            → die Bytes der Datei
///   GET  ?action=list&amp;path=…                → {"names":[…]}
///   POST ?action=delete&amp;path=…
///   POST ?action=upload&amp;path=…              Rumpf = die Bytes
///   POST ?action=chunk&amp;session=…&amp;index=…    Rumpf = ein Stück von 1 MiB
///   POST ?action=commit&amp;session=…&amp;path=…&amp;count=…&amp;size=…
///
/// Der Token steht im Kopf „X-OpenDAW-Token“; gespeichert ist nur sein Hash. Dateien
/// liegen als „&lt;Pfad&gt;.bin“, Ordner als Ordner – genau wie in der PHP-Vorlage, sonst
/// findet openDAW seine Sicherung nicht wieder (es fragt „list“ nach „project.od“).
///
/// Die Adresse muss auf „opendaw.php“ enden: openDAW hängt den Namen selbst an, wenn man
/// im Dialog nur den Ordner einträgt (CustomServerDialogs.tsx, withFileName).
/// </summary>
public static class DawWolke
{
    /// <summary>Die Seite mit Token, Anleitung und Download.</summary>
    public const string Pfad = "/dawwolke";

    /// <summary>Der Endpunkt, den openDAW anspricht.</summary>
    public const string EndpunktPfad = "/dawwolke/opendaw.php";

    /// <summary>Fassung des Protokolls (openDAW prüft sie beim Verbinden).</summary>
    public const int Fassung = 1;

    /// <summary>Vorsatz jedes Tokens – macht ihn in Protokollen erkennbar.</summary>
    public const string TokenPraefix = "bhdaw_";

    /// <summary>
    /// Größte Menge, die ein einzelner Aufruf schreiben darf. openDAW schneidet alles über
    /// 1 MiB selbst in Stücke (CustomServerHandler.ChunkSize), 8 MiB sind also reichlich.
    /// </summary>
    public const long HoechstBytesAufruf = 8L * 1024 * 1024;

    private const string TmpOrdner = ".tmp";
    private const string SitzungsOrdner = ".sessions";
    private static readonly TimeSpan Veraltet = TimeSpan.FromHours(24);

    /// <summary>Belegte Bytes je Konto. Wird bei „alive“ neu gezählt und bei jedem Schreiben erhöht.</summary>
    private static readonly ConcurrentDictionary<int, long> Belegt = new();

    public static string Ordner(IConfiguration einstellungen)
        => einstellungen["DawWolke:Ordner"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "daw-wolke");

    /// <summary>Platz je Konto in Bytes (Vorgabe 2 GB).</summary>
    public static long Kontingent(IConfiguration einstellungen)
        => (long.TryParse(einstellungen["DawWolke:KontingentMb"], out var mb) && mb > 0 ? mb : 2048) * 1024 * 1024;

    /// <summary>Der Ordner eines Kontos. Benannt nach der Kontonummer, nicht nach dem Namen.</summary>
    public static string KontoOrdner(IConfiguration einstellungen, int benutzerId)
        => Path.Combine(Ordner(einstellungen), benutzerId.ToString());

    public static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));

    /// <summary>Erzeugt einen neuen Token (der alte gilt danach nicht mehr) und gibt ihn einmalig zurück.</summary>
    public static async Task<string> NeuerTokenAsync(AppDbContext db, int benutzerId)
    {
        var token = TokenPraefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var vorhanden = await db.DawWolkeSchluessel.SingleOrDefaultAsync(d => d.BenutzerId == benutzerId);
        if (vorhanden is null)
            db.DawWolkeSchluessel.Add(new DawWolkeSchluessel
                { BenutzerId = benutzerId, Hash = Hash(token), Erstellt = DateTime.UtcNow });
        else
        {
            vorhanden.Hash = Hash(token);
            vorhanden.Erstellt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        return token;
    }

    // ---- Pfade ------------------------------------------------------------------------

    /// <summary>
    /// Zerlegt den Pfad aus der Anfrage. Dieselben Regeln wie in der PHP-Vorlage: keine leeren
    /// Stücke, keins darf mit einem Punkt beginnen (sonst käme man an .tmp und .sessions),
    /// höchstens 200 Zeichen, keine Steuer- oder Sonderzeichen. null heißt „nicht erlaubt“.
    /// </summary>
    private static string[]? Segmente(string? pfad)
    {
        if (string.IsNullOrEmpty(pfad)) return [];
        var teile = pfad.Split('/');
        foreach (var teil in teile)
        {
            if (teil.Length == 0 || teil.Length > 200 || teil[0] == '.') return null;
            foreach (var zeichen in teil)
                if (zeichen < 0x20 || zeichen == 0x7f || "\\:*?\"<>|".Contains(zeichen)) return null;
        }
        return teile;
    }

    private static string OrdnerPfad(string wurzel, string[] teile)
        => teile.Length == 0 ? wurzel : Path.Combine(wurzel, Path.Combine(teile));

    private static string DateiPfad(string wurzel, string[] teile)
        => OrdnerPfad(wurzel, teile) + ".bin";

    /// <summary>Sicherheitsnetz: der Pfad muss im Kontoordner bleiben.</summary>
    private static bool Innerhalb(string wurzel, string pfad)
    {
        var basis = Path.GetFullPath(wurzel);
        var ziel = Path.GetFullPath(pfad);
        return ziel == basis || ziel.StartsWith(basis + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string KontoVorbereiten(IConfiguration einstellungen, int benutzerId)
    {
        var wurzel = KontoOrdner(einstellungen, benutzerId);
        Directory.CreateDirectory(Path.Combine(wurzel, TmpOrdner));
        Directory.CreateDirectory(Path.Combine(wurzel, SitzungsOrdner));
        return wurzel;
    }

    private static long OrdnerGroesse(string wurzel)
    {
        if (!Directory.Exists(wurzel)) return 0;
        long summe = 0;
        foreach (var datei in Directory.EnumerateFiles(wurzel, "*", SearchOption.AllDirectories))
            try { summe += new FileInfo(datei).Length; } catch (IOException) { /* gerade gelöscht */ }
        return summe;
    }

    private static void VeralteteWeg(string ordner)
    {
        if (!Directory.Exists(ordner)) return;
        var grenze = DateTime.UtcNow - Veraltet;
        foreach (var eintrag in Directory.EnumerateFileSystemEntries(ordner))
            try
            {
                if (Directory.Exists(eintrag))
                {
                    if (Directory.GetLastWriteTimeUtc(eintrag) < grenze) Directory.Delete(eintrag, true);
                }
                else if (File.GetLastWriteTimeUtc(eintrag) < grenze) File.Delete(eintrag);
            }
            catch (IOException) { /* nicht wichtig */ }
    }

    // ---- Der Endpunkt -----------------------------------------------------------------

    /// <summary>Hängt den Endpunkt in die Anwendung. Anmeldung läuft über den Token, nicht über das Plätzchen.</summary>
    public static void Registrieren(WebApplication app)
    {
        app.MapMethods(EndpunktPfad, ["GET", "POST", "OPTIONS"],
                async (HttpContext kontext, AppDbContext db, IConfiguration einstellungen)
                    => await BehandelnAsync(kontext, db, einstellungen))
            .AllowAnonymous().DisableAntiforgery().RequireRateLimiting("daw-wolke");
    }

    private static async Task<IResult> BehandelnAsync(HttpContext kontext, AppDbContext db, IConfiguration einstellungen)
    {
        kontext.Response.Headers["Cache-Control"] = "no-store";

        // Fremde Herkunft gar nicht erst beantworten. openDAW läuft hier auf derselben
        // Adresse; ein anderer Ursprung wäre jemand, der den Token abgefangen hat.
        var herkunft = kontext.Request.Headers.Origin.ToString();
        if (herkunft.Length > 0)
        {
            var eigen = kontext.Request.Scheme + "://" + kontext.Request.Host;
            if (!string.Equals(herkunft, eigen, StringComparison.OrdinalIgnoreCase))
                return Fehler(403, "origin");
        }
        if (HttpMethods.IsOptions(kontext.Request.Method))
        {
            kontext.Response.Headers["Allow"] = "GET, POST";
            return Results.StatusCode(204);
        }
        if (!Sicher(kontext)) return Fehler(403, "https");

        var token = kontext.Request.Headers["X-OpenDAW-Token"].ToString().Trim();
        if (token.Length == 0) return Fehler(401, "token");
        var hash = Hash(token);
        var eintrag = await db.DawWolkeSchluessel.AsNoTracking().SingleOrDefaultAsync(d => d.Hash == hash);
        if (eintrag is null || !await db.Benutzer.AnyAsync(b => b.Id == eintrag.BenutzerId))
            return Fehler(401, "token");
        var benutzerId = eintrag.BenutzerId;

        var aufgabe = kontext.Request.Query["action"].ToString();
        var lesen = aufgabe is "alive" or "exists" or "download" or "list";
        var schreiben = aufgabe is "delete" or "upload" or "chunk" or "commit";
        if (lesen && !HttpMethods.IsGet(kontext.Request.Method)) return Fehler(405, "method");
        if (schreiben && !HttpMethods.IsPost(kontext.Request.Method)) return Fehler(405, "method");
        if (!lesen && !schreiben) return Fehler(400, "action");

        var wurzel = KontoVorbereiten(einstellungen, benutzerId);
        var teile = Segmente(kontext.Request.Query["path"].ToString());
        if (teile is null) return Fehler(400, "path");

        switch (aufgabe)
        {
            case "alive":
                VeralteteWeg(Path.Combine(wurzel, TmpOrdner));
                VeralteteWeg(Path.Combine(wurzel, SitzungsOrdner));
                Belegt[benutzerId] = OrdnerGroesse(wurzel);
                return Results.Json(new { version = Fassung });

            case "exists":
                return Results.Json(new
                {
                    exists = teile.Length == 0
                             || File.Exists(DateiPfad(wurzel, teile))
                             || Directory.Exists(OrdnerPfad(wurzel, teile))
                });

            case "download":
            {
                var datei = DateiPfad(wurzel, teile);
                if (!Innerhalb(wurzel, datei)) return Fehler(400, "path");
                if (!File.Exists(datei)) return Fehler(404, "not-found");
                return Results.File(datei, "application/octet-stream");
            }

            case "list":
            {
                var ordner = OrdnerPfad(wurzel, teile);
                if (!Innerhalb(wurzel, ordner)) return Fehler(400, "path");
                var namen = new List<string>();
                if (Directory.Exists(ordner))
                {
                    foreach (var unterordner in Directory.EnumerateDirectories(ordner))
                    {
                        var name = Path.GetFileName(unterordner);
                        if (!name.StartsWith('.')) namen.Add(name);
                    }
                    foreach (var datei in Directory.EnumerateFiles(ordner, "*.bin"))
                    {
                        var name = Path.GetFileName(datei);
                        if (!name.StartsWith('.')) namen.Add(name[..^4]);
                    }
                }
                return Results.Json(new { names = namen });
            }

            case "delete":
            {
                if (teile.Length == 0) return Fehler(400, "path");
                var datei = DateiPfad(wurzel, teile);
                var ordner = OrdnerPfad(wurzel, teile);
                if (!Innerhalb(wurzel, datei) || !Innerhalb(wurzel, ordner)) return Fehler(400, "path");
                try
                {
                    if (File.Exists(datei)) File.Delete(datei);
                    if (Directory.Exists(ordner)) Directory.Delete(ordner, true);
                }
                catch (IOException) { return Fehler(500, "storage"); }
                Belegt[benutzerId] = OrdnerGroesse(wurzel);
                return Results.Json(new { });
            }

            case "upload":
            {
                if (teile.Length == 0) return Fehler(400, "path");
                var ziel = DateiPfad(wurzel, teile);
                if (!Innerhalb(wurzel, ziel)) return Fehler(400, "path");
                var (ok, grund, zwischen) = await KoerperInZwischendateiAsync(kontext, wurzel, einstellungen, benutzerId);
                if (!ok) return Fehler(grund == "too-large" ? 413 : 507, grund);
                return Ablegen(zwischen!, ziel, wurzel, benutzerId);
            }

            case "chunk":
            {
                var sitzung = SitzungsPfad(wurzel, kontext);
                if (sitzung is null) return Fehler(400, "session");
                if (!ZahlAusAnfrage(kontext, "index", 0, out var index)) return Fehler(400, "index");
                Directory.CreateDirectory(sitzung);
                var (ok, grund, zwischen) = await KoerperInZwischendateiAsync(kontext, wurzel, einstellungen, benutzerId);
                if (!ok) return Fehler(grund == "too-large" ? 413 : 507, grund);
                try
                {
                    File.Move(zwischen!, Path.Combine(sitzung, index.ToString("D8")), true);
                    Directory.SetLastWriteTimeUtc(sitzung, DateTime.UtcNow);
                }
                catch (IOException)
                {
                    Weg(zwischen!);
                    return Fehler(507, "storage");
                }
                return Results.Json(new { });
            }

            case "commit":
            {
                if (teile.Length == 0) return Fehler(400, "path");
                var ziel = DateiPfad(wurzel, teile);
                if (!Innerhalb(wurzel, ziel)) return Fehler(400, "path");
                var sitzung = SitzungsPfad(wurzel, kontext);
                if (sitzung is null) return Fehler(400, "session");
                if (!ZahlAusAnfrage(kontext, "count", 1, out var anzahl)) return Fehler(400, "count");
                if (!ZahlAusAnfrage(kontext, "size", 0, out var groesse)) return Fehler(400, "size");
                if (!Directory.Exists(sitzung))
                    // Schon zusammengesetzt und die Antwort ging unterwegs verloren: dann ist alles gut.
                    return File.Exists(ziel) && new FileInfo(ziel).Length == groesse
                        ? Results.Json(new { })
                        : Fehler(409, "missing-chunk");
                var zwischen = Path.Combine(wurzel, TmpOrdner, Guid.NewGuid().ToString("N"));
                long gesamt = 0;
                try
                {
                    await using (var ausgabe = File.Create(zwischen))
                        for (var i = 0; i < anzahl; i++)
                        {
                            var stueck = Path.Combine(sitzung, i.ToString("D8"));
                            if (!File.Exists(stueck))
                            {
                                await ausgabe.DisposeAsync();
                                Weg(zwischen);
                                return Fehler(409, "missing-chunk");
                            }
                            await using var eingabe = File.OpenRead(stueck);
                            await eingabe.CopyToAsync(ausgabe);
                            gesamt += new FileInfo(stueck).Length;
                        }
                }
                catch (IOException)
                {
                    Weg(zwischen);
                    return Fehler(507, "storage");
                }
                if (gesamt != groesse)
                {
                    Weg(zwischen);
                    return Fehler(409, "size");
                }
                var antwort = Ablegen(zwischen, ziel, wurzel, benutzerId);
                try { Directory.Delete(sitzung, true); } catch (IOException) { /* nicht wichtig */ }
                return antwort;
            }
        }
        return Fehler(400, "action");
    }

    private static IResult Ablegen(string zwischen, string ziel, string wurzel, int benutzerId)
    {
        if (Directory.Exists(ziel[..^4]))
        {
            Weg(zwischen);
            return Fehler(409, "is-folder");
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
            var vorher = File.Exists(ziel) ? new FileInfo(ziel).Length : 0;
            var neu = new FileInfo(zwischen).Length;
            File.Move(zwischen, ziel, true);
            Belegt.AddOrUpdate(benutzerId, neu, (_, alt) => Math.Max(0, alt - vorher + neu));
        }
        catch (IOException)
        {
            Weg(zwischen);
            return Fehler(507, "storage");
        }
        return Results.Json(new { });
    }

    /// <summary>Nimmt den Rumpf der Anfrage in eine Zwischendatei – mit Blick auf Kontingent und Größe.</summary>
    private static async Task<(bool, string, string?)> KoerperInZwischendateiAsync(
        HttpContext kontext, string wurzel, IConfiguration einstellungen, int benutzerId)
    {
        var kontingent = Kontingent(einstellungen);
        var belegt = Belegt.GetOrAdd(benutzerId, _ => OrdnerGroesse(wurzel));
        var frei = Math.Max(0, kontingent - belegt);
        var grenze = Math.Min(HoechstBytesAufruf, frei);
        if (kontext.Request.ContentLength is { } angekuendigt && angekuendigt > grenze)
            return (false, frei < HoechstBytesAufruf ? "quota" : "too-large", null);

        var zwischen = Path.Combine(wurzel, TmpOrdner, Guid.NewGuid().ToString("N"));
        long geschrieben = 0;
        try
        {
            await using var ausgabe = File.Create(zwischen);
            var puffer = new byte[64 * 1024];
            while (true)
            {
                var gelesen = await kontext.Request.Body.ReadAsync(puffer, kontext.RequestAborted);
                if (gelesen == 0) break;
                geschrieben += gelesen;
                if (geschrieben > grenze)
                {
                    await ausgabe.DisposeAsync();
                    Weg(zwischen);
                    return (false, frei < HoechstBytesAufruf ? "quota" : "too-large", null);
                }
                await ausgabe.WriteAsync(puffer.AsMemory(0, gelesen), kontext.RequestAborted);
            }
        }
        catch (Exception fehler) when (fehler is IOException or OperationCanceledException)
        {
            Weg(zwischen);
            return (false, "storage", null);
        }
        if (kontext.Request.ContentLength is { } erwartet && erwartet != geschrieben)
        {
            Weg(zwischen);
            return (false, "too-large", null);
        }
        return (true, "", zwischen);
    }

    private static string? SitzungsPfad(string wurzel, HttpContext kontext)
    {
        var sitzung = kontext.Request.Query["session"].ToString();
        if (!Guid.TryParseExact(sitzung, "D", out _)) return null;
        return Path.Combine(wurzel, SitzungsOrdner, sitzung.ToLowerInvariant());
    }

    private static bool ZahlAusAnfrage(HttpContext kontext, string name, int kleinster, out int wert)
        => int.TryParse(kontext.Request.Query[name].ToString(), out wert) && wert >= kleinster;

    private static void Weg(string datei)
    {
        try { if (File.Exists(datei)) File.Delete(datei); } catch (IOException) { /* nicht wichtig */ }
    }

    /// <summary>
    /// openDAW spricht nur mit einem Server über HTTPS (Ausnahme: localhost, dafür ist der
    /// Testserver da). Hinter Cloudflare steht das Verfahren in X-Forwarded-Proto.
    /// </summary>
    private static bool Sicher(HttpContext kontext)
    {
        if (kontext.Request.IsHttps) return true;
        if (string.Equals(kontext.Request.Headers["X-Forwarded-Proto"].ToString(), "https",
                StringComparison.OrdinalIgnoreCase)) return true;
        var rechner = kontext.Request.Host.Host;
        return rechner is "localhost" or "127.0.0.1" or "::1";
    }

    private static IResult Fehler(int status, string grund) => Results.Json(new { error = grund }, statusCode: status);

    // ---- Für die Seite: Projekte auflisten und herunterladen --------------------------

    /// <summary>Ein Projekt in der Sicherung, so wie es die Seite anzeigt.</summary>
    public sealed record Projekt(string Kennung, string Name, string Geaendert, long Bytes, bool Vollstaendig);

    /// <summary>
    /// Liest den Katalog „projects/index.json“, den openDAW beim Sichern mitschreibt
    /// (Kennung → Name, modified, created …), und schaut für jedes Projekt nach den Dateien.
    /// </summary>
    public static IReadOnlyList<Projekt> Projekte(IConfiguration einstellungen, int benutzerId)
    {
        var wurzel = KontoOrdner(einstellungen, benutzerId);
        var katalog = Path.Combine(wurzel, "projects", "index.json.bin");
        if (!File.Exists(katalog)) return [];
        JsonObject? inhalt;
        try { inhalt = JsonNode.Parse(File.ReadAllText(katalog)) as JsonObject; }
        catch (JsonException) { return []; }
        if (inhalt is null) return [];

        var liste = new List<Projekt>();
        foreach (var (kennung, wert) in inhalt)
        {
            if (!SauberKennung(kennung)) continue;
            var ordner = Path.Combine(wurzel, "projects", kennung);
            var projektdatei = Path.Combine(ordner, "project.od.bin");
            var name = (wert as JsonObject)?["name"]?.GetValue<string>() ?? kennung;
            var geaendert = (wert as JsonObject)?["modified"]?.ToString() ?? "";
            var bytes = Directory.Exists(ordner) ? OrdnerGroesse(ordner) : 0;
            liste.Add(new Projekt(kennung, name, geaendert, bytes,
                File.Exists(projektdatei) && File.Exists(Path.Combine(ordner, "meta.json.bin"))));
        }
        return liste.OrderByDescending(p => p.Geaendert).ToList();
    }

    /// <summary>Wie viel die Sicherung eines Kontos insgesamt belegt.</summary>
    public static long BelegtBytes(IConfiguration einstellungen, int benutzerId)
        => OrdnerGroesse(KontoOrdner(einstellungen, benutzerId));

    /// <summary>Nur die Form prüfen, bevor eine Kennung aus dem Katalog zu einem Pfad wird.</summary>
    public static bool SauberKennung(string kennung)
        => Guid.TryParseExact(kennung, "D", out _);

    /// <summary>
    /// Baut aus den gesicherten Dateien ein Projektbündel (.odb), wie es openDAWs
    /// „Save Bundle File to Disk…“ schreibt: ein ZIP mit „version“, „uuid“ (16 rohe Bytes),
    /// „project.od“, „meta.json“ und – falls vorhanden – „image.bin“.
    ///
    /// Die Samples bleiben außen vor: in der Sicherung liegen sie als „samples/&lt;Kennung&gt;.wav“,
    /// im Bündel erwartet openDAW je Sample einen Ordner mit audio.wav, peaks.bin und meta.json –
    /// und peaks.bin lässt sich hier nicht berechnen. Sie kommen über „Sync“ auf den anderen
    /// Rechner; das Bündel ist die Sicherung des Projekts selbst.
    /// </summary>
    public static byte[]? Buendel(IConfiguration einstellungen, int benutzerId, string kennung)
    {
        if (!SauberKennung(kennung)) return null;
        var ordner = Path.Combine(KontoOrdner(einstellungen, benutzerId), "projects", kennung);
        var projekt = Path.Combine(ordner, "project.od.bin");
        var meta = Path.Combine(ordner, "meta.json.bin");
        if (!File.Exists(projekt) || !File.Exists(meta)) return null;

        using var speicher = new MemoryStream();
        using (var zip = new ZipArchive(speicher, ZipArchiveMode.Create, true))
        {
            Eintrag(zip, "version", "1"u8.ToArray());
            Eintrag(zip, "uuid", KennungBytes(kennung));
            Eintrag(zip, "project.od", File.ReadAllBytes(projekt));
            Eintrag(zip, "meta.json", File.ReadAllBytes(meta));
            var bild = Path.Combine(ordner, "image.bin.bin");
            if (File.Exists(bild)) Eintrag(zip, "image.bin", File.ReadAllBytes(bild));
        }
        return speicher.ToArray();
    }

    /// <summary>Die ganze Sicherung eines Kontos als ZIP – Dateinamen ohne das „.bin“.</summary>
    public static byte[] AllesZip(IConfiguration einstellungen, int benutzerId)
    {
        var wurzel = KontoOrdner(einstellungen, benutzerId);
        using var speicher = new MemoryStream();
        using (var zip = new ZipArchive(speicher, ZipArchiveMode.Create, true))
        {
            if (Directory.Exists(wurzel))
                foreach (var datei in Directory.EnumerateFiles(wurzel, "*.bin", SearchOption.AllDirectories))
                {
                    var relativ = Path.GetRelativePath(wurzel, datei).Replace(Path.DirectorySeparatorChar, '/');
                    if (relativ.StartsWith('.')) continue;
                    Eintrag(zip, relativ[..^4], File.ReadAllBytes(datei));
                }
        }
        return speicher.ToArray();
    }

    private static void Eintrag(ZipArchive zip, string name, byte[] daten)
    {
        var eintrag = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var strom = eintrag.Open();
        strom.Write(daten);
    }

    /// <summary>
    /// Die 16 Bytes einer Kennung. Achtung: openDAW liest sie der Reihe nach (uuid.ts,
    /// UUID.parse), .NET würde bei Guid.ToByteArray die ersten drei Felder umdrehen.
    /// </summary>
    private static byte[] KennungBytes(string kennung)
    {
        var hex = kennung.Replace("-", "");
        var bytes = new byte[16];
        for (var i = 0; i < 16; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return bytes;
    }
}
