using System.Diagnostics;
using System.Text;

namespace Karteikarten_WebApp.Services.Ocr;

/// <summary>
/// Liest Text aus einem Foto oder Scan (OCR) – auf der CPU, ohne Internet und ohne das große
/// Sprachmodell.
///
/// Die Arbeit macht Tesseract, das seit Jahrzehnten gepflegte Standardprogramm dafür. Es wird
/// als eigener Prozess gestartet, genau wie der Übersetzer sein Python-Skript startet: Die
/// WebApp reicht eine Datei hinein und liest den Text heraus.
///
/// Tesseract gehört nicht zur WebApp und wird nicht mitgeliefert. Fehlt es, bleibt die Seite
/// „Foto einlesen“ erreichbar, sagt aber deutlich, was der Betreiber nachinstallieren muss
/// (siehe deploy/ocr/einrichten.sh). Nichts stürzt deswegen ab.
/// </summary>
public sealed class Texterkennung
{
    private readonly string _programm;
    private readonly string _kerne;
    private readonly string _psm;
    private readonly int _zeitgrenzeSekunden;
    private readonly SemaphoreSlim _bremse;
    private readonly ILogger<Texterkennung> _protokoll;

    /// <summary>Höchstgröße eines Bildes für die Texterkennung.</summary>
    public const long MaxBytes = 12 * 1024 * 1024;

