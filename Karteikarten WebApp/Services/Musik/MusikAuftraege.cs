using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Musik;

/// <summary>
/// Die Musikerzeugung auf dem Server: nimmt Beschreibung und Liedtext an, lässt ACE-Step 1.5 XL
/// in einem eigenen Container auf der Grafikkarte rechnen und hält den Fortschritt bereit.
///
/// Warum als Auftrag und nicht in der Anfrage: Cloudflare bricht jede Anfrage nach 100 Sekunden
/// ab, ein Lied von vier Minuten braucht aber mehrere Minuten. Die Seite fragt deshalb alle zwei
/// Sekunden den Stand ab – genau wie die Spurtrennung.
///
/// Warum nur einer gleichzeitig: ACE-Step belegt in der Spitze 13,8 GB der 16 GB der Karte.
/// Zwei Lieder gleichzeitig gehen nicht, und das Sprachmodell muss währenddessen weichen.
/// Das Entladen und Zurückholen macht deploy/acestep/musiklauf.sh; dieser Dienst hält
/// währenddessen die Sperre des Modellwechsels, damit die Website nicht dazwischenfunkt.
/// Die Spurtrennung rechnet nur auf dem Prozessor und läuft unberührt weiter.
/// </summary>
public sealed partial class MusikAuftraege : IDisposable
{
    public enum Stand { Wartet, Laeuft, Fertig, Fehler, Abgebrochen }

    /// <summary>
    /// Was gerechnet wird. Alle drei kann XL-Turbo (Modell-Tabelle von ACE-Step 1.5);
    /// `Cover` und `Abschnitt` brauchen ein Ausgangslied und übernehmen dessen Länge.
    /// </summary>
    public enum Aufgabe
    {
        /// <summary>Neues Lied aus Beschreibung und Liedtext (text2music).</summary>
        Neu,
        /// <summary>Neues Lied im Stil eines hochgeladenen (text2music + reference_audio).</summary>
        Stilvorlage,
        /// <summary>Hochgeladenes Lied neu einspielen: Melodie bleibt, Stil neu (cover).</summary>
        Cover,
        /// <summary>Nur einen Bereich des hochgeladenen Liedes neu erzeugen (repaint).</summary>
        Abschnitt
    }

    /// <summary>Ein fertiges Stück zum Anhören und Herunterladen.</summary>
    public sealed record Stueck(string Name, string Pfad, long Bytes, string Dateiname);

    public sealed class Auftrag
    {
        public required string Kennung { get; init; }
        public required string Benutzer { get; init; }
        public required string Ordner { get; init; }
        public required MusikModelle.Modell Modell { get; init; }
        public required string Beschreibung { get; init; }
        public required string Text { get; init; }
        public required string Format { get; init; }
        public required string Sprache { get; init; }
        public double Dauer { get; init; }

        /// <summary>Welche der vier Aufgaben; bei den letzten drei liegt ein Lied dabei.</summary>
        public Aufgabe Art { get; init; } = Aufgabe.Neu;
        /// <summary>Die hochgeladene Datei im Auftragsordner (nie ein Name des Nutzers).</summary>
        public string? Quelle { get; init; }
        /// <summary>Wie die Datei beim Nutzer hieß – nur zur Anzeige.</summary>
        public string QuelleName { get; init; } = "";
        /// <summary>Anfang und Ende des neu zu erzeugenden Bereichs (nur bei Abschnitt).</summary>
        public double Von { get; init; }
        public double Bis { get; init; } = -1;
        public int Schritte { get; init; }
        public int Startwert { get; init; }
        public bool Zufaellig { get; init; }
        /// <summary>Geschätzte Rechenzeit in Sekunden, aus den gemessenen Faktoren.</summary>
        public double Schaetzung { get; init; }
        public DateTime Erstellt { get; } = DateTime.UtcNow;
        public DateTime? Begonnen { get; set; }

        public volatile Stand Status = Stand.Wartet;
        public volatile string Schritt = "Wartet in der Schlange …";
        /// <summary>0–100, oder -1 solange sich der Fortschritt nicht beziffern lässt.</summary>
        public volatile int Prozent = -1;
        public volatile string Fehler = "";
        public List<Stueck> Stuecke { get; } = [];
        internal CancellationTokenSource Abbruch { get; } = new();

