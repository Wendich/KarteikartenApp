using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Karteikarten_WebApp.Services.Sprachausgabe;

/// <summary>
/// Liest Text mit einer Servicestimme vor: Piper (deploy/piper/sprechen.py) macht daraus eine
/// WAV-Datei, die Website schickt sie an den Browser.
///
/// Warum überhaupt: Bis hierher las <c>wwwroot/js/vorlesen.js</c> allein mit der Stimme des
/// Browsers vor (SpeechSynthesis). Die ist auf jedem Gerät eine andere, auf vielen Handys gar
/// keine, und sie kann die Sprache einer Karte nicht wissen – englische Vokabeln klangen
/// deutsch. Diese Stimmen liegen auf dem Server, klingen überall gleich und richten sich nach
/// den Sprachfeldern der Karte.
///
/// Keine Grafikkarte, kein Hintergrundauftrag: Ein kurzer Satz ist in etwa einer Sekunde
/// gesprochen (gemessen: Stimme laden 0,4 s, sprechen 0,5 s für 4 s Ton mit 8 Fäden), und
/// jedes Ergebnis landet im Zwischenspeicher. Wer eine Vokabel zum zweiten Mal anhört,
/// bekommt sie sofort.
/// </summary>
public class Sprachausgabe
{
    private readonly string _python;
    private readonly string _skript;
    private readonly string _stimmenOrdner;
    private readonly string _zwischenspeicher;
    private readonly string _kerne;
    private readonly int _faeden;
    private readonly int _hoechstZeichen;
    private readonly int _zeitgrenzeSekunden;
    private readonly double _tempo;
    private readonly long _hoechstBytes;
    private readonly SemaphoreSlim _bremse;
    private readonly ILogger<Sprachausgabe> _protokoll;

    /// <summary>Zählt die neu gesprochenen Dateien, damit nicht nach jeder aufgeräumt wird.</summary>
    private int _seitAufraeumen;

    public Sprachausgabe(IConfiguration einstellungen, ILogger<Sprachausgabe> protokoll)
    {
        _protokoll = protokoll;
        var heim = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var basis = Path.Combine(heim, ".local", "share", "blueprinthub");
        var abschnitt = einstellungen.GetSection("Sprachausgabe");

        _python = abschnitt["Python"] ?? Path.Combine(basis, "piper-umgebung", "bin", "python");
        _skript = abschnitt["Skript"] ?? SkriptSuchen(heim);
        _stimmenOrdner = abschnitt["Stimmen"] ?? Path.Combine(basis, "piper-stimmen");
        _zwischenspeicher = abschnitt["Zwischenspeicher"] ?? Path.Combine(basis, "piper-zwischenspeicher");
        // Kerne auf Knoten 0 – dort läuft die Website selbst. Das Sprachmodell hat Knoten 1
        // (Kerne 48-95) für sich, und daran soll das Vorlesen nicht rühren. Derselbe Block wie
        // in deploy/piper/einrichten.sh.
        _kerne = abschnitt["Kerne"] ?? "32-47,128-143";
        // Acht Fäden: gemessen der Punkt, an dem es nicht mehr lohnt (4 s Ton in 0,54 s;
        // mit vier Fäden 1,17 s, mit zwei 1,63 s). Ohne Vorgabe nähme ONNX alle 144 Kerne –
        // für einen Satz Text, neben Website, Sprachmodell und Mining. Siehe sprechen.py.
        _faeden = abschnitt.GetValue("Faeden", 8);
        // Eine Karteikarte ist kurz. Die Grenze schützt den Server davor, dass jemand über den
        // Endpunkt ganze Bücher sprechen lässt; 1200 Zeichen sind rund 80 Sekunden Ton.
        _hoechstZeichen = abschnitt.GetValue("HoechstZeichen", 1200);
        _zeitgrenzeSekunden = abschnitt.GetValue("ZeitgrenzeSekunden", 60);
        _tempo = abschnitt.GetValue("Tempo", 1.0);
        _hoechstBytes = abschnitt.GetValue("ZwischenspeicherMb", 500) * 1024L * 1024L;
        _bremse = new SemaphoreSlim(Math.Max(1, abschnitt.GetValue("Gleichzeitig", 2)));
    }

