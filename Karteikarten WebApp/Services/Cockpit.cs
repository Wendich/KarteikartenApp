using System.Collections.Concurrent;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services.Boerse;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Eine Arbeit auf dem Server. Zustand: laeuft, wartet oder pause. Nie Inhalte (Liedtexte, Kartenthemen), nur was für eine Arbeit es ist.</summary>
/// <param name="Prozent">0 bis 100, −1 = unbekannt</param>
/// <param name="Seit">Unixzeit, 0 = unbekannt</param>
public sealed record CockpitZeile(string Symbol, string Titel, string Benutzer, string Text, double Prozent = -1, long Seit = 0, string Zustand = "laeuft")
{
    public static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();
}

/// <summary>
/// Wer war zuletzt in welchem Bereich, und welche Anfragen dauern gerade länger? Nur für das Master-Cockpit (/statistik/cockpit, nur ADM und test).
/// Nur im Arbeitsspeicher, nur angemeldete Konten, nur der Bereich („Notizen“) und nie Adresse, Titel oder Inhalt; nach 24 Stunden vergessen. So steht es auch in der
/// Datenschutzerklärung (Abschnitt 4b): Wer hier mehr festhält, muss sie mit ändern.
/// </summary>
public sealed class Anwesenheit
{
    private const int Merken = 8;
    private static readonly TimeSpan Vergessen = TimeSpan.FromHours(24);
    public sealed record Besuch(string Bereich, DateTime Zuletzt);
    private sealed record Anfrage(string Benutzer, string Bereich, DateTime Seit);
    private readonly ConcurrentDictionary<string, List<Besuch>> _konten = new();
    private readonly ConcurrentDictionary<long, Anfrage> _offen = new();
    private long _nr;