    /// <summary>Bildformate, die angenommen werden (Tesseract liest sie über Leptonica).</summary>
    public static readonly string[] ErlaubteEndungen =
        [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tif", ".tiff"];

    /// <summary>accept-Attribut für das Datei-Feld im Formular.</summary>
    public static string AcceptAttribut => string.Join(",", ErlaubteEndungen) + ",image/*";

    /// <summary>
    /// Die Sprachen zur Auswahl. Links das Kürzel für Tesseract, rechts die Beschriftung.
    /// Die Sprachdateien müssen installiert sein (tesseract-ocr-deu usw.).
    /// </summary>
    public static readonly (string Kuerzel, string Name)[] Sprachen =
    [
        ("deu", "Deutsch"),
        ("deu+eng", "Deutsch und Englisch"),
        ("eng", "Englisch"),
        ("spa", "Spanisch"),
        ("fra", "Französisch")
    ];

    public Texterkennung(IConfiguration einstellungen, ILogger<Texterkennung> protokoll)
    {
        _protokoll = protokoll;
        var abschnitt = einstellungen.GetSection("Texterkennung");
        _programm = abschnitt["Programm"] ?? "/usr/bin/tesseract";
        // Knoten 0 wie Vorlesen, Übersetzer und Spurtrennung; Knoten 1 gehört dem Sprachmodell.
        _kerne = abschnitt["Kerne"] ?? "32-47,128-143";
        // 3 = Tesseract sucht sich die Seitenaufteilung selbst. Für abfotografierte Buchseiten
        // ist das die beste Voreinstellung; 6 („ein Textblock“) hilft bei engen Ausschnitten.
        _psm = abschnitt["Seitenaufteilung"] ?? "3";
        _zeitgrenzeSekunden = abschnitt.GetValue("ZeitgrenzeSekunden", 60);
        _bremse = new SemaphoreSlim(Math.Max(1, abschnitt.GetValue("Gleichzeitig", 2)));
    }

    /// <summary>true, wenn Tesseract installiert ist.</summary>
    public bool Verfuegbar => File.Exists(_programm);

    /// <summary>Was zum Betrieb fehlt (Hinweis an den Betreiber).</summary>
    public string WasFehlt => Verfuegbar
        ? ""
        : $"Tesseract ({_programm}) ist nicht installiert. Einrichten: bash deploy/ocr/einrichten.sh";

    /// <summary>Gibt es die Sprachdatei zu diesem Kürzel? (Mehrteilige wie „deu+eng“ einzeln geprüft.)</summary>
    public bool SpracheVorhanden(string kuerzel)
    {
        if (!Verfuegbar)
            return false;
        var vorhanden = InstallierteSprachen();
        return kuerzel.Split('+', StringSplitOptions.RemoveEmptyEntries).All(vorhanden.Contains);
    }

    private HashSet<string>? _sprachen;

    /// <summary>
    /// Welche Sprachdateien liegen vor? Einmal ermittelt und gemerkt – kommt eine dazu, muss
    /// die WebApp neu starten, das passiert beim Nachinstallieren ohnehin.
    /// </summary>
    private HashSet<string> InstallierteSprachen()
    {
        if (_sprachen is not null)
            return _sprachen;

        var gefunden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var start = new ProcessStartInfo(_programm)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            start.ArgumentList.Add("--list-langs");
            using var vorgang = Process.Start(start);
            if (vorgang is not null)
            {
                // Die Liste kommt je nach Fassung auf der Standard- oder der Fehlerausgabe.
                var ausgabe = vorgang.StandardOutput.ReadToEnd() + vorgang.StandardError.ReadToEnd();
                vorgang.WaitForExit(10_000);
                foreach (var zeile in ausgabe.Split('\n'))
                {
                    var wort = zeile.Trim();
                    if (wort.Length > 0 && !wort.Contains(' ') && !wort.Contains(':'))
                        gefunden.Add(wort);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            _protokoll.LogWarning(ex, "Die Sprachliste von Tesseract ließ sich nicht lesen.");
        }

        _sprachen = gefunden;
        return gefunden;
    }

    /// <summary>
    /// Liest den Text aus einer Bilddatei. <c>null</c> heißt: nicht eingerichtet, Sprache nicht
    /// vorhanden oder der Lauf ist schiefgegangen.
    /// </summary>
    /// <param name="bild">Die hochgeladene Datei.</param>
    /// <param name="sprache">Kürzel wie „deu“ oder „deu+eng“.</param>
    public async Task<string?> ErkennenAsync(IFormFile bild, string sprache, CancellationToken abbruch)
    {
        if (!Verfuegbar || bild.Length == 0 || bild.Length > MaxBytes)
            return null;
        if (!Sprachen.Any(s => s.Kuerzel == sprache) || !SpracheVorhanden(sprache))
            return null;

        var endung = Path.GetExtension(bild.FileName).ToLowerInvariant();
        if (!ErlaubteEndungen.Contains(endung))
            return null;

        // Tesseract braucht eine Datei; der Upload wird dafür zwischengelegt und danach gelöscht.
        var datei = Path.Combine(Path.GetTempPath(), "ocr-" + Guid.NewGuid().ToString("N") + endung);
        await _bremse.WaitAsync(abbruch);
        try
        {
            await using (var ziel = File.Create(datei))
                await bild.CopyToAsync(ziel, abbruch);

            return await LaufenLassenAsync(datei, sprache, abbruch);
        }
        finally
        {
            _bremse.Release();
            try { File.Delete(datei); } catch { /* Aufräumen darf scheitern */ }
        }
    }

    private async Task<string?> LaufenLassenAsync(string datei, string sprache, CancellationToken abbruch)
    {
        var start = new ProcessStartInfo("/usr/bin/nice")
        {
            WorkingDirectory = Path.GetTempPath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var wert in new[]
                 {
                     "-n", "5", "/usr/bin/taskset", "-c", _kerne,
                     _programm, datei, "stdout",
                     "-l", sprache,
                     "--psm", _psm
                 })
            start.ArgumentList.Add(wert);

        // Eigene, enge Umgebung – wie beim Übersetzer.
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        start.Environment["HOME"] = Path.GetTempPath();
        start.Environment["TMPDIR"] = Path.GetTempPath();
        start.Environment["OMP_THREAD_LIMIT"] = "4";

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            return null;

        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromSeconds(_zeitgrenzeSekunden));

        var ausgabe = vorgang.StandardOutput.ReadToEndAsync(frist.Token);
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
            _protokoll.LogWarning("tesseract endete mit Code {Code}: {Meldung}",
                vorgang.ExitCode, meldung.Length > 500 ? meldung[..500] : meldung);
            return null;
        }

        return Aufraeumen(await ausgabe);
    }

    /// <summary>
    /// Typische OCR-Eigenheiten glätten: getrennte Wörter am Zeilenende zusammenziehen,
    /// Leerzeichen zusammenfassen, Leerzeilen begrenzen.
    /// </summary>
    private static string Aufraeumen(string roh)
    {
        var text = roh.ReplaceLineEndings("\n").Replace(' ', ' ');
        var zeilen = text.Split('\n')
            .Select(z => System.Text.RegularExpressions.Regex.Replace(z, @"[ \t]+", " ").Trim())
            .ToList();

        var fertig = new StringBuilder();
        for (var i = 0; i < zeilen.Count; i++)
        {
            var zeile = zeilen[i];
            // Trennstrich am Zeilenende: „Wörter-\nbuch“ wird wieder zu „Wörterbuch“.
            if (zeile.EndsWith('-') && i + 1 < zeilen.Count && zeilen[i + 1].Length > 0
                && char.IsLower(zeilen[i + 1][0]))
            {
                fertig.Append(zeile[..^1]);
                continue;
            }
            fertig.Append(zeile).Append('\n');
        }

        return System.Text.RegularExpressions.Regex
            .Replace(fertig.ToString(), @"\n{3,}", "\n\n").Trim();
    }
}
