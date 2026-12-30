using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Stems;

/// <summary>
/// Die Spurtrennung auf dem Server: nimmt eine geprüfte Audiodatei entgegen, lässt
/// audio-separator in einem eigenen Prozess rechnen und hält den Fortschritt bereit.
///
/// Warum als Auftrag und nicht in der Anfrage: Cloudflare bricht jede Anfrage nach 100 Sekunden
/// ab, das Rechnen dauert aber Minuten. Die Seite fragt deshalb alle zwei Sekunden den Stand ab.
///
/// Schutz des Servers: immer nur ein Auftrag gleichzeitig (Warteschlange), je Konto nur einer,
/// fester Kernbereich und nice, harte Zeitgrenze, und die Dateien liegen in einem eigenen
/// Ordner je Auftrag mit selbst erzeugten Namen (nie der Dateiname des Nutzers).
/// Aufträge leben nur im Arbeitsspeicher; nach einem Neustart sind sie weg und die Ordner werden geleert.
/// </summary>
public sealed partial class StemAuftraege : IDisposable
{
    public enum Stand { Wartet, Laeuft, Fertig, Fehler, Abgebrochen }

    /// <summary>Eine fertige Spur zum Anhören und Herunterladen.</summary>
    public sealed record Spur(int Nr, string Name, string Pfad, long Bytes, string Dateiname);

    public sealed class Auftrag
    {
        public required string Kennung { get; init; }
        public required string Benutzer { get; init; }
        public required string Ordner { get; init; }
        public required StemModelle.Modell Modell { get; init; }
        public required string Format { get; init; }
        /// <summary>Name der hochgeladenen Datei, nur zur Anzeige und für die Namen der Ergebnisse.</summary>
        public required string Anzeigename { get; init; }
        public double Sekunden { get; init; }
        public DateTime Erstellt { get; } = DateTime.UtcNow;
        public DateTime? Begonnen { get; set; }

        public volatile Stand Status = Stand.Wartet;
        public volatile string Schritt = "Wartet in der Schlange …";
        /// <summary>0–100, oder -1 solange sich der Fortschritt nicht beziffern lässt.</summary>
        public volatile int Prozent = -1;
        public volatile string Fehler = "";
        public List<Spur> Spuren { get; } = [];
        internal CancellationTokenSource Abbruch { get; } = new();
    }

    // ---- Einstellungen (appsettings: Abschnitt "Stems") -----------------------------------

    private readonly string _programm, _modellOrdner, _arbeitOrdner, _kerne;
    private readonly int _threads, _zeitgrenzeMinuten, _hoechstProTag, _schlangeJeKonto;
    public long HoechstBytes { get; }
    public double HoechstSekunden { get; }
    public TimeSpan Aufbewahren { get; }

    /// <summary>Nach so vielen Minuten wird eine Trennung abgebrochen.</summary>
    public int ZeitgrenzeMinuten => _zeitgrenzeMinuten;

    /// <summary>
    /// Längstes Lied, das dieses Modell in der Zeitgrenze noch schafft – aus dem gemessenen
    /// Zeitfaktor. Ein Fünftel Luft bleibt für das Laden des Modells und die Mitbenutzung des
    /// Servers; ohne diesen Abstand liefen Lieder genau an der Grenze wieder in den Abbruch.
    /// </summary>
    public double HoechstSekundenFuer(StemModelle.Modell modell)
        => Math.Min(HoechstSekunden, _zeitgrenzeMinuten * 60.0 * 0.8 / modell.Faktor);

    private readonly ConcurrentDictionary<string, Auftrag> _auftraege = new();
    private readonly ConcurrentDictionary<string, (DateTime Fenster, int Anzahl)> _proTag = new();
    private readonly SemaphoreSlim _einerNachDemAnderen = new(1, 1);
    private readonly ILogger<StemAuftraege> _protokoll;

