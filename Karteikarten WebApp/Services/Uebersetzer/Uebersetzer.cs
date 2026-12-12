using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Uebersetzer;

/// <summary>
/// Übersetzt Texte zwischen Deutsch, Englisch, Spanisch und Französisch – auf der CPU, ohne
/// Internet und ohne das große Sprachmodell.
///
/// Warum nicht einfach das Sprachmodell fragen: Die KI-Karteikarten lassen dafür erst ein
/// anderes Modell auf die Grafikkarte laden (siehe KartenKi). Für einen Knopf, der beim Tippen
/// einer Vokabel sofort antworten soll, ist das nichts. Hier rechnet CTranslate2 mit den
/// OPUS-MT-Modellen: gemessen 0,13 s zum Laden und rund 30 ms je kurzem Text.
///
/// Die Arbeit macht deploy/uebersetzer/uebersetzen.py in einem eigenen Prozess; dieser Dienst
/// prüft die Grenzen, startet ihn und liest das Ergebnis.
/// </summary>
public class Uebersetzer
{
    private readonly string _python;
    private readonly string _skript;
    private readonly string _modellOrdner;
    private readonly string _kerne;
    private readonly int _faeden;
    private readonly int _hoechstZeichen;
    private readonly int _hoechstTexte;
    private readonly int _hoechstZeichenGesamt;
    private readonly int _zeitgrenzeSekunden;
    private readonly SemaphoreSlim _bremse;
    private readonly ILogger<Uebersetzer> _protokoll;

    /// <summary>Die Sprachen in der Auswahl. Kürzel wie in <see cref="Models.Karte.SpracheVorne"/>.</summary>
    public static readonly (string Kuerzel, string Name)[] Sprachen =
    [
        ("de", "Deutsch"),
        ("en", "Englisch"),
        ("es", "Spanisch"),
        ("fr", "Französisch")
    ];

    public Uebersetzer(IConfiguration einstellungen, ILogger<Uebersetzer> protokoll)
    {
        _protokoll = protokoll;
        var heim = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var basis = Path.Combine(heim, ".local", "share", "blueprinthub");
        var abschnitt = einstellungen.GetSection("Uebersetzer");

        _python = abschnitt["Python"] ?? Path.Combine(basis, "uebersetzer-umgebung", "bin", "python");
        _skript = abschnitt["Skript"] ?? SkriptSuchen(heim);
        _modellOrdner = abschnitt["Modelle"] ?? Path.Combine(basis, "uebersetzer-modelle");
        // Knoten 0 wie Vorlesen und Spurtrennung; Knoten 1 (Kerne 48-95) gehört dem Sprachmodell.
        _kerne = abschnitt["Kerne"] ?? "32-47,128-143";
        _faeden = abschnitt.GetValue("Faeden", 4);
        _hoechstZeichen = abschnitt.GetValue("HoechstZeichen", 1000);
        // Ein ganzer Stapel geht in einem Lauf durch – 600 Texte sind 300 Karten mit beiden Seiten.
        _hoechstTexte = abschnitt.GetValue("HoechstTexte", 600);
        _hoechstZeichenGesamt = abschnitt.GetValue("HoechstZeichenGesamt", 120_000);
        // 90 Sekunden: Cloudflare bricht eine Anfrage nach 100 Sekunden ab. Lieber vorher mit
        // eigener Meldung aufhören als den Besucher auf eine Fehlerseite von Cloudflare schicken.
        // Gemessen reicht das weit: ein kurzer Text braucht rund 30 ms, 600 Texte also gut 20 s.
        _zeitgrenzeSekunden = abschnitt.GetValue("ZeitgrenzeSekunden", 90);
        _bremse = new SemaphoreSlim(Math.Max(1, abschnitt.GetValue("Gleichzeitig", 2)));
    }

