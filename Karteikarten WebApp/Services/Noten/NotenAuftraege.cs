using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Noten;

/// <summary>
/// Reiter „Noten erkennen“: aus einer Tonaufnahme wird eine MIDI-Datei mit den gespielten Noten.
///
/// Zwei Schritte je Auftrag, beide als eigener Prozess:
/// 1. ffmpeg macht aus der hochgeladenen Datei eine einkanalige WAV mit 22050 Hz – genau das,
///    womit Basic Pitch ohnehin rechnet. Damit sind alle Formatfragen vom Tisch.
/// 2. deploy/noten/noten.py erkennt die Noten und schreibt die MIDI-Datei.
///
/// Gerechnet wird auf der CPU und sehr schnell: Ein Lied von drei Minuten braucht gemessen
/// 3,3 Sekunden (22,6 s Rechenzeit auf 8 Kernen). Trotzdem läuft es als Hintergrundauftrag mit
/// Nachfragen, wie bei der Spurtrennung – ein langes Hochladen plus Rechnen kommt sonst in die
/// Nähe der 100 Sekunden, nach denen Cloudflare jede Anfrage abbricht.
///
/// Warum das zur Rhythmus-Separierung gehört: Erst Spuren trennen, dann je Spur die Noten
/// erkennen. Audio kann man nur anhören, Noten kann man ändern.
/// </summary>
public class NotenAuftraege : IDisposable
{
    public enum Stand { Wartet, Laeuft, Fertig, Fehler, Abgebrochen }

    public sealed class Auftrag
    {
        public required string Kennung { get; init; }
        public required string Benutzer { get; init; }
        public required string Ordner { get; init; }
        /// <summary>Name der hochgeladenen Datei, nur zur Anzeige und für den Namen der MIDI-Datei.</summary>
        public required string Anzeigename { get; init; }
        public required NotenVorgaben.Tonumfang Umfang { get; init; }
        public required double Anschlag { get; init; }
        public required double Tonschwelle { get; init; }
        public required double Mindestlaenge { get; init; }
        public double Sekunden { get; init; }
        public DateTime Erstellt { get; } = DateTime.UtcNow;

        public volatile Stand Status = Stand.Wartet;
        public volatile string Schritt = "Wartet in der Schlange …";
        public volatile string Fehler = "";

        /// <summary>Ergebniszahlen aus der Zeile „@ERGEBNIS“ von noten.py.</summary>
        public volatile int Noten;
        public volatile string Tiefste = "";
        public volatile string Hoechste = "";
        public long Bytes;

        /// <summary>Pfad der fertigen MIDI-Datei (leer, solange es keine gibt).</summary>
        public string MidiPfad = "";

        /// <summary>Dateiname, unter dem der Browser die MIDI-Datei bekommt.</summary>
        public string MidiName =>
            Path.GetFileNameWithoutExtension(Anzeigename) is { Length: > 0 } n
                ? n + ".mid"
                : "noten.mid";

        internal CancellationTokenSource Abbruch { get; } = new();
    }

    // ---- Einstellungen (appsettings: Abschnitt "Noten") --------------------------------------

    private readonly string _python, _skript, _arbeitOrdner, _kerne;
    private readonly int _faeden, _zeitgrenzeMinuten, _hoechstProTag, _schlangeJeKonto;
    public long HoechstBytes { get; }
    public double HoechstSekunden { get; }
    public TimeSpan Aufbewahren { get; }
    public int ZeitgrenzeMinuten => _zeitgrenzeMinuten;
    public int SchlangeJeKonto => _schlangeJeKonto;

    private readonly ConcurrentDictionary<string, Auftrag> _auftraege = new();
    private readonly ConcurrentDictionary<string, (DateTime Fenster, int Anzahl)> _proTag = new();
    private readonly SemaphoreSlim _einerNachDemAnderen = new(1, 1);
    private readonly ILogger<NotenAuftraege> _protokoll;