    public StemAuftraege(IConfiguration einstellungen, ILogger<StemAuftraege> protokoll)
    {
        _protokoll = protokoll;
        var heim = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var basis = Path.Combine(heim, ".local", "share", "blueprinthub");
        var abschnitt = einstellungen.GetSection("Stems");

        _programm = abschnitt["Programm"] ?? Path.Combine(basis, "stems-umgebung", "bin", "audio-separator");
        _modellOrdner = abschnitt["Modelle"] ?? Path.Combine(basis, "stems-modelle");
        _arbeitOrdner = abschnitt["Arbeit"] ?? Path.Combine(basis, "stems-arbeit");
        // Ein fester Block von 16 Kernen auf NUMA-Knoten 1. Die Wahl ist gemessen, nicht geraten,
        // und zwar gegen zwei naheliegende Irrtümer:
        //
        // Wie breit die Maske ist, macht nichts aus – 16 Kerne und 96 Kerne liefern auf demselben
        // Knoten dieselbe Zeit (Demucs feingetunt, 30 s Audio: 99,8 s gegen 97,7 s). Nur über
        // beide Knoten verteilt wird es deutlich schlechter.
        //
        // Worauf es ankommt, ist der Knoten selbst: Knoten 1 rechnet dieselbe Trennung 26 bis
        // 32 Prozent schneller als Knoten 0 (Demucs feingetunt 72,2 s gegen 97,7 s, BS-Roformer
        // 256 s gegen 390 s). Knoten 0 trägt den Webdienst und den Tunnel, die systemd dort
        // festnagelt; Knoten 1 gehört llama-server, das auf 48-95 beschränkt ist und im Mittel
        // einen einzigen Kern braucht. Die Trennung nimmt davon 80-95, lässt dem Sprachmodell
        // also 48-79 allein, und weicht ihm bei Gleichzeitigkeit durch nice 10 ohnehin aus.
        _kerne = abschnitt["Kerne"] ?? "80-95";
        // Passend zu den 16 Kernen oben, und mehr wäre auch nicht besser: beide Modellfamilien
        // sind bei etwa 16 Kernen am Anschlag. Auf ruhiger Maschine und gleicher Kernmaske
        // gemessen – Demucs feingetunt 97,7 s mit 16 Threads gegen 116,7 s mit 48, BS-Roformer
        // 390 s gegen 414 s. Dreifache CPU kostet Zeit, statt sie zu sparen.
        _threads = abschnitt.GetValue("Threads", 16);
        _zeitgrenzeMinuten = abschnitt.GetValue("ZeitgrenzeMinuten", 60);
        _hoechstProTag = abschnitt.GetValue("ProTag", 20);
        _schlangeJeKonto = abschnitt.GetValue("SchlangeJeKonto", 10);
        HoechstBytes = abschnitt.GetValue("HoechstMb", 50) * 1024L * 1024L;
        HoechstSekunden = abschnitt.GetValue("HoechstMinuten", 12.0) * 60;
        Aufbewahren = TimeSpan.FromHours(abschnitt.GetValue("AufbewahrenStunden", 6.0));
    }

    /// <summary>
    /// true, wenn die Trennung auf diesem Server eingerichtet ist: audio-separator in seiner
    /// Umgebung und ffmpeg/ffprobe zum Lesen und Prüfen der Dateien.
    /// </summary>
    public bool Verfuegbar => File.Exists(_programm)
        && File.Exists("/usr/bin/ffmpeg") && File.Exists("/usr/bin/ffprobe");

    /// <summary>Was zum Betrieb fehlt (für die Fehlermeldung an den Betreiber).</summary>
    public string WasFehlt => !File.Exists(_programm) ? "audio-separator"
        : !File.Exists("/usr/bin/ffmpeg") || !File.Exists("/usr/bin/ffprobe") ? "ffmpeg"
        : "";

    /// <summary>Ordner, in dem die Aufträge arbeiten (wird beim Start geleert).</summary>
    public string ArbeitOrdner => _arbeitOrdner;

    // ---- Aufträge --------------------------------------------------------------------------

    /// <summary>Für das Master-Cockpit, ohne Titel und Dateinamen.</summary>
    internal IEnumerable<CockpitZeile> Cockpit() => _auftraege.Values.Where(a => a.Status is Stand.Laeuft or Stand.Wartet).OrderBy(a => a.Erstellt)
        .Select(a => new CockpitZeile("🥁", "Rhythmus-Separierung", a.Benutzer, a.Schritt, a.Prozent, CockpitZeile.Unix(a.Begonnen ?? a.Erstellt), a.Status == Stand.Laeuft ? "laeuft" : "wartet"));