    /// <summary>
    /// Wo sprechen.py liegt. Zuerst im Ordner der laufenden Anwendung (dann arbeitet der
    /// Entwicklungszweig mit seinem eigenen Skript), sonst in der Produktion. Gibt es beides
    /// nicht, bleibt der Produktionspfad stehen – dann sagt WasFehlt, was fehlt.
    /// Gleiches Vorgehen wie bei der Musikerzeugung (Services/Musik/MusikAuftraege.cs).
    /// </summary>
    private static string SkriptSuchen(string heim)
    {
        var produktion = Path.Combine(heim, "KI-Ordner", "Karteikarten App",
            "deploy", "piper", "sprechen.py");
        var ordner = AppContext.BaseDirectory;
        for (var tiefe = 0; tiefe < 6 && ordner.Length > 1; tiefe++)
        {
            var versuch = Path.Combine(ordner, "deploy", "piper", "sprechen.py");
            if (File.Exists(versuch))
                return versuch;
            ordner = Path.GetDirectoryName(ordner.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            if (ordner.Length == 0)
                break;
        }
        return produktion;
    }

    /// <summary>Vollständiger Pfad der Stimmdatei.</summary>
    private string StimmPfad(Stimmen.Stimme stimme) => Path.Combine(_stimmenOrdner, stimme.Datei + ".onnx");

    /// <summary>
    /// true, wenn die Sprachausgabe auf diesem Server eingerichtet ist: Piper-Umgebung, Skript
    /// und alle Stimmdateien. Fehlt etwas, liest die Seite mit der Browserstimme vor.
    /// </summary>
    public bool Verfuegbar => File.Exists(_python) && File.Exists(_skript)
        && Stimmen.Alle.All(s => File.Exists(StimmPfad(s)));

    /// <summary>Was zum Betrieb fehlt (für den Hinweis an den Betreiber).</summary>
    public string WasFehlt => !File.Exists(_python) ? "Piper-Umgebung (deploy/piper/einrichten.sh)"
        : !File.Exists(_skript) ? "deploy/piper/sprechen.py"
        : Stimmen.Alle.FirstOrDefault(s => !File.Exists(StimmPfad(s))) is { } fehlt
            ? $"Stimme {fehlt.Datei} (deploy/piper/einrichten.sh)"
            : "";

    /// <param name="Datei">Fertige WAV-Datei im Zwischenspeicher.</param>
    /// <param name="Stimme">Welche Stimme gesprochen hat.</param>
    /// <param name="Bekannt">true, wenn die Datei schon im Zwischenspeicher lag.</param>
    public record Ergebnis(string Datei, Stimmen.Stimme Stimme, bool Bekannt);

    /// <summary>
    /// Macht aus dem Text einer Karte das, was Piper gesprochen bekommt: ohne Steuerzeichen,
    /// ohne doppelte Leerzeichen, auf die Höchstlänge gekürzt. Leerer Text gibt leeren Text –
    /// der Aufrufer bricht dann ab.
    /// </summary>
    public string TextAufbereiten(string? eingabe)
    {
        if (string.IsNullOrWhiteSpace(eingabe))
            return "";
        var bau = new StringBuilder(Math.Min(eingabe.Length, _hoechstZeichen));
        var letzteWarLeer = false;
        foreach (var zeichen in eingabe)
        {
            var c = char.IsControl(zeichen) || char.IsWhiteSpace(zeichen) ? ' ' : zeichen;
            if (c == ' ')
            {
                if (letzteWarLeer || bau.Length == 0)
                    continue;
                letzteWarLeer = true;
            }
            else
            {
                letzteWarLeer = false;
            }
            bau.Append(c);
            if (bau.Length >= _hoechstZeichen)
                break;
        }
        return bau.ToString().TrimEnd();
    }

    /// <summary>
    /// Spricht den Text und gibt die fertige Tondatei zurück. <c>null</c> heißt: nichts zu
    /// sprechen oder nicht eingerichtet – dann übernimmt im Browser wieder die eigene Stimme.
    /// </summary>
    /// <param name="text">Text der Karte, roh wie er von der Seite kommt.</param>
    /// <param name="sprache">Sprachkürzel der Kartenseite (de, en, es, fr, auto).</param>
    public async Task<Ergebnis?> SprechenAsync(string? text, string? sprache, CancellationToken abbruch)
    {
        if (!Verfuegbar)
            return null;

        var sauber = TextAufbereiten(text);
        if (sauber.Length == 0)
            return null;

        var stimme = Stimmen.Fuer(sprache);
        var ziel = ZielDatei(sauber, stimme);

        // Schon einmal gesprochen: sofort ausliefern. Das ist der Normalfall beim Lernen,
        // weil dieselben Karten immer wieder drankommen.
        if (File.Exists(ziel))
        {
            // Damit das Aufräumen weiß, was in Gebrauch ist (es wirft das Älteste weg).
            try { File.SetLastWriteTimeUtc(ziel, DateTime.UtcNow); } catch { /* nicht wichtig */ }
            return new Ergebnis(ziel, stimme, true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);

        // Höchstens ein paar Sprechvorgänge gleichzeitig: jeder nimmt acht Kerne, und die
        // Website soll auch dann flüssig bleiben, wenn eine Schulklasse gleichzeitig klickt.
        await _bremse.WaitAsync(abbruch);
        try
        {
            // Beim Warten kann ein anderer Aufruf denselben Text gesprochen haben.
            if (File.Exists(ziel))
                return new Ergebnis(ziel, stimme, true);

            await PiperLaufenLassenAsync(sauber, stimme, ziel, abbruch);
        }
        finally
        {
            _bremse.Release();
        }

        if (!File.Exists(ziel))
            return null;

        if (Interlocked.Increment(ref _seitAufraeumen) >= 100)
        {
            Interlocked.Exchange(ref _seitAufraeumen, 0);
            try { Aufraeumen(); }
            catch (Exception ex) { _protokoll.LogWarning(ex, "Zwischenspeicher der Sprachausgabe ließ sich nicht aufräumen."); }
        }

        return new Ergebnis(ziel, stimme, false);
    }

    /// <summary>
    /// Dateiname im Zwischenspeicher: der Fingerabdruck aus Stimme, Tempo und Text. Gleicher
    /// Text in gleicher Stimme ergibt denselben Namen, also genau eine Datei.
    /// Die ersten zwei Zeichen werden zum Unterordner, damit kein Ordner mit zehntausenden
    /// Einträgen entsteht.
    /// </summary>
    private string ZielDatei(string text, Stimmen.Stimme stimme)
    {
        var abdruck = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{stimme.Datei}|{_tempo:0.00}|{text}"))).ToLowerInvariant();
        return Path.Combine(_zwischenspeicher, abdruck[..2], abdruck + ".wav");
    }

    private async Task PiperLaufenLassenAsync(string text, Stimmen.Stimme stimme, string ziel, CancellationToken abbruch)
    {
        // nice + taskset: die Website und das Sprachmodell sollen nichts merken.
        var start = new ProcessStartInfo("/usr/bin/nice")
        {
            WorkingDirectory = _zwischenspeicher,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var wert in new[]
                 {
                     "-n", "5", "/usr/bin/taskset", "-c", _kerne,
                     _python, "-I", _skript,
                     "--stimme", StimmPfad(stimme),
                     "--ziel", ziel,
                     "--faeden", _faeden.ToString(),
                     "--tempo", _tempo.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                 })
            start.ArgumentList.Add(wert);

        // Eigene, enge Umgebung: keine Grafikkarte (die gehört dem Sprachmodell und der Musik),
        // feste Fadenzahl, nichts aus der Umgebung der Website.
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        start.Environment["HOME"] = _zwischenspeicher;
        start.Environment["TMPDIR"] = _zwischenspeicher;
        start.Environment["CUDA_VISIBLE_DEVICES"] = "";
        start.Environment["HIP_VISIBLE_DEVICES"] = "";
        start.Environment["OMP_NUM_THREADS"] = _faeden.ToString();
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        start.Environment["PYTHONUNBUFFERED"] = "1";

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            throw new InvalidOperationException("Die Sprachausgabe ließ sich nicht starten.");

        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromSeconds(_zeitgrenzeSekunden));

        // Der Text geht über die Standardeingabe: So kommt er unverändert an, egal welche
        // Zeichen die Karte enthält, und steht nirgends in einer Kommandozeile.
        var fehlertext = vorgang.StandardError.ReadToEndAsync(frist.Token);
        var ausgabe = vorgang.StandardOutput.ReadToEndAsync(frist.Token);
        try
        {
            await vorgang.StandardInput.WriteAsync(text.AsMemory(), frist.Token);
            vorgang.StandardInput.Close();
            await vorgang.WaitForExitAsync(frist.Token);
        }
        catch (OperationCanceledException)
        {
            try { vorgang.Kill(entireProcessTree: true); } catch { /* schon beendet */ }
            try { File.Delete(ziel + ".teil"); } catch { /* war nie da */ }
            throw;
        }

        if (vorgang.ExitCode != 0)
        {
            var meldung = (await fehlertext).Trim();
            _protokoll.LogWarning("sprechen.py endete mit Code {Code} (Stimme {Stimme}): {Meldung}",
                vorgang.ExitCode, stimme.Datei, meldung.Length > 500 ? meldung[..500] : meldung);
            return;
        }
        _ = await ausgabe;
    }

    /// <summary>
    /// Hält den Zwischenspeicher unter der eingestellten Größe: Wird er zu groß, fliegen die
    /// am längsten nicht mehr gehörten Dateien heraus, bis vier Fünftel übrig sind. Verloren
    /// geht dabei nichts – was fehlt, spricht Piper beim nächsten Klick neu.
    /// </summary>
    public void Aufraeumen()
    {
        if (!Directory.Exists(_zwischenspeicher))
            return;
        var dateien = new DirectoryInfo(_zwischenspeicher)
            .EnumerateFiles("*.wav", SearchOption.AllDirectories)
            .ToList();
        var belegt = dateien.Sum(d => d.Length);
        if (belegt <= _hoechstBytes)
            return;

        var ziel = _hoechstBytes * 4 / 5;
        foreach (var datei in dateien.OrderBy(d => d.LastWriteTimeUtc))
        {
            if (belegt <= ziel)
                break;
            var groesse = datei.Length;
            try
            {
                datei.Delete();
                belegt -= groesse;
            }
            catch (IOException) { /* gerade in Benutzung, dann beim nächsten Mal */ }
        }
        _protokoll.LogInformation("Zwischenspeicher der Sprachausgabe aufgeräumt, jetzt {Mb} MB.",
            belegt / (1024 * 1024));
    }
}