        /// <summary>Kurzer Name für den Verlauf: die Beschreibung, aber nicht endlos lang.</summary>
        public string Titel => Beschreibung.Length <= 48 ? Beschreibung : Beschreibung[..47] + "…";
    }

    // ---- Einstellungen (appsettings: Abschnitt "Musik") -------------------------------------

    private readonly string _skript, _datenOrdner, _arbeitOrdner;
    private readonly int _zeitgrenzeMinuten, _hoechstProTag;
    public double HoechstSekunden { get; }
    /// <summary>Höchstgröße einer hochgeladenen Datei.</summary>
    public long HoechstBytes { get; }
    public TimeSpan Aufbewahren { get; }

    private readonly ConcurrentDictionary<string, Auftrag> _auftraege = new();
    private readonly ConcurrentDictionary<string, (DateTime Fenster, int Anzahl)> _proTag = new();
    private readonly SemaphoreSlim _einerNachDemAnderen = new(1, 1);
    private readonly ILogger<MusikAuftraege> _protokoll;

    private readonly Boerse.KiTraining _training;

    public MusikAuftraege(IConfiguration einstellungen, ILogger<MusikAuftraege> protokoll, Boerse.KiTraining training)
    {
        _training = training;
        _protokoll = protokoll;
        var heim = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var basis = Path.Combine(heim, ".local", "share", "blueprinthub");
        var abschnitt = einstellungen.GetSection("Musik");

        _skript = abschnitt["Skript"] ?? SkriptSuchen(heim);
        _datenOrdner = abschnitt["Daten"] ?? Path.Combine(basis, "acestep");
        _arbeitOrdner = abschnitt["Arbeit"] ?? Path.Combine(basis, "musik-arbeit");
        // 45 Minuten sind die harte Notbremse. Die eigentliche Grenze je Auftrag kommt aus der
        // Schätzung (siehe RechnenAsync) – das ist die Lehre aus der Spurtrennung, wo ein Lauf
        // erst nach 45 Minuten an einer festen Grenze starb.
        _zeitgrenzeMinuten = abschnitt.GetValue("ZeitgrenzeMinuten", 45);
        _hoechstProTag = abschnitt.GetValue("ProTag", 12);
        HoechstSekunden = abschnitt.GetValue("HoechstMinuten", 5.0) * 60;
        // Hochgeladene Lieder (Reiter „Lied umbauen“): ACE-Step kann bis 600 s, die
        // Zeitgrenze deckelt es ohnehin. 50 MB reichen für ein MP3 von einer halben Stunde.
        HoechstBytes = abschnitt.GetValue("HoechstMb", 50) * 1024L * 1024L;
        Aufbewahren = TimeSpan.FromHours(abschnitt.GetValue("AufbewahrenStunden", 6.0));
    }