    /// <summary>Der Auftrag gehört nur seinem Konto; für alle anderen gibt es ihn nicht.</summary>
    public Auftrag? Holen(string? kennung, string benutzer)
        => kennung is not null && _auftraege.TryGetValue(kennung, out var a) && a.Benutzer == benutzer ? a : null;

    /// <summary>Der neueste Auftrag eines Kontos, damit die Seite nach dem Neuladen weitermacht.</summary>
    public Auftrag? Neuester(string? benutzer)
        => benutzer is null ? null
            : _auftraege.Values.Where(a => a.Benutzer == benutzer).MaxBy(a => a.Erstellt);

    /// <summary>
    /// Alle noch vorhandenen Aufträge eines Kontos, der neueste zuerst – das ist der Verlauf
    /// links auf der Seite. Aufträge leben nur im Arbeitsspeicher und verschwinden samt ihren
    /// Dateien nach <see cref="Aufbewahren"/>; weiter zurück kann der Verlauf nicht reichen.
    /// </summary>
    public IReadOnlyList<Auftrag> Verlauf(string? benutzer)
        => benutzer is null
            ? []
            : _auftraege.Values.Where(a => a.Benutzer == benutzer)
                .OrderByDescending(a => a.Erstellt).ToList();

    /// <summary>
    /// Die noch offenen Aufträge eines Kontos, der älteste zuerst – das ist die Warteschlange
    /// unter dem Verlauf. Gerechnet wird weiter einer nach dem anderen; mehrere einstellen heißt
    /// nur, dass man nicht am Bildschirm warten muss, um das nächste Lied aufzugeben.
    /// </summary>
    public IReadOnlyList<Auftrag> Offene(string? benutzer)
        => benutzer is null
            ? []
            : _auftraege.Values
                .Where(a => a.Benutzer == benutzer && a.Status is Stand.Wartet or Stand.Laeuft)
                .OrderBy(a => a.Erstellt).ToList();

    /// <summary>
    /// true, solange irgendwo eine Trennung rechnet – für die Anzeige „wofür wird die
    /// Grafikkarte gerade benutzt“ auf den KI-Reitern. Ohne Konto, weil es dabei nur um
    /// die Auslastung des Servers geht, nicht um eigene Aufträge.
    /// </summary>
    public bool IrgendwoLaeuft => _auftraege.Values.Any(a => a.Status == Stand.Laeuft);

    /// <summary>Wie viele Lieder ein Konto gleichzeitig in der Schlange haben darf.</summary>
    public int SchlangeJeKonto => _schlangeJeKonto;

    /// <summary>true, wenn das Konto seine Schlange voll hat.</summary>
    public bool SchlangeVoll(string benutzer) => Offene(benutzer).Count >= _schlangeJeKonto;

    /// <summary>Wie viele Aufträge vor diesem noch warten (0 = er ist als Nächstes dran).</summary>
    public int Warteplatz(Auftrag auftrag)
        => _auftraege.Values.Count(a => a.Status is Stand.Wartet or Stand.Laeuft && a.Erstellt < auftrag.Erstellt);

    /// <summary>Prüft die Tagesgrenze je Konto, ohne schon etwas anzulegen.</summary>
    public bool TagesgrenzeErreicht(string benutzer)
    {
        var (fenster, anzahl) = _proTag.GetValueOrDefault(benutzer, (DateTime.UtcNow, 0));
        return DateTime.UtcNow - fenster < TimeSpan.FromDays(1) && anzahl >= _hoechstProTag;
    }