    /// <summary>
    /// Wo uebersetzen.py liegt – erst im Ordner der laufenden Anwendung (Entwicklungszweig),
    /// sonst in der Produktion. Gleiches Vorgehen wie bei Musik und Sprachausgabe.
    /// </summary>
    private static string SkriptSuchen(string heim)
    {
        var produktion = Path.Combine(heim, "KI-Ordner", "Karteikarten App",
            "deploy", "uebersetzer", "uebersetzen.py");
        var ordner = AppContext.BaseDirectory;
        for (var tiefe = 0; tiefe < 6 && ordner.Length > 1; tiefe++)
        {
            var versuch = Path.Combine(ordner, "deploy", "uebersetzer", "uebersetzen.py");
            if (File.Exists(versuch))
                return versuch;
            ordner = Path.GetDirectoryName(ordner.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            if (ordner.Length == 0)
                break;
        }
        return produktion;
    }

    /// <summary>Höchstzahl Texte je Aufruf (die Seite richtet ihre Stückelung danach).</summary>
    public int HoechstTexte => _hoechstTexte;

    /// <summary>Die vorhandenen Sprachpaare, einmal von der Platte gelesen.</summary>
    private HashSet<(string Von, string Nach)>? _paare;

    private HashSet<(string, string)> Paare()
    {
        if (_paare is { Count: > 0 })
            return _paare;

        // Nicht zwischenspeichern, solange nichts da ist: So merkt die Website es ohne Neustart,
        // wenn deploy/uebersetzer/einrichten.sh die Pakete nachträglich installiert.
        var gefunden = new HashSet<(string, string)>();
        try
        {
            foreach (var ordner in Directory.EnumerateDirectories(_modellOrdner))
            {
                var beschreibung = Path.Combine(ordner, "metadata.json");
                if (!File.Exists(beschreibung) || !Directory.Exists(Path.Combine(ordner, "model")))
                    continue;
                using var baum = JsonDocument.Parse(File.ReadAllText(beschreibung));
                var von = baum.RootElement.TryGetProperty("from_code", out var v) ? v.GetString() : null;
                var nach = baum.RootElement.TryGetProperty("to_code", out var n) ? n.GetString() : null;
                if (!string.IsNullOrEmpty(von) && !string.IsNullOrEmpty(nach))
                    gefunden.Add((von, nach));
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _protokoll.LogWarning(ex, "Die Sprachpakete in {Ordner} ließen sich nicht lesen.", _modellOrdner);
        }
        if (gefunden.Count > 0)
            _paare = gefunden;
        return gefunden;
    }

    /// <summary>true, wenn die Übersetzung eingerichtet ist (Umgebung, Skript, Sprachpakete).</summary>
    public bool Verfuegbar => File.Exists(_python) && File.Exists(_skript) && Paare().Count > 0;

    /// <summary>Was zum Betrieb fehlt (für den Hinweis an den Betreiber).</summary>
    public string WasFehlt => !File.Exists(_python) ? "Umgebung (deploy/uebersetzer/einrichten.sh)"
        : !File.Exists(_skript) ? "deploy/uebersetzer/uebersetzen.py"
        : Paare().Count == 0 ? "Sprachpakete (deploy/uebersetzer/einrichten.sh)"
        : "";

    /// <summary>Ist diese Richtung möglich – unmittelbar oder über Englisch?</summary>
    public bool Moeglich(string? von, string? nach)
    {
        if (string.IsNullOrEmpty(von) || string.IsNullOrEmpty(nach))
            return false;
        if (von == nach)
            return true;
        var paare = Paare();
        return paare.Contains((von, nach)) || (paare.Contains((von, "en")) && paare.Contains(("en", nach)));
    }

    /// <summary>
    /// true, wenn diese Richtung über Englisch läuft. Die Seite sagt es dem Benutzer: Zwei
    /// Durchgänge sind spürbar ungenauer als ein Modell, das die Richtung selbst gelernt hat.
    /// </summary>
    public bool UeberEnglisch(string? von, string? nach)
        => von != nach && !Paare().Contains((von ?? "", nach ?? "")) && Moeglich(von, nach);

    /// <summary>Name der Sprache für die Anzeige („Deutsch“), sonst das Kürzel selbst.</summary>
    public static string SprachName(string? kuerzel)
        => Sprachen.FirstOrDefault(s => s.Kuerzel == kuerzel).Name ?? kuerzel ?? "";

    /// <summary>
    /// Übersetzt alle Texte auf einmal. Ergebnis hat dieselbe Länge und Reihenfolge wie die
    /// Eingabe; leere Texte bleiben leer. <c>null</c> heißt: nicht eingerichtet, Richtung nicht
    /// möglich, zu viel auf einmal oder der Lauf ist schiefgegangen.
    /// </summary>
    public async Task<string[]?> UebersetzenAsync(IReadOnlyList<string?> texte, string von, string nach,
        CancellationToken abbruch)
    {
        if (!Verfuegbar || !Moeglich(von, nach) || texte.Count == 0 || texte.Count > _hoechstTexte)
            return null;

        var sauber = texte
            .Select(t => (t ?? "").Trim())
            .Select(t => t.Length > _hoechstZeichen ? t[.._hoechstZeichen] : t)
            .ToArray();
        if (sauber.Sum(t => t.Length) > _hoechstZeichenGesamt)
            return null;
        if (sauber.All(t => t.Length == 0))
            return sauber;
        if (von == nach)
            return sauber;

        await _bremse.WaitAsync(abbruch);
        try
        {
            return await LaufenLassenAsync(sauber, von, nach, abbruch);
        }
        finally
        {
            _bremse.Release();
        }
    }

    private async Task<string[]?> LaufenLassenAsync(string[] texte, string von, string nach,
        CancellationToken abbruch)
    {
        var start = new ProcessStartInfo("/usr/bin/nice")
        {
            WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var wert in new[]
                 {
                     "-n", "5", "/usr/bin/taskset", "-c", _kerne,
                     _python, "-I", _skript,
                     "--von", von, "--nach", nach,
                     "--modelle", _modellOrdner,
                     "--faeden", _faeden.ToString()
                 })
            start.ArgumentList.Add(wert);

        // Eigene, enge Umgebung: keine Grafikkarte, feste Fadenzahl.
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        start.Environment["HOME"] = Path.GetTempPath();
        start.Environment["TMPDIR"] = Path.GetTempPath();
        start.Environment["CUDA_VISIBLE_DEVICES"] = "";
        start.Environment["HIP_VISIBLE_DEVICES"] = "";
        start.Environment["OMP_NUM_THREADS"] = _faeden.ToString();
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        start.Environment["PYTHONUNBUFFERED"] = "1";

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            throw new InvalidOperationException("Der Übersetzer ließ sich nicht starten.");

        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromSeconds(_zeitgrenzeSekunden));

        var ausgabe = vorgang.StandardOutput.ReadToEndAsync(frist.Token);
        var fehlertext = vorgang.StandardError.ReadToEndAsync(frist.Token);
        try
        {
            // Die Texte gehen als JSON über die Standardeingabe – nie über die Kommandozeile.
            await vorgang.StandardInput.WriteAsync(
                JsonSerializer.Serialize(texte).AsMemory(), frist.Token);
            vorgang.StandardInput.Close();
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
            _protokoll.LogWarning("uebersetzen.py endete mit Code {Code} ({Von}→{Nach}): {Meldung}",
                vorgang.ExitCode, von, nach, meldung.Length > 500 ? meldung[..500] : meldung);
            return null;
        }

        try
        {
            var ergebnis = JsonSerializer.Deserialize<string[]>(await ausgabe);
            if (ergebnis is null || ergebnis.Length != texte.Length)
            {
                _protokoll.LogWarning("uebersetzen.py lieferte {Anzahl} statt {Soll} Texte.",
                    ergebnis?.Length ?? -1, texte.Length);
                return null;
            }
            return ergebnis;
        }
        catch (JsonException ex)
        {
            _protokoll.LogWarning(ex, "Die Antwort von uebersetzen.py war kein gültiges JSON.");
            return null;
        }
    }
}