    public NotenAuftraege(IConfiguration einstellungen, ILogger<NotenAuftraege> protokoll)
    {
        _protokoll = protokoll;
        var heim = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var basis = Path.Combine(heim, ".local", "share", "blueprinthub");
        var abschnitt = einstellungen.GetSection("Noten");

        _python = abschnitt["Python"] ?? Path.Combine(basis, "noten-umgebung", "bin", "python");
        _skript = abschnitt["Skript"] ?? SkriptSuchen(heim);
        _arbeitOrdner = abschnitt["Arbeit"] ?? Path.Combine(basis, "noten-arbeit");
        // Knoten 0 wie die Spurtrennung auf Website-Seite; Knoten 1 (48-95) gehört dem Sprachmodell.
        _kerne = abschnitt["Kerne"] ?? "32-47,128-143";
        // Acht Fäden reichen: Drei Minuten Lied in 3,3 Sekunden. Ohne Vorgabe nähmen ONNX und
        // die Rechenbibliotheken von numpy alle 144 Kerne für diese paar Sekunden.
        _faeden = abschnitt.GetValue("Faeden", 8);
        _zeitgrenzeMinuten = abschnitt.GetValue("ZeitgrenzeMinuten", 15);
        _hoechstProTag = abschnitt.GetValue("ProTag", 40);
        _schlangeJeKonto = abschnitt.GetValue("SchlangeJeKonto", 10);
        HoechstBytes = abschnitt.GetValue("HoechstMb", 60) * 1024L * 1024L;
        HoechstSekunden = abschnitt.GetValue("HoechstMinuten", 20.0) * 60;
        Aufbewahren = TimeSpan.FromHours(abschnitt.GetValue("AufbewahrenStunden", 6.0));
    }