    /// <summary>
    /// Legt einen Auftrag an und startet ihn (er wartet dann auf seinen Platz in der Schlange).
    /// Die Datei liegt zu diesem Zeitpunkt schon geprüft im Ordner des Auftrags.
    /// </summary>
    public Auftrag Starten(string benutzer, string ordner, string eingabe, StemModelle.Modell modell,
        string format, string anzeigename, double sekunden)
    {
        var kennung = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var auftrag = new Auftrag
        {
            Kennung = kennung,
            Benutzer = benutzer,
            Ordner = ordner,
            Modell = modell,
            Format = format,
            Anzeigename = anzeigename,
            Sekunden = sekunden
        };
        _auftraege[kennung] = auftrag;

        _proTag.AddOrUpdate(benutzer, (DateTime.UtcNow, 1),
            (_, alt) => DateTime.UtcNow - alt.Fenster < TimeSpan.FromDays(1)
                ? (alt.Fenster, alt.Anzahl + 1)
                : (DateTime.UtcNow, 1));

        _ = Task.Run(() => ArbeitenAsync(auftrag, eingabe));
        return auftrag;
    }

    /// <summary>Bricht einen Auftrag ab; der laufende Prozess wird beendet.</summary>
    public bool Abbrechen(string? kennung, string benutzer)
    {
        var auftrag = Holen(kennung, benutzer);
        if (auftrag is null || auftrag.Status is not (Stand.Wartet or Stand.Laeuft))
            return false;
        auftrag.Abbruch.Cancel();
        return true;
    }

    // ---- Die eigentliche Arbeit --------------------------------------------------------------

    private async Task ArbeitenAsync(Auftrag auftrag, string eingabe)
    {
        try
        {
            auftrag.Schritt = Warteplatz(auftrag) > 0
                ? "Wartet in der Schlange …"
                : "Gleich geht es los …";
            await _einerNachDemAnderen.WaitAsync(auftrag.Abbruch.Token);
        }
        catch (OperationCanceledException)
        {
            Beenden(auftrag, Stand.Abgebrochen, "Abgebrochen.");
            return;
        }

        try
        {
            auftrag.Status = Stand.Laeuft;
            auftrag.Begonnen = DateTime.UtcNow;
            auftrag.Schritt = "Modell wird geladen …";
            await RechnenAsync(auftrag, eingabe);
        }
        catch (OperationCanceledException)
        {
            Beenden(auftrag, Stand.Abgebrochen, "Abgebrochen.");
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Spurtrennung fehlgeschlagen (Modell {Modell}).", auftrag.Modell.Datei);
            Beenden(auftrag, Stand.Fehler, "Die Trennung ist fehlgeschlagen. Bitte später noch einmal versuchen.");
        }
        finally
        {
            _einerNachDemAnderen.Release();
        }
    }