    /// <summary>
    /// Wo musiklauf.sh liegt. Zuerst im Ordner der laufenden Anwendung (dann arbeitet der
    /// Entwicklungszweig mit seinem eigenen Skript), sonst in der Produktion. Gibt es beides
    /// nicht, bleibt der Produktionspfad stehen – dann sagt WasFehlt, was fehlt.
    /// </summary>
    private static string SkriptSuchen(string heim)
    {
        var produktion = Path.Combine(heim, "KI-Ordner", "Karteikarten App",
            "deploy", "acestep", "musiklauf.sh");
        var ordner = AppContext.BaseDirectory;
        for (var tiefe = 0; tiefe < 6 && ordner.Length > 1; tiefe++)
        {
            var versuch = Path.Combine(ordner, "deploy", "acestep", "musiklauf.sh");
            if (File.Exists(versuch))
                return versuch;
            ordner = Path.GetDirectoryName(ordner.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            if (ordner.Length == 0)
                break;
        }
        return produktion;
    }

    /// <summary>true, wenn die Musikerzeugung auf diesem Server eingerichtet ist.</summary>
    public bool Verfuegbar => File.Exists(_skript)
        && Directory.Exists(Path.Combine(_datenOrdner, "checkpoints", "acestep-v15-xl-turbo"));

    /// <summary>Was fehlt (für den Hinweis an den Betreiber).</summary>
    public string WasFehlt => !File.Exists(_skript) ? "deploy/acestep/musiklauf.sh"
        : !Directory.Exists(Path.Combine(_datenOrdner, "checkpoints", "acestep-v15-xl-turbo"))
            ? "Modelldateien (deploy/acestep/einrichten.sh)"
            : "";

    public string ArbeitOrdner => _arbeitOrdner;
    public int ZeitgrenzeMinuten => _zeitgrenzeMinuten;

    // ---- Aufträge ---------------------------------------------------------------------------

    /// <summary>Für das Master-Cockpit, ohne Titel und Dateinamen.</summary>
    internal IEnumerable<CockpitZeile> Cockpit() => _auftraege.Values.Where(a => a.Status is Stand.Laeuft or Stand.Wartet).OrderBy(a => a.Erstellt)
        .Select(a => new CockpitZeile("🎼", (a.Art == Aufgabe.Neu ? "Musik erzeugen" : "Lied umbauen"), a.Benutzer, a.Schritt, a.Prozent, CockpitZeile.Unix(a.Begonnen ?? a.Erstellt), a.Status == Stand.Laeuft ? "laeuft" : "wartet"));

    /// <summary>Der Auftrag gehört nur seinem Konto; für alle anderen gibt es ihn nicht.</summary>
    public Auftrag? Holen(string? kennung, string benutzer)
        => kennung is not null && _auftraege.TryGetValue(kennung, out var a) && a.Benutzer == benutzer ? a : null;

    /// <summary>
    /// Der neueste Auftrag eines Kontos, damit die Seite nach dem Neuladen weitermacht.
    /// Mit <paramref name="arten"/> nur die Aufgaben eines Reiters – „Musik erzeugen“ und
    /// „Lied umbauen“ teilen sich den Dienst, sollen aber getrennte Verläufe zeigen.
    /// </summary>
    public Auftrag? Neuester(string? benutzer, params Aufgabe[] arten)
        => benutzer is null ? null
            : _auftraege.Values.Where(a => a.Benutzer == benutzer && Passt(a, arten))
                .MaxBy(a => a.Erstellt);

    /// <summary>Alle noch vorhandenen Aufträge eines Kontos, der neueste zuerst (der Verlauf).</summary>
    public IReadOnlyList<Auftrag> Verlauf(string? benutzer, params Aufgabe[] arten)
        => benutzer is null
            ? []
            : _auftraege.Values.Where(a => a.Benutzer == benutzer && Passt(a, arten))
                .OrderByDescending(a => a.Erstellt).ToList();

    private static bool Passt(Auftrag auftrag, Aufgabe[] arten)
        => arten.Length == 0 || arten.Contains(auftrag.Art);

    /// <summary>true, solange für das Konto gerechnet oder gewartet wird.</summary>
    public bool Offen(string? benutzer)
        => benutzer is not null && _auftraege.Values.Any(a =>
            a.Benutzer == benutzer && a.Status is Stand.Wartet or Stand.Laeuft);

    /// <summary>Der gerade rechnende Auftrag – für die Anzeige „was macht die Grafikkarte“.</summary>
    public Auftrag? Laufend
        => _auftraege.Values.FirstOrDefault(a => a.Status == Stand.Laeuft);

    /// <summary>Wie viele Aufträge vor diesem noch warten (0 = er ist als Nächstes dran).</summary>
    public int Warteplatz(Auftrag auftrag)
        => _auftraege.Values.Count(a => a.Status is Stand.Wartet or Stand.Laeuft && a.Erstellt < auftrag.Erstellt);

    /// <summary>
    /// Konten ohne Tagesgrenze: die beiden Konten des Betreibers. Alle anderen bleiben bei
    /// <c>Musik:ProTag</c>. Die Warteschlange bleibt auch für sie eine – es gibt nur eine Karte.
    /// </summary>
    private static readonly string[] OhneTagesgrenze = ["ADM", "test"];

    public static bool KontoOhneTagesgrenze(string? benutzer)
        => benutzer is not null
           && OhneTagesgrenze.Contains(benutzer, StringComparer.OrdinalIgnoreCase);

    public bool TagesgrenzeErreicht(string benutzer)
    {
        if (KontoOhneTagesgrenze(benutzer))
            return false;
        var (fenster, anzahl) = _proTag.GetValueOrDefault(benutzer, (DateTime.UtcNow, 0));
        return DateTime.UtcNow - fenster < TimeSpan.FromDays(1) && anzahl >= _hoechstProTag;
    }

    /// <summary>Wie viele Lieder das Konto heute noch erzeugen darf (0, wenn die Tagesgrenze steht).</summary>
    public int FreiHeute(string benutzer)
    {
        if (KontoOhneTagesgrenze(benutzer))
            return int.MaxValue;
        var (fenster, anzahl) = _proTag.GetValueOrDefault(benutzer, (DateTime.UtcNow, 0));
        var verbraucht = DateTime.UtcNow - fenster < TimeSpan.FromDays(1) ? anzahl : 0;
        return Math.Max(0, _hoechstProTag - verbraucht);
    }

    /// <summary>
    /// Höchstens so viele Lieder nacheinander in einem Auftrag („Musik erzeugen“ und
    /// „Lied umbauen“). Die Tagesgrenze (<c>Musik:ProTag</c>) deckelt es zusätzlich.
    /// </summary>
    public const int HoechstReihe = 10;

    /// <summary>
    /// Wie viele Aufträge eines Kontos auf diesem Reiter noch warten oder rechnen. Die Seite
    /// zeigt damit „noch 2 in der Schlange“, wenn mehrere Lieder aus einer Vorlage laufen.
    /// </summary>
    public int OffeneAnzahl(string? benutzer, params Aufgabe[] arten)
        => benutzer is null ? 0
            : _auftraege.Values.Count(a => a.Benutzer == benutzer && Passt(a, arten)
                && a.Status is Stand.Wartet or Stand.Laeuft);

    /// <summary>
    /// Der älteste noch offene Auftrag eines Kontos auf diesem Reiter. Ist ein Lied fertig,
    /// hängt sich die Seite damit an das nächste der Reihe, ohne selbst mitzuzählen.
    /// </summary>
    public Auftrag? AeltesterOffener(string? benutzer, params Aufgabe[] arten)
        => benutzer is null ? null
            : _auftraege.Values.Where(a => a.Benutzer == benutzer && Passt(a, arten)
                    && a.Status is Stand.Wartet or Stand.Laeuft)
                .MinBy(a => a.Erstellt);

    /// <summary>
    /// Ein leerer Auftragsordner. Wird vom Reiter „Lied umbauen“ gebraucht: dort muss die
    /// hochgeladene Datei schon geprüft im Ordner liegen, bevor der Auftrag entsteht.
    /// </summary>
    public string NeuerOrdner()
    {
        var ordner = Path.Combine(_arbeitOrdner,
            Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)));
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
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return double.MaxValue;
        }
    }

    /// <summary>Legt einen Auftrag an und stellt ihn in die Schlange.</summary>
    public Auftrag Starten(string benutzer, MusikModelle.Modell modell, string beschreibung, string text,
        double dauer, int schritte, int startwert, bool zufaellig, string format, string sprache)
        => Anlegen(new Auftrag
        {
            Kennung = "",
            Benutzer = benutzer,
            Ordner = "",
            Modell = modell,
            Beschreibung = beschreibung,
            Text = text,
            Format = format,
            Sprache = sprache,
            Dauer = dauer,
            Schritte = schritte,
            Startwert = startwert,
            Zufaellig = zufaellig
        });

    /// <summary>
    /// Ein Auftrag mit hochgeladenem Lied: Coverversion, Abschnitt oder Stilvorlage.
    /// Der Ordner kommt aus <see cref="NeuerOrdner"/>, die geprüfte Datei liegt schon darin.
    /// </summary>
    public Auftrag StartenMitLied(string benutzer, string ordner, string quelle, Aufgabe art,
        string anzeigename, double quelleSekunden, MusikModelle.Modell modell, string beschreibung,
        string text, int schritte, int startwert, bool zufaellig, string format, string sprache,
        double von, double bis, double dauer)
        => Anlegen(new Auftrag
        {
            Kennung = "",
            Benutzer = benutzer,
            Ordner = ordner,
            Art = art,
            Quelle = quelle,
            QuelleName = anzeigename,
            Modell = modell,
            Beschreibung = beschreibung,
            Text = text,
            Format = format,
            Sprache = sprache,
            // Bei Cover und Abschnitt gibt das Ausgangslied die Länge vor; bei der Stilvorlage
            // entsteht ein neues Lied mit eigener Länge.
            Dauer = art is Aufgabe.Cover or Aufgabe.Abschnitt ? quelleSekunden : dauer,
            Schritte = schritte,
            Startwert = startwert,
            Zufaellig = zufaellig,
            Von = von,
            Bis = bis
        });

    private Auftrag Anlegen(Auftrag vorlage)
    {
        var kennung = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var ordner = vorlage.Ordner.Length > 0 ? vorlage.Ordner : Path.Combine(_arbeitOrdner, kennung);
        Directory.CreateDirectory(ordner);
        var benutzer = vorlage.Benutzer;
        var auftrag = new Auftrag
        {
            Kennung = kennung,
            Benutzer = benutzer,
            Ordner = ordner,
            Art = vorlage.Art,
            Quelle = vorlage.Quelle,
            QuelleName = vorlage.QuelleName,
            Modell = vorlage.Modell,
            Beschreibung = vorlage.Beschreibung,
            Text = vorlage.Text,
            Format = vorlage.Format,
            Sprache = vorlage.Sprache,
            Dauer = vorlage.Dauer,
            Schritte = vorlage.Schritte,
            Startwert = vorlage.Startwert,
            Zufaellig = vorlage.Zufaellig,
            Von = vorlage.Von,
            Bis = vorlage.Bis,
            Schaetzung = MusikModelle.SchaetzungSekunden(vorlage.Dauer, vorlage.Schritte,
                mitTextmodell: vorlage.Art is Aufgabe.Neu or Aufgabe.Stilvorlage)
        };
        _auftraege[kennung] = auftrag;

        _proTag.AddOrUpdate(benutzer, (DateTime.UtcNow, 1),
            (_, alt) => DateTime.UtcNow - alt.Fenster < TimeSpan.FromDays(1)
                ? (alt.Fenster, alt.Anzahl + 1)
                : (DateTime.UtcNow, 1));

        _ = Task.Run(() => ArbeitenAsync(auftrag));
        return auftrag;
    }

    /// <summary>
    /// Bricht alle noch offenen Aufträge eines Kontos auf einem Reiter ab – für „ganze Reihe
    /// abbrechen“. Gibt zurück, wie viele es waren.
    /// </summary>
    public int AlleAbbrechen(string benutzer, params Aufgabe[] arten)
    {
        var anzahl = 0;
        foreach (var auftrag in _auftraege.Values.Where(a => a.Benutzer == benutzer && Passt(a, arten)
                     && a.Status is Stand.Wartet or Stand.Laeuft))
        {
            auftrag.Abbruch.Cancel();
            anzahl++;
        }
        return anzahl;
    }

    /// <summary>Bricht einen Auftrag ab; der laufende Container wird beendet.</summary>
    public bool Abbrechen(string? kennung, string benutzer)
    {
        var auftrag = Holen(kennung, benutzer);
        if (auftrag is null || auftrag.Status is not (Stand.Wartet or Stand.Laeuft))
            return false;
        auftrag.Abbruch.Cancel();
        return true;
    }

    // ---- Die eigentliche Arbeit --------------------------------------------------------------

    private async Task ArbeitenAsync(Auftrag auftrag)
    {
        try
        {
            auftrag.Schritt = Warteplatz(auftrag) > 0 ? "Wartet in der Schlange …" : "Gleich geht es los …";
            await _einerNachDemAnderen.WaitAsync(auftrag.Abbruch.Token);
        }
        catch (OperationCanceledException)
        {
            Beenden(auftrag, Stand.Abgebrochen, "Abgebrochen.");
            return;
        }

        IDisposable? sperre = null, platz = null;
        try
        {
            // Die Sperre des Modellwechsels: solange wir sie halten, wechselt die Website das
            // Sprachmodell nicht. Das Entladen selbst macht musiklauf.sh.
            auftrag.Status = Stand.Laeuft;
            auftrag.Begonnen = DateTime.UtcNow;
            auftrag.Schritt = "Grafikkarte wird übernommen …";
            // Rechnet gerade das Live KI Training, sichert es und macht Platz. Danach geht es dort von selbst weiter.
            platz = await _training.PlatzMachenAsync(auftrag.Abbruch.Token);
            sperre = await ModellBetrieb.FreigabeAsync(auftrag.Abbruch.Token);
            await RechnenAsync(auftrag);
        }
        catch (OperationCanceledException)
        {
            Beenden(auftrag, Stand.Abgebrochen, "Abgebrochen.");
        }
        catch (ModellwechselException fehler)
        {
            Beenden(auftrag, Stand.Fehler, fehler.Message);
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Musikerzeugung fehlgeschlagen (Modell {Modell}).", auftrag.Modell.Slug);
            Beenden(auftrag, Stand.Fehler, "Die Erzeugung ist fehlgeschlagen. Bitte später noch einmal versuchen.");
        }
        finally
        {
            sperre?.Dispose();
            platz?.Dispose();
            _einerNachDemAnderen.Release();
        }
    }

    private async Task RechnenAsync(Auftrag auftrag)
    {
        // Die Namen sind die von deploy/acestep/erzeugen.py. „stilvorlage“ ist dieselbe
        // Datei wie „quelle“, nur in der anderen Rolle: ACE-Step nimmt sie dann als
        // Stilvorbild für ein neues Lied statt als Vorlage zum Neueinspielen.
        var quelle = auftrag.Quelle is null ? null : Path.GetFileName(auftrag.Quelle);
        var plan = new
        {
            aufgabe = auftrag.Art switch
            {
                Aufgabe.Cover => "cover",
                Aufgabe.Abschnitt => "abschnitt",
                _ => "neu"
            },
            quelle = auftrag.Art is Aufgabe.Cover or Aufgabe.Abschnitt ? quelle : null,
            stilvorlage = auftrag.Art == Aufgabe.Stilvorlage ? quelle : null,
            // „stilstaerke“ steht hier nicht mehr: ACE-Step setzt die Stärke bei dieser
            // Aufgabe selbst auf 1,0 zurück. erzeugen.py nimmt ohne die Angabe seine
            // eigene Vorgabe, das Ergebnis ist dasselbe.
            von = auftrag.Von,
            bis = auftrag.Bis,
            modell = auftrag.Modell.Slug,
            beschreibung = auftrag.Beschreibung,
            text = auftrag.Text,
            dauer = auftrag.Dauer,
            schritte = auftrag.Schritte,
            startwert = auftrag.Startwert,
            zufaellig = auftrag.Zufaellig,
            format = auftrag.Format,
            sprache = auftrag.Sprache,
            denken = false
        };
        await File.WriteAllTextAsync(Path.Combine(auftrag.Ordner, "auftrag.json"),
            JsonSerializer.Serialize(plan), auftrag.Abbruch.Token);

        var start = new ProcessStartInfo("/bin/bash")
        {
            WorkingDirectory = auftrag.Ordner,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(_skript);
        start.ArgumentList.Add(auftrag.Ordner);
        start.Environment["PATH"] = "/usr/bin:/bin:/usr/local/bin";
        start.Environment["HOME"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        start.Environment["BLUEPRINTHUB_ACESTEP_DATEN"] = _datenOrdner;

        using var vorgang = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!vorgang.Start())
            throw new InvalidOperationException("Der Musiklauf ließ sich nicht starten.");

        // Zeitgrenze aus der Schätzung, höchstens die harte Notbremse. So stirbt ein Lauf nicht
        // an einer Grenze, die mit seiner Länge nichts zu tun hat. Der Faktor ist fünffach,
        // weil erzeugen.py ein Ergebnis, das nur Brummen ist, bis zu viermal neu rechnet
        // (sporadischer Fehler auf dieser Karte, siehe deploy/acestep/erzeugen.py). Ein Versuch
        // braucht gemessen etwa 0,85 der Schätzung, vier passen also hinein.
        var grenze = TimeSpan.FromSeconds(Math.Clamp(auftrag.Schaetzung * 5.0, 480, _zeitgrenzeMinuten * 60.0));
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(auftrag.Abbruch.Token);
        frist.CancelAfter(grenze);

        var mitlesen = Task.WhenAll(
            MitlesenAsync(vorgang.StandardOutput, auftrag, frist.Token),
            MitlesenAsync(vorgang.StandardError, auftrag, frist.Token));

        try
        {
            await vorgang.WaitForExitAsync(frist.Token);
            await mitlesen;
        }
        catch (OperationCanceledException)
        {
            // Wichtig: der Container muss weg, sonst behält er die Grafikkarte. Das Skript
            // holt das Sprachmodell über seinen trap selbst zurück.
            try { vorgang.Kill(entireProcessTree: true); } catch { /* schon beendet */ }
            if (auftrag.Abbruch.IsCancellationRequested) throw;
            Beenden(auftrag, Stand.Fehler,
                $"Die Erzeugung hat länger als {grenze.TotalMinutes:0} Minuten gebraucht und wurde beendet.");
            return;
        }

        if (vorgang.ExitCode != 0)
        {
            _protokoll.LogWarning("musiklauf.sh endete mit Code {Code} (Modell {Modell}).",
                vorgang.ExitCode, auftrag.Modell.Slug);
            Beenden(auftrag, Stand.Fehler, MeldungAusErgebnis(auftrag)
                ?? "Die Erzeugung ist fehlgeschlagen – das Modell konnte den Auftrag nicht ausführen.");
            return;
        }

        auftrag.Schritt = "Datei wird bereitgelegt …";
        auftrag.Prozent = 100;
        StueckeEinsammeln(auftrag);
        if (auftrag.Stuecke.Count == 0)
        {
            Beenden(auftrag, Stand.Fehler, "Der Lauf ist durchgelaufen, hat aber keine Datei geliefert.");
            return;
        }

        auftrag.Schritt = "Fertig.";
        auftrag.Status = Stand.Fertig;
    }

    /// <summary>
    /// Was erzeugen.py in <c>ergebnis.json</c> als Meldung für den Nutzer hinterlassen hat
    /// (zum Beispiel: dreimal kam nur Brummen heraus). Nur reiner Text, höchstens 200 Zeichen;
    /// gibt es keine, bleibt die allgemeine Fehlermeldung stehen.
    /// </summary>
    private string? MeldungAusErgebnis(Auftrag auftrag)
    {
        try
        {
            var pfad = Path.Combine(auftrag.Ordner, "ergebnis.json");
            if (!File.Exists(pfad))
                return null;
            using var datei = JsonDocument.Parse(File.ReadAllText(pfad));
            if (datei.RootElement.ValueKind != JsonValueKind.Object
                || !datei.RootElement.TryGetProperty("meldung", out var meldung)
                || meldung.ValueKind != JsonValueKind.String)
                return null;
            var text = (meldung.GetString() ?? "").Trim();
            text = new string(text.Where(c => !char.IsControl(c)).ToArray());
            return text.Length switch { 0 => null, <= 200 => text, _ => text[..200] };
        }
        catch (Exception fehler) when (fehler is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^@FORTSCHRITT\s+(\d{1,3})\s+(.*)$")]
    private static partial Regex Fortschritt();

    /// <summary>
    /// Liest die Ausgabe des Laufs mit. Nur die eigenen „@FORTSCHRITT“-Zeilen zählen; alles
    /// andere ist Protokoll von ACE-Step und geht niemanden auf der Seite etwas an.
    /// </summary>
    private static async Task MitlesenAsync(StreamReader quelle, Auftrag auftrag, CancellationToken abbruch)
    {
        while (await quelle.ReadLineAsync(abbruch) is { } zeile)
        {
            var treffer = Fortschritt().Match(zeile.Trim());
            if (!treffer.Success)
                continue;
            if (int.TryParse(treffer.Groups[1].Value, out var prozent))
                auftrag.Prozent = Math.Clamp(prozent, 0, 100);
            var text = treffer.Groups[2].Value.Trim();
            if (text.Length > 0)
                auftrag.Schritt = text.Length <= 80 ? text : text[..79] + "…";
        }
    }

    private void StueckeEinsammeln(Auftrag auftrag)
    {
        var ausgabe = Path.Combine(auftrag.Ordner, "ausgabe");
        if (!Directory.Exists(ausgabe))
            return;
        var nr = 0;
        foreach (var pfad in Directory.EnumerateFiles(ausgabe).OrderBy(p => p, StringComparer.Ordinal))
        {
            var endung = Path.GetExtension(pfad).TrimStart('.').ToLowerInvariant();
            if (endung is not ("mp3" or "flac" or "wav"))
                continue;
            nr++;
            var info = new FileInfo(pfad);
            // Der Name zum Herunterladen kommt aus der Beschreibung, nicht aus dem Zufallsnamen
            // von ACE-Step: „ruhiger-synthwave-1.mp3“ ist nützlicher als eine UUID.
            var stamm = Sauber(auftrag.Beschreibung);
            auftrag.Stuecke.Add(new Stueck(
                nr == 1 ? "Lied" : $"Lied {nr}", pfad, info.Length,
                $"{stamm}-{nr}.{endung}"));
        }
    }

    /// <summary>Macht aus einer Beschreibung einen harmlosen Dateinamen.</summary>
    private static string Sauber(string text)
    {
        var zeichen = text.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var name = new string(zeichen);
        while (name.Contains("--"))
            name = name.Replace("--", "-");
        name = name.Trim('-');
        if (name.Length > 40)
            name = name[..40].Trim('-');
        return name.Length == 0 ? "lied" : name;
    }

    private static void Beenden(Auftrag auftrag, Stand stand, string text)
    {
        auftrag.Status = stand;
        auftrag.Schritt = text;
        if (stand is Stand.Fehler or Stand.Abgebrochen)
            auftrag.Fehler = text;
    }

    /// <summary>Räumt alte Aufträge samt ihren Dateien weg (vom Aufräumer unten gerufen).</summary>
    internal void Aufraeumen()
    {
        foreach (var (kennung, auftrag) in _auftraege)
        {
            if (auftrag.Status is Stand.Wartet or Stand.Laeuft
                || DateTime.UtcNow - auftrag.Erstellt < Aufbewahren)
                continue;
            _auftraege.TryRemove(kennung, out _);
            try { Directory.Delete(auftrag.Ordner, recursive: true); }
            catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose() => _einerNachDemAnderen.Dispose();
}

/// <summary>
/// Leert den Arbeitsordner beim Start und wirft danach regelmäßig die abgelaufenen Aufträge weg.
/// Aufträge leben nur im Arbeitsspeicher; nach einem Neustart der Website gibt es sie nicht mehr,
/// darum dürfen auch ihre Dateien weg.
/// </summary>
public sealed class MusikAufraeumer(MusikAuftraege auftraege, ILogger<MusikAufraeumer> protokoll) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken abbruch)
    {
        try
        {
            if (Directory.Exists(auftraege.ArbeitOrdner))
                Directory.Delete(auftraege.ArbeitOrdner, recursive: true);
            Directory.CreateDirectory(auftraege.ArbeitOrdner);
        }
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException)
        {
            protokoll.LogWarning(fehler, "Der Arbeitsordner der Musikerzeugung ließ sich nicht leeren.");
        }

        while (!abbruch.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(15), abbruch); }
            catch (OperationCanceledException) { return; }
            auftraege.Aufraeumen();
        }
    }
}