    /// <summary>
    /// Wo noten.py liegt: erst im Ordner der laufenden Anwendung (dann arbeitet der
    /// Entwicklungszweig mit seinem eigenen Skript), sonst in der Produktion. Gleiches Vorgehen
    /// wie bei Musik und Sprachausgabe.
    /// </summary>
    private static string SkriptSuchen(string heim)
    {
        var produktion = Path.Combine(heim, "KI-Ordner", "Karteikarten App", "deploy", "noten", "noten.py");
        var ordner = AppContext.BaseDirectory;
        for (var tiefe = 0; tiefe < 6 && ordner.Length > 1; tiefe++)
        {
            var versuch = Path.Combine(ordner, "deploy", "noten", "noten.py");
            if (File.Exists(versuch))
                return versuch;
            ordner = Path.GetDirectoryName(ordner.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            if (ordner.Length == 0)
                break;
        }
        return produktion;
    }

    /// <summary>true, wenn die Notenerkennung eingerichtet ist: Umgebung, Skript und ffmpeg.</summary>
    public bool Verfuegbar => File.Exists(_python) && File.Exists(_skript)
        && File.Exists("/usr/bin/ffmpeg") && File.Exists("/usr/bin/ffprobe");

    /// <summary>Was zum Betrieb fehlt (für den Hinweis an den Betreiber).</summary>
    public string WasFehlt => !File.Exists(_python) ? "Basic-Pitch-Umgebung (deploy/noten/einrichten.sh)"
        : !File.Exists(_skript) ? "deploy/noten/noten.py"
        : !File.Exists("/usr/bin/ffmpeg") || !File.Exists("/usr/bin/ffprobe") ? "ffmpeg"
        : "";

    public string ArbeitOrdner => _arbeitOrdner;

    // ---- Aufträge ---------------------------------------------------------------------------

    /// <summary>Für das Master-Cockpit, ohne Titel und Dateinamen.</summary>
    internal IEnumerable<CockpitZeile> Cockpit() => _auftraege.Values.Where(a => a.Status is Stand.Laeuft or Stand.Wartet).OrderBy(a => a.Erstellt)
        .Select(a => new CockpitZeile("🎵", "Noten erkennen", a.Benutzer, a.Schritt, -1, CockpitZeile.Unix(a.Erstellt), a.Status == Stand.Laeuft ? "laeuft" : "wartet"));

    /// <summary>Der Auftrag gehört nur seinem Konto; für alle anderen gibt es ihn nicht.</summary>
    public Auftrag? Holen(string? kennung, string benutzer)
        => kennung is not null && _auftraege.TryGetValue(kennung, out var a) && a.Benutzer == benutzer ? a : null;

    /// <summary>Der neueste Auftrag eines Kontos, damit die Seite nach dem Neuladen weitermacht.</summary>
    public Auftrag? Neuester(string? benutzer)
        => benutzer is null ? null
            : _auftraege.Values.Where(a => a.Benutzer == benutzer).MaxBy(a => a.Erstellt);

    /// <summary>Alle noch vorhandenen Aufträge eines Kontos, der neueste zuerst.</summary>
    public IReadOnlyList<Auftrag> Verlauf(string? benutzer)
        => benutzer is null ? []
            : _auftraege.Values.Where(a => a.Benutzer == benutzer)
                .OrderByDescending(a => a.Erstellt).ToList();

    /// <summary>Aufträge, die noch warten oder laufen (ältester zuerst).</summary>
    public IReadOnlyList<Auftrag> Offene(string? benutzer)
        => benutzer is null ? []
            : _auftraege.Values
                .Where(a => a.Benutzer == benutzer && a.Status is Stand.Wartet or Stand.Laeuft)
                .OrderBy(a => a.Erstellt).ToList();

    public bool SchlangeVoll(string benutzer) => Offene(benutzer).Count >= _schlangeJeKonto;

    /// <summary>Wie viele Aufträge vor diesem noch warten (0 = als Nächstes dran).</summary>
    public int Warteplatz(Auftrag auftrag)
        => _auftraege.Values.Count(a => a.Status == Stand.Wartet && a.Erstellt < auftrag.Erstellt);

    public bool TagesgrenzeErreicht(string benutzer)
    {
        var jetzt = DateTime.UtcNow;
        var (fenster, anzahl) = _proTag.GetValueOrDefault(benutzer, (jetzt, 0));
        if (jetzt - fenster > TimeSpan.FromDays(1))
            return false;
        return anzahl >= _hoechstProTag;
    }

    private void TagZaehlen(string benutzer)
        => _proTag.AddOrUpdate(benutzer, (DateTime.UtcNow, 1), (_, alt) =>
            DateTime.UtcNow - alt.Fenster > TimeSpan.FromDays(1)
                ? (DateTime.UtcNow, 1)
                : (alt.Fenster, alt.Anzahl + 1));

    /// <summary>Freier Plattenplatz in Gigabyte (die Seite lehnt unter 5 GB ab).</summary>
    public double FreieGb()
    {
        try
        {
            var ordner = Directory.Exists(_arbeitOrdner) ? _arbeitOrdner : Path.GetTempPath();
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(ordner)) ?? "/").AvailableFreeSpace / 1024.0 / 1024 / 1024;
        }
        catch
        {
            return double.MaxValue;   // lieber rechnen lassen als grundlos ablehnen
        }
    }

    /// <summary>Ein neuer, leerer Arbeitsordner mit zufälligem Namen.</summary>
    public string NeuerOrdner()
    {
        Directory.CreateDirectory(_arbeitOrdner);
        var ordner = Path.Combine(_arbeitOrdner, Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(ordner);
        return ordner;
    }

    /// <summary>Stellt einen Auftrag in die Schlange. Gerechnet wird im Hintergrund.</summary>
    public Auftrag Starten(string benutzer, string ordner, string eingabe, NotenVorgaben.Tonumfang umfang,
        double anschlag, double tonschwelle, double mindestlaenge, string anzeigename, double sekunden)
    {
        var auftrag = new Auftrag
        {
            Kennung = Guid.NewGuid().ToString("n"),
            Benutzer = benutzer,
            Ordner = ordner,
            Anzeigename = anzeigename,
            Umfang = umfang,
            Anschlag = anschlag,
            Tonschwelle = tonschwelle,
            Mindestlaenge = mindestlaenge,
            Sekunden = sekunden
        };
        _auftraege[auftrag.Kennung] = auftrag;
        TagZaehlen(benutzer);
        _ = Task.Run(() => AbarbeitenAsync(auftrag, eingabe));
        return auftrag;
    }

    public bool Abbrechen(string? kennung, string benutzer)
    {
        var auftrag = Holen(kennung, benutzer);
        if (auftrag is null || auftrag.Status is Stand.Fertig or Stand.Fehler or Stand.Abgebrochen)
            return false;
        auftrag.Status = Stand.Abgebrochen;
        auftrag.Schritt = "Abgebrochen.";
        try { auftrag.Abbruch.Cancel(); } catch { /* schon vorbei */ }
        return true;
    }

    private async Task AbarbeitenAsync(Auftrag auftrag, string eingabe)
    {
        // Einer nach dem anderen: Jeder Lauf nimmt acht Kerne, und die Website soll auch dann
        // flüssig bleiben, wenn mehrere Leute gleichzeitig etwas hochladen.
        await _einerNachDemAnderen.WaitAsync();
        try
        {
            if (auftrag.Status == Stand.Abgebrochen)
                return;

            auftrag.Status = Stand.Laeuft;
            auftrag.Schritt = "Bereitet die Aufnahme vor …";
            var ton = Path.Combine(auftrag.Ordner, "ton.wav");
            await FfmpegAsync(eingabe, ton, auftrag.Abbruch.Token);

            auftrag.Schritt = "Erkennt die Noten …";
            var midi = Path.Combine(auftrag.Ordner, "noten.mid");
            await NotenLaufenLassenAsync(auftrag, ton, midi);

            if (!File.Exists(midi))
                throw new InvalidOperationException("Es ist keine MIDI-Datei entstanden.");

            auftrag.MidiPfad = midi;
            auftrag.Bytes = new FileInfo(midi).Length;
            auftrag.Status = Stand.Fertig;
            auftrag.Schritt = auftrag.Noten > 0
                ? $"Fertig: {auftrag.Noten} Noten erkannt."
                : "Fertig – aber es wurde keine einzige Note erkannt.";
        }
        catch (OperationCanceledException)
        {
            auftrag.Status = Stand.Abgebrochen;
            auftrag.Schritt = "Abgebrochen.";
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Notenerkennung fehlgeschlagen ({Datei}).", auftrag.Anzeigename);
            auftrag.Status = Stand.Fehler;
            auftrag.Schritt = "Fehlgeschlagen.";
            auftrag.Fehler = "Die Aufnahme ließ sich nicht in Noten umsetzen.";
        }
        finally
        {
            _einerNachDemAnderen.Release();
            // Die hochgeladene Datei wird nicht mehr gebraucht; die MIDI-Datei bleibt liegen.
            try { File.Delete(eingabe); } catch { /* egal */ }
            try { File.Delete(Path.Combine(auftrag.Ordner, "ton.wav")); } catch { /* egal */ }
        }
    }

    /// <summary>
    /// Macht aus der hochgeladenen Datei eine einkanalige WAV mit 22050 Hz. Genau damit rechnet
    /// Basic Pitch (AUDIO_SAMPLE_RATE), und die Website muss sich um kein Dateiformat kümmern.
    /// </summary>
    private async Task FfmpegAsync(string eingabe, string ziel, CancellationToken abbruch)
    {
        var start = new ProcessStartInfo("/usr/bin/nice")
        {
            WorkingDirectory = Path.GetDirectoryName(ziel)!,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        foreach (var wert in new[]
                 {
                     "-n", "10", "/usr/bin/taskset", "-c", _kerne,
                     "/usr/bin/ffmpeg", "-nostdin", "-v", "error", "-i", eingabe,
                     "-ac", "1", "-ar", "22050", "-y", ziel
                 })
            start.ArgumentList.Add(wert);
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        start.Environment["HOME"] = Path.GetDirectoryName(ziel)!;
        start.Environment["TMPDIR"] = Path.GetDirectoryName(ziel)!;

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            throw new InvalidOperationException("ffmpeg ließ sich nicht starten.");
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromMinutes(_zeitgrenzeMinuten));
        var fehlertext = vorgang.StandardError.ReadToEndAsync(frist.Token);
        try
        {
            await vorgang.WaitForExitAsync(frist.Token);
        }
        catch (OperationCanceledException)
        {
            try { vorgang.Kill(entireProcessTree: true); } catch { /* schon beendet */ }
            throw;
        }
        if (vorgang.ExitCode != 0)
        {
            var meldung = (await fehlertext).Trim();
            _protokoll.LogWarning("ffmpeg endete mit Code {Code}: {Meldung}", vorgang.ExitCode,
                meldung.Length > 300 ? meldung[..300] : meldung);
            throw new InvalidOperationException("Die Aufnahme ließ sich nicht lesen.");
        }
    }

    private async Task NotenLaufenLassenAsync(Auftrag auftrag, string ton, string ziel)
    {
        var start = new ProcessStartInfo("/usr/bin/nice")
        {
            WorkingDirectory = auftrag.Ordner,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        var argumente = new List<string>
        {
            "-n", "10", "/usr/bin/taskset", "-c", _kerne,
            _python, "-I", _skript,
            "--eingabe", ton,
            "--ziel", ziel,
            "--faeden", _faeden.ToString(),
            "--anschlag", Zahl(auftrag.Anschlag),
            "--tonschwelle", Zahl(auftrag.Tonschwelle),
            "--mindestlaenge", Zahl(auftrag.Mindestlaenge)
        };
        if (auftrag.Umfang.Tiefste is { } tief)
        {
            argumente.Add("--tiefste");
            argumente.Add(Zahl(tief));
        }
        if (auftrag.Umfang.Hoechste is { } hoch)
        {
            argumente.Add("--hoechste");
            argumente.Add(Zahl(hoch));
        }
        foreach (var wert in argumente)
            start.ArgumentList.Add(wert);

        // Eigene, enge Umgebung: keine Grafikkarte, feste Fadenzahl – auch für die
        // Rechenbibliotheken von numpy, die sonst ebenfalls alle Kerne nehmen.
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        start.Environment["HOME"] = auftrag.Ordner;
        start.Environment["TMPDIR"] = auftrag.Ordner;
        start.Environment["XDG_CACHE_HOME"] = Path.Combine(auftrag.Ordner, ".cache");
        start.Environment["CUDA_VISIBLE_DEVICES"] = "";
        start.Environment["HIP_VISIBLE_DEVICES"] = "";
        start.Environment["OMP_NUM_THREADS"] = _faeden.ToString();
        start.Environment["OPENBLAS_NUM_THREADS"] = _faeden.ToString();
        start.Environment["MKL_NUM_THREADS"] = _faeden.ToString();
        start.Environment["NUMEXPR_NUM_THREADS"] = _faeden.ToString();
        start.Environment["NUMBA_NUM_THREADS"] = _faeden.ToString();
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        start.Environment["PYTHONUNBUFFERED"] = "1";

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            throw new InvalidOperationException("Die Notenerkennung ließ sich nicht starten.");

        using var frist = CancellationTokenSource.CreateLinkedTokenSource(auftrag.Abbruch.Token);
        frist.CancelAfter(TimeSpan.FromMinutes(_zeitgrenzeMinuten));

        var ausgabe = MitlesenAsync(vorgang.StandardOutput, auftrag, frist.Token);
        var fehlertext = vorgang.StandardError.ReadToEndAsync(frist.Token);
        try
        {
            await vorgang.WaitForExitAsync(frist.Token);
            await ausgabe;
        }
        catch (OperationCanceledException)
        {
            try { vorgang.Kill(entireProcessTree: true); } catch { /* schon beendet */ }
            throw;
        }

        if (vorgang.ExitCode != 0)
        {
            var meldung = (await fehlertext).Trim();
            _protokoll.LogWarning("noten.py endete mit Code {Code}: {Meldung}", vorgang.ExitCode,
                meldung.Length > 500 ? meldung[..500] : meldung);
            throw new InvalidOperationException("Die Notenerkennung endete mit einem Fehler.");
        }
    }

    /// <summary>Liest die Ausgabe mit und wertet die Zeile „@ERGEBNIS {…}“ aus.</summary>
    private async Task MitlesenAsync(StreamReader leser, Auftrag auftrag, CancellationToken abbruch)
    {
        while (await leser.ReadLineAsync(abbruch) is { } zeile)
        {
            if (!zeile.StartsWith("@ERGEBNIS ", StringComparison.Ordinal))
                continue;
            try
            {
                using var baum = JsonDocument.Parse(zeile["@ERGEBNIS ".Length..]);
                var w = baum.RootElement;
                if (w.TryGetProperty("noten", out var n)) auftrag.Noten = n.GetInt32();
                if (w.TryGetProperty("tiefste", out var t)) auftrag.Tiefste = t.GetString() ?? "";
                if (w.TryGetProperty("hoechste", out var h)) auftrag.Hoechste = h.GetString() ?? "";
            }
            catch (JsonException)
            {
                _protokoll.LogWarning("Unlesbare Ergebniszeile von noten.py.");
            }
        }
    }

    private static string Zahl(double wert) => wert.ToString("0.###", CultureInfo.InvariantCulture);

    // ---- Aufräumen ----------------------------------------------------------------------------

    /// <summary>Wirft Aufträge und Ordner weg, die älter sind als die Aufbewahrungszeit.</summary>
    public void Aufraeumen()
    {
        var grenze = DateTime.UtcNow - Aufbewahren;
        foreach (var auftrag in _auftraege.Values.Where(a => a.Erstellt < grenze).ToList())
        {
            if (auftrag.Status is Stand.Wartet or Stand.Laeuft)
                continue;
            _auftraege.TryRemove(auftrag.Kennung, out _);
            try { Directory.Delete(auftrag.Ordner, recursive: true); } catch { /* schon weg */ }
        }

        // Ordner ohne Auftrag (nach einem Neustart der Website) ebenfalls wegräumen.
        if (!Directory.Exists(_arbeitOrdner))
            return;
        var bekannt = _auftraege.Values.Select(a => a.Ordner).ToHashSet();
        foreach (var ordner in Directory.EnumerateDirectories(_arbeitOrdner))
        {
            if (bekannt.Contains(ordner) || Directory.GetCreationTimeUtc(ordner) >= grenze)
                continue;
            try { Directory.Delete(ordner, recursive: true); } catch { /* schon weg */ }
        }
    }

    /// <summary>Beim Start der Website ist kein Auftrag mehr am Leben: alles leeren.</summary>
    public void BeimStartLeeren()
    {
        if (!Directory.Exists(_arbeitOrdner))
            return;
        foreach (var ordner in Directory.EnumerateDirectories(_arbeitOrdner))
        {
            try { Directory.Delete(ordner, recursive: true); } catch { /* egal */ }
        }
    }

    public void Dispose()
    {
        _einerNachDemAnderen.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>Räumt alte Notenaufträge weg: beim Start und danach alle 15 Minuten.</summary>
public sealed class NotenAufraeumer(NotenAuftraege auftraege) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken abbruch)
    {
        auftraege.BeimStartLeeren();
        while (!abbruch.IsCancellationRequested)
        {
            try { auftraege.Aufraeumen(); } catch { /* beim nächsten Mal wieder */ }
            try { await Task.Delay(TimeSpan.FromMinutes(15), abbruch); }
            catch (OperationCanceledException) { return; }
        }
    }
}