    private async Task RechnenAsync(Auftrag auftrag, string eingabe)
    {
        var ausgabe = Path.Combine(auftrag.Ordner, "raus");
        Directory.CreateDirectory(ausgabe);
        var heim = Path.Combine(auftrag.Ordner, "heim");
        Directory.CreateDirectory(heim);

        // nice + taskset: die Website und das KI-Modell sollen nichts merken.
        var start = new ProcessStartInfo("/usr/bin/nice")
        {
            WorkingDirectory = auftrag.Ordner,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var wert in new[]
                 {
                     "-n", "10", "/usr/bin/taskset", "-c", _kerne,
                     _programm, eingabe,
                     "--model_filename", auftrag.Modell.Datei,
                     "--model_file_dir", _modellOrdner,
                     "--output_dir", ausgabe,
                     "--output_format", StemModelle.Formate[auftrag.Format].Name,
                     "--log_level", "info"
                 })
            start.ArgumentList.Add(wert);

        // Eigene, enge Umgebung: keine Grafikkarte (die gehört dem Sprachmodell), feste Threadzahl,
        // und alles, was das Programm ablegen will, landet im Ordner des Auftrags.
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        start.Environment["HOME"] = heim;
        start.Environment["TMPDIR"] = auftrag.Ordner;
        start.Environment["XDG_CACHE_HOME"] = Path.Combine(heim, ".cache");
        start.Environment["CUDA_VISIBLE_DEVICES"] = "";
        start.Environment["HIP_VISIBLE_DEVICES"] = "";
        start.Environment["OMP_NUM_THREADS"] = _threads.ToString();
        start.Environment["MKL_NUM_THREADS"] = _threads.ToString();
        start.Environment["NUMEXPR_NUM_THREADS"] = _threads.ToString();
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        start.Environment["PYTHONUNBUFFERED"] = "1";

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            throw new InvalidOperationException("Der Trennvorgang ließ sich nicht starten.");

        using var frist = CancellationTokenSource.CreateLinkedTokenSource(auftrag.Abbruch.Token);
        frist.CancelAfter(TimeSpan.FromMinutes(_zeitgrenzeMinuten));

        var mitlesen = Task.WhenAll(
            MitlesenAsync(vorgang.StandardError, auftrag, frist.Token),
            MitlesenAsync(vorgang.StandardOutput, auftrag, frist.Token));

        try
        {
            await vorgang.WaitForExitAsync(frist.Token);
            await mitlesen;
        }
        catch (OperationCanceledException)
        {
            try { vorgang.Kill(entireProcessTree: true); } catch { /* schon beendet */ }
            if (auftrag.Abbruch.IsCancellationRequested) throw;
            Beenden(auftrag, Stand.Fehler,
                $"Die Trennung hat länger als {_zeitgrenzeMinuten} Minuten gebraucht und wurde beendet.");
            return;
        }

        if (vorgang.ExitCode != 0)
        {
            _protokoll.LogWarning("audio-separator endete mit Code {Code} (Modell {Modell}).",
                vorgang.ExitCode, auftrag.Modell.Datei);
            Beenden(auftrag, Stand.Fehler,
                "Die Trennung ist fehlgeschlagen – das Modell konnte die Datei nicht verarbeiten.");
            return;
        }

        auftrag.Schritt = "Dateien werden bereitgelegt …";
        auftrag.Prozent = 100;
        SpurenEinsammeln(auftrag, ausgabe);
        if (auftrag.Spuren.Count == 0)
        {
            Beenden(auftrag, Stand.Fehler, "Die Trennung lief durch, hat aber keine Spuren geliefert.");
            return;
        }

        auftrag.Schritt = "Fertig.";
        auftrag.Status = Stand.Fertig;
    }

    /// <summary>
    /// Liest die Ausgabe des Programms mit und leitet daraus den Fortschritt ab.
    /// audio-separator zeigt einen Fortschrittsbalken (tqdm) mit Prozentzahlen; beim feingetunten
    /// Demucs läuft er achtmal durch – vier Modelle mit je zwei Versätzen, gezählt in
    /// Modell.Durchgaenge –, deshalb wird gezählt, wie oft er von vorn beginnt.
    /// </summary>
    private static async Task MitlesenAsync(StreamReader quelle, Auftrag auftrag, CancellationToken abbruch)
    {
        var durchlaeufe = auftrag.Modell.Durchgaenge;
        var durchlauf = 0;
        var letzter = -1;
        while (await quelle.ReadLineAsync(abbruch) is { } zeile)
        {
            var treffer = Prozent().Match(zeile);
            if (!treffer.Success) continue;
            if (!int.TryParse(treffer.Groups[1].Value, out var wert)) continue;

            if (letzter >= 0 && wert + 20 < letzter && durchlauf + 1 < durchlaeufe) durchlauf++;
            letzter = wert;

            var gesamt = (int)Math.Round((durchlauf + wert / 100.0) / durchlaeufe * 100);
            if (gesamt > auftrag.Prozent) auftrag.Prozent = Math.Min(gesamt, 99);
            auftrag.Schritt = durchlaeufe > 1
                ? $"Spuren werden berechnet (Durchgang {durchlauf + 1} von {durchlaeufe}) …"
                : "Spuren werden berechnet …";
        }
    }

    [GeneratedRegex(@"(\d{1,3})%\|")]
    private static partial Regex Prozent();