    /// <summary>Ordner unter Pages → Name des Bereichs. Was hier fehlt, heißt wie sein Ordner.</summary>
    private static readonly Dictionary<string, string> Bereiche = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ApiChat"] = "KI-Chat", ["BildBearbeiten"] = "Bild bearbeiten", ["Boerse"] = "Börsenspiel", ["Community"] = "Community", ["Daw"] = "openDAW", ["DawWolke"] = "openDAW-Sicherung", ["Demo"] = "Demo",
        ["FotoRetten"] = "Foto retten", ["Himmel"] = "Himmel", ["Index"] = "Startseite", ["Info"] = "Info & Wiki", ["Karten"] = "Karteikarten", ["KartenKi"] = "Karteikarten-KI", ["Konto"] = "Konto", ["Lernen"] = "Lernen",
        ["Lernstatistik"] = "Lernstatistik", ["Liedumbau"] = "Lied umbauen", ["Musik"] = "Musik erzeugen", ["Nachrichten"] = "Nachrichten", ["Noten"] = "Noten erkennen", ["Notizen"] = "Notizen", ["Plaene"] = "Pläne",
        ["Spiele"] = "Spiele", ["Stapel"] = "Stapel", ["Statistik"] = "Statistiken", ["Stemtrennung"] = "Rhythmus-Separierung", ["Suche"] = "Suche", ["Taschenrechner"] = "Taschenrechner", ["Universum"] = "Universum",
        ["Werkzeuge"] = "Werkzeuge", ["Wetter"] = "Wetter", ["Heute"] = "Wetter", ["Privacy"] = "Datenschutz", ["Impressum"] = "Impressum", ["Nutzungsbedingungen"] = "Nutzungsbedingungen",
    };
    /// <summary>Reiter des Börsenspiels, wie VIEW_NAME in app.js. Der Browser schickt nur die Kennung; Unbekanntes wird verworfen.</summary>
    private static readonly Dictionary<string, string> Reiter = new()
    {
        ["kaufsuche"] = "Kaufsätze Bruteforce", ["coinanalyse"] = "Coin-Analyse", ["tagestraining"] = "Tagestraining", ["overview"] = "Depot", ["trade"] = "Handeln", ["orders"] = "Orders", ["watch"] = "Watchlist", ["kursbereiche"] = "Kursbereiche", ["tx"] = "Transaktionen", ["plans"] = "Sparpläne",
        ["training"] = "Kauftraining", ["tief"] = "Kauftraining, gründlich", ["massentest"] = "Massentest", ["live"] = "Live", ["kiteam"] = "KI-Team", ["kihandel"] = "KI-Handel", ["kitraining"] = "Live KI Training", ["autosaetze"] = "Auf Zeitspanne prüfen",
        ["fonds"] = "Eigene Fonds", ["rank"] = "Rangliste", ["krypto"] = "Krypto", ["stufe1"] = "Stufe 1", ["stufe2"] = "Stufe 2", ["stufe3"] = "Stufe 3", ["tops"] = "Tops & Flops",
    };

    public async Task MitschreibenAsync(HttpContext k, Func<Task> weiter)
    {
        if (k.User.Identity is not { IsAuthenticated: true, Name: { Length: > 0 } name } || k.GetEndpoint() is not { } ziel || k.WebSockets.IsWebSocketRequest) { await weiter(); return; }
        var seite = ziel.Metadata.GetMetadata<PageActionDescriptor>()?.ViewEnginePath;
        var boerse = k.Request.Path.StartsWithSegments("/boerse/api", out var rest);
        var bereich = seite is null ? null : seite.Equals("/Statistik/Cockpit", StringComparison.OrdinalIgnoreCase) ? "Master-Cockpit" : Name(seite.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Index");
        if (bereich is not null) Gesehen(name, bereich);
        else if (boerse && rest == "/state" && Reiter.TryGetValue(k.Request.Headers["X-Reiter"].ToString(), out var reiter)) Gesehen(name, "Börsenspiel: " + reiter);

        // Trainings im Börsenspiel melden sich selbst mit Fortschritt, hier fehlte nur der Assistent.
        if (boerse) bereich = rest.StartsWithSegments("/assistent") ? "Börsen-Assistent" : rest.StartsWithSegments("/firma") ? "Firmentexte im Börsenspiel" : null;
        else bereich ??= Endpunkt(k.Request.Path);
        if (bereich is null) { await weiter(); return; }
        var nr = Interlocked.Increment(ref _nr);
        _offen[nr] = new(name, bereich, DateTime.UtcNow);
        try { await weiter(); } finally { _offen.TryRemove(nr, out _); }
    }
    private static string Name(string ordner) => Bereiche.GetValueOrDefault(ordner, ordner);
    private static string? Endpunkt(PathString p) => p.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() switch
    {
        "uebersetzen" or "uebersetzer" => "Übersetzer", "vereinfachen" => "Einfache Sprache", "vorlesen" => "Vorlesen", "sprachpruefung" => "Rechtschreibprüfung", _ => null,
    };

    private void Gesehen(string name, string bereich)
    {
        var l = _konten.GetOrAdd(name, _ => []);
        lock (l)
        {
            l.RemoveAll(x => x.Bereich == bereich);
            l.Insert(0, new(bereich, DateTime.UtcNow));
            if (l.Count > Merken) l.RemoveRange(Merken, l.Count - Merken);
        }
    }

    public IEnumerable<(string Name, Besuch[] Besuche)> Konten()
    {
        var ab = DateTime.UtcNow - Vergessen;
        var aus = new List<(string, Besuch[])>();
        foreach (var (name, l) in _konten)
            lock (l)
            {
                l.RemoveAll(x => x.Zuletzt < ab);
                if (l.Count > 0) aus.Add((name, [.. l])); else _konten.TryRemove(name, out _);
            }
        return aus.OrderByDescending(x => x.Item2[0].Zuletzt);
    }
    /// <summary>Räumt auch dann, wenn niemand das Cockpit öffnet.</summary>
    public void Aufraeumen() => Konten();

    /// <summary>Anfragen, die schon länger als zwei Sekunden rechnen: Chat, Übersetzer, Texterkennung …</summary>
    public IEnumerable<CockpitZeile> Lange() => _offen.Values.Where(x => DateTime.UtcNow - x.Seit > TimeSpan.FromSeconds(2)).OrderBy(x => x.Seit)
        .Select(x => new CockpitZeile("💬", x.Bereich, x.Benutzer, "Eine Anfrage wird gerade bearbeitet", Seit: CockpitZeile.Unix(x.Seit)));
}

/// <summary>Vergisst stündlich, was älter als 24 Stunden ist.</summary>
public sealed class AnwesenheitAufraeumer(Anwesenheit a) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        using var uhr = new PeriodicTimer(TimeSpan.FromHours(1));
        try { while (await uhr.WaitForNextTickAsync(ende)) a.Aufraeumen(); } catch (OperationCanceledException) { }
    }
}