    /// <summary>
    /// Ordnet die erzeugten Dateien den deutschen Spurnamen zu. audio-separator schreibt
    /// „&lt;Eingabe&gt;_(Vocals)_&lt;Modell&gt;.flac“; der Name für den Download wird aus dem
    /// Originalnamen des Nutzers gebildet – der Dateiname auf der Platte bleibt unangetastet.
    /// </summary>
    private static void SpurenEinsammeln(Auftrag auftrag, string ausgabe)
    {
        var endung = StemModelle.Formate[auftrag.Format].Endung;
        var stamm = Path.GetFileNameWithoutExtension(auftrag.Anzeigename);
        var nr = 0;
        foreach (var datei in Directory.GetFiles(ausgabe).OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(datei);
            var spur = StemModelle.SpurNamen.FirstOrDefault(
                e => name.Contains("(" + e.Key + ")", StringComparison.OrdinalIgnoreCase)).Value
                ?? "Spur " + (nr + 1);
            auftrag.Spuren.Add(new Spur(nr, spur, datei, new FileInfo(datei).Length,
                $"{stamm}_{spur}{endung}"));
            nr++;
        }
        // Gesang zuerst, der Rest wie vom Modell geliefert.
        auftrag.Spuren.Sort((a, b) => (a.Name == "Gesang" ? 0 : 1).CompareTo(b.Name == "Gesang" ? 0 : 1));
    }

    private void Beenden(Auftrag auftrag, Stand stand, string text)
    {
        auftrag.Status = stand;
        auftrag.Fehler = stand == Stand.Fehler ? text : "";
        auftrag.Schritt = text;
    }

    // ---- Aufräumen ---------------------------------------------------------------------------

    /// <summary>Löscht abgelaufene Aufträge samt Dateien. Läuft regelmäßig im Hintergrund.</summary>
    public void Aufraeumen()
    {
        var grenze = DateTime.UtcNow - Aufbewahren;
        foreach (var (kennung, auftrag) in _auftraege)
        {
            if (auftrag.Status is Stand.Wartet or Stand.Laeuft || auftrag.Erstellt >= grenze) continue;
            _auftraege.TryRemove(kennung, out _);
            OrdnerLoeschen(auftrag.Ordner);
        }

        // Ordner ohne Auftrag (z. B. nach einem Neustart) ebenfalls entfernen.
        if (!Directory.Exists(_arbeitOrdner)) return;
        var bekannt = _auftraege.Values.Select(a => a.Ordner).ToHashSet(StringComparer.Ordinal);
        foreach (var ordner in Directory.GetDirectories(_arbeitOrdner))
        {
            if (bekannt.Contains(ordner)) continue;
            if (Directory.GetCreationTimeUtc(ordner) >= grenze) continue;
            OrdnerLoeschen(ordner);
        }
    }

    private void OrdnerLoeschen(string ordner)
    {
        try
        {
            if (Directory.Exists(ordner)) Directory.Delete(ordner, recursive: true);
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Arbeitsordner der Spurtrennung ließ sich nicht löschen.");
        }
    }

    /// <summary>
    /// Beim Start: Reste früherer Läufe wegräumen. Gelöscht wird nur, was älter ist als die
    /// Aufbewahrungszeit – ein zweiter Serverstart (Testserver) soll die Ordner eines gerade
    /// laufenden Auftrags nicht mitnehmen.
    /// </summary>
    public void BeimStartLeeren()
    {
        try
        {
            Directory.CreateDirectory(_arbeitOrdner);
            Aufraeumen();
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Arbeitsordner der Spurtrennung ließ sich beim Start nicht aufräumen.");
        }
    }

    /// <summary>Legt einen frischen, nur dieser Anfrage gehörenden Arbeitsordner an.</summary>
    public string NeuerOrdner()
    {
        var ordner = Path.Combine(_arbeitOrdner,
            Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)));
        Directory.CreateDirectory(ordner);
        return ordner;
    }

    /// <summary>Freier Plattenplatz in Gigabyte (unter 5 GB nehmen wir nichts mehr an).</summary>
    public double FreieGb()
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(_arbeitOrdner) ?? "/").AvailableFreeSpace / 1024.0 / 1024 / 1024;
        }
        catch
        {
            return double.MaxValue;
        }
    }

    public void Dispose() => _einerNachDemAnderen.Dispose();
}

/// <summary>Räumt die Arbeitsordner der Spurtrennung regelmäßig auf.</summary>
public sealed class StemAufraeumer(StemAuftraege auftraege) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken abbruch)
    {
        auftraege.BeimStartLeeren();
        using var takt = new PeriodicTimer(TimeSpan.FromMinutes(15));
        while (await takt.WaitForNextTickAsync(abbruch))
            auftraege.Aufraeumen();
    }
}