/// <summary>Sammelt für das Master-Cockpit ein, was gerade läuft. Jeder Dienst meldet seine Zeilen selbst (Methode Cockpit). Ein neuer langer Dienst gehört unten in die Liste.</summary>
public sealed class CockpitSammler(Anwesenheit anwesenheit, Grafikkarte karte, KartenKiAuftraege karten, Musik.MusikAuftraege musik, Stems.StemAuftraege stems, Noten.NotenAuftraege noten,
    BoersenMassentest massentest, BoersenMeister meister, KiTraining ki, BoersenKaufsuche kaufsuche, BoersenCoinAnalyse coins, BoersenTagestraining tage, AppDbContext db, ILogger<CockpitSammler> logger)
{
    public async Task<object> StandAsync(CancellationToken abbruch)
    {
        var zeilen = new List<CockpitZeile>();
        // Fällt ein Dienst aus, zeigt das Cockpit die anderen trotzdem.
        foreach (var quelle in new Func<IEnumerable<CockpitZeile>>[] { karten.Cockpit, musik.Cockpit, stems.Cockpit, noten.Cockpit, kaufsuche.Cockpit, coins.Cockpit, tage.Cockpit, massentest.Cockpit, meister.Cockpit, ki.Cockpit, BoersenFortschritt.Cockpit, anwesenheit.Lange, Programme })
            try { zeilen.AddRange(quelle()); }
            catch (Exception ex) { logger.LogWarning(ex, "Cockpit: eine Quelle antwortet nicht"); }
        var jetzt = DateTime.UtcNow;
        var tag = DateTime.Now.AddDays(-1);
        var modell = await db.Modellnutzungen.AsNoTracking().Where(x => x.Zeitpunkt >= tag).OrderByDescending(x => x.Zeitpunkt).Take(12).Select(x => new { x.Benutzer, x.Dienst, x.Zeitpunkt, x.DauerMs, x.Erfolg }).ToListAsync(abbruch);
        var g = karte.Jetzt();
        return new
        {
            jetzt = CockpitZeile.Unix(jetzt), zeilen = zeilen.OrderBy(x => x.Zustand switch { "laeuft" => 0, "wartet" => 1, _ => 2 }),
            karte = new { g.Symbol, g.Titel, g.Text, g.VramText, g.VramProzent }, rechner = Rechner(),
            konten = anwesenheit.Konten().Select(x => new { name = x.Name, aktiv = jetzt - x.Besuche[0].Zuletzt < TimeSpan.FromMinutes(5), besuche = x.Besuche.Select(b => new { b.Bereich, ts = CockpitZeile.Unix(b.Zuletzt) }) }),
            modell = modell.Select(x => new { x.Benutzer, x.Dienst, ts = new DateTimeOffset(x.Zeitpunkt).ToUnixTimeSeconds(), sekunden = x.DauerMs / 1000.0, x.Erfolg }),
        };
    }

    /// <summary>Auslastung aus /proc: Last der letzten Minute je Kern und belegter Arbeitsspeicher.</summary>
    private static object? Rechner()
    {
        try
        {
            var last = double.Parse(File.ReadAllText("/proc/loadavg").Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
            var m = File.ReadLines("/proc/meminfo").Take(3).Select(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToDictionary(x => x[0], x => double.Parse(x[1]) / 1048576);
            return new { kerne = Environment.ProcessorCount, last, prozent = Math.Min(100, 100 * last / Environment.ProcessorCount), speicher = m["MemTotal:"] - m["MemAvailable:"], gesamt = m["MemTotal:"], laeuftSeit = CockpitZeile.Unix(System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime()) };
        }
        catch (Exception ex) when (ex is IOException or FormatException or KeyNotFoundException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Arbeiten außerhalb der Website: die Sicherung auf den USB-Stick.</summary>
    private static IEnumerable<CockpitZeile> Programme()
    {
        foreach (var d in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(d), out _)) continue;
            string[] befehl;
            DateTime seit;
            try { befehl = File.ReadAllText(Path.Combine(d, "cmdline")).Split('\0'); if (!befehl.Take(2).Any(x => x.EndsWith("backup-usb.sh"))) continue; seit = Directory.GetCreationTimeUtc(d); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            yield return new("💾", "Sicherung auf den USB-Stick", "Server", "Läuft von selbst alle drei Stunden", Seit: CockpitZeile.Unix(seit));
            yield break;
        }
    }
}
