using System.Collections.Concurrent;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Wo ein laufendes Training gerade steht – damit die Seite einen Fortschrittsbalken zeigen kann.
///
/// <para>Die Trainings sind eine einzige lange Anfrage: Der Browser schickt sie los und wartet,
/// bis alles gerechnet ist. Seit die Automatik 47 Takte durchprobiert, kann das lange dauern, und
/// ein Balken, der nur hin- und herläuft, sagt nichts. Deshalb legt die Rechnung hier ihren Stand
/// ab, und die Seite fragt ihn nebenher ab.</para>
///
/// <para>Je Nutzer ein Stand, dazu je Tiefentraining einer (BoersenTief.Schluessel). Mehr braucht es nicht: Wer zwei Trainings gleichzeitig startet,
/// überschreibt sich selbst – das ist kein Schaden, nur ein springender Balken. Die Stände liegen
/// im Arbeitsspeicher und sind nach einem Neustart weg; auch das ist richtig so, denn eine
/// Rechnung überlebt den Neustart ohnehin nicht.</para>
/// </summary>
internal static class BoersenFortschritt
{
    private sealed class Stand
    {
        public int Schritt;
        public int Gesamt;
        public string Was = "";
        public string Abschnitt = "";
        public long Beginn;
        /// <summary>Wann zuletzt etwas gemeldet wurde.</summary>
        public long Zuletzt;
        /// <summary>Dieser Abschnitt füllt den Balken von <see cref="Ab"/> bis <see cref="Bis"/> Prozent.</summary>
        public double Ab, Bis = 100;
        /// <summary>Mit Nachschärfen: Es braucht fast die ganze Zeit und bekommt deshalb fast den ganzen Balken.</summary>
        public bool Schaerft, Geschaerft;
        public bool Laeuft;
        /// <summary>Wie weit der laufende Schritt schon ist (0 bis 1) und seit wann er läuft.</summary>
        public double Teil;
        public long TeilSeit;
        /// <summary>Beim Tiefentraining der fertige Stand aus dem Rechenprogramm.</summary>
        public System.Text.Json.Nodes.JsonNode? Fremd;
    }

    private static readonly ConcurrentDictionary<string, Stand> Staende = new();

    /// <summary>
    /// Wer auf „Zum Ende kommen“ gedrückt hat. Nicht im Stand selbst: Die Automatik legt für jeden Abschnitt einen neuen an, der Wunsch gilt aber
    /// für die ganze Rechnung.
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> Enden = new();

    /// <summary>Die Suche soll aufhören und das Beste auswerten, was sie hat. false, wenn gerade nichts läuft.</summary>
    public static bool Beenden(string nutzer) => Staende.ContainsKey(nutzer) && (Enden[nutzer] = true);
    public static bool SollEnden(string? nutzer) => !string.IsNullOrEmpty(nutzer) && Enden.ContainsKey(nutzer);

    /// <summary>Ein Stand, der länger als das nicht angefasst wurde, gilt als verwaist.</summary>
    private const int TotSekunden = 7200;

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>
    /// Beginnt eine Rechnung mit so vielen Schritten. <paramref name="was"/> ist der Text für den
    /// ERSTEN Schritt – also das, was gerade anläuft, nicht der Name des Ganzen.
    ///
    /// <para>Dass es den gibt, hat einen Grund: Vorher stand hier <c>Was = abschnitt</c>, und der
    /// Balken zeigte „Kauftraining: Kauftraining“ bei 0 Prozent, solange die Kurse geholt
    /// wurden – und das dauert. Ein Balken, der minutenlang auf null steht und sich selbst
    /// wiederholt, sieht aus wie ein Totraum, und genau so wurde er auch gemeldet.</para>
    /// </summary>
    /// <param name="bis">Kommt danach noch ein Abschnitt, endet dieser bei so viel Prozent; der nächste macht dort weiter.</param>
    /// <param name="schaerft">Dieser Abschnitt schärft nach.</param>
    public static void Starten(string? nutzer, int gesamt, string abschnitt, string? was = null, double bis = 100, bool schaerft = false)
    {
        if (string.IsNullOrEmpty(nutzer)) return;
        var ab = Staende.TryGetValue(nutzer, out var alt) && alt.Bis < 100 ? alt.Bis : 0;
        Staende[nutzer] = new Stand
        {
            Ab = ab, Bis = bis, Schaerft = schaerft, Zuletzt = Jetzt,
            Schritt = 0, Gesamt = Math.Max(1, gesamt), Abschnitt = abschnitt,
            Was = string.IsNullOrWhiteSpace(was) ? abschnitt : was, Beginn = Jetzt, Laeuft = true,
        };
    }

    /// <summary>Ein Schritt ist fertig. <paramref name="was"/> beschreibt, was gerade dran ist.</summary>
    public static void Schritt(string? nutzer, string was)
    {
        if (string.IsNullOrEmpty(nutzer) || !Staende.TryGetValue(nutzer, out var st)) return;
        Interlocked.Increment(ref st.Schritt);
        if (st.Schaerft && st.Teil > 0) st.Geschaerft = true;
        st.Teil = 0;
        st.Zuletzt = Jetzt;
        st.Was = was;
    }

    /// <summary>Wie weit der laufende Schritt ist (0 bis 1) – für das Nachschärfen, das den längsten Teil ausmacht.</summary>
    public static void Teil(string? nutzer, double anteil, string was)
    {
        if (string.IsNullOrEmpty(nutzer) || !Staende.TryGetValue(nutzer, out var st)) return;
        if (st.Teil <= 0) st.TeilSeit = Jetzt;
        st.Was = was;
        st.Teil = Math.Clamp(anteil, 1e-6, 1);
        st.Zuletzt = Jetzt;
    }

    /// <summary>
    /// Ein neuer Abschnitt mit eigener Schrittzahl – der Balken fängt dafür von vorn an.
    ///
    /// <para>Gibt es noch gar keinen Stand, wird hier einer angelegt, statt stillschweigend
    /// nichts zu tun. Vorher stieg diese Methode in dem Fall einfach aus – und weil die Automatik
    /// ohne Takt-Suche nie <see cref="Starten"/> aufrief, hatte sie dadurch über den GANZEN Lauf
    /// keinen Fortschritt, nicht bloß am Anfang. Lieber ein Balken, der bei „Raster rechnen“
    /// beginnt, als gar keiner.</para>
    /// </summary>
    public static void Abschnitt(string? nutzer, int gesamt, string abschnitt, double bis = 100)
    {
        if (string.IsNullOrEmpty(nutzer)) return;
        if (!Staende.TryGetValue(nutzer, out var st))
        {
            Staende[nutzer] = new Stand { Gesamt = Math.Max(1, gesamt), Abschnitt = abschnitt, Was = abschnitt, Beginn = Jetzt, Zuletzt = Jetzt, Laeuft = true, Bis = bis };
            return;
        }
        if (st.Bis < 100) st.Ab = st.Bis;
        st.Bis = bis;
        st.Schritt = 0;
        st.Teil = 0;
        st.Zuletzt = Jetzt;
        st.Gesamt = Math.Max(1, gesamt);
        st.Abschnitt = abschnitt;
        st.Was = abschnitt;
    }

    /// <summary>Die Rechnung ist durch (oder abgebrochen).</summary>
    public static void Fertig(string? nutzer)
    {
        if (string.IsNullOrEmpty(nutzer)) return;
        Staende.TryRemove(nutzer, out _);
        Enden.TryRemove(nutzer, out _);
    }

    /// <summary>Den Stand aus dem Rechenprogramm des Tiefentrainings weiterreichen (BoersenTief).</summary>
    public static void Uebernehmen(string nutzer, System.Text.Json.Nodes.JsonNode? stand)
    {
        if (Staende.TryGetValue(nutzer, out var st)) (st.Fremd, st.Zuletzt) = (stand, Jetzt);
    }

    /// <summary>Für das Master-Cockpit: einzelne Trainings. Marathon, Massentest und Live melden sich selbst, ihre Balken beginnen mit deren Namen.</summary>
    internal static IEnumerable<CockpitZeile> Cockpit()
    {
        foreach (var schluessel in Staende.Keys)
        {
            var teile = schluessel.Split('|');
            if (teile.Length > 1 && teile[1] != "tief" || Lesen(schluessel) is not { } roh) continue;
            var st = System.Text.Json.JsonSerializer.SerializeToNode(roh, System.Text.Json.JsonSerializerOptions.Web);
            if (st is null) continue;
            var (abschnitt, sekunden) = ((string?)st["abschnitt"] ?? "", (long?)st["sekunden"]);
            yield return new("🎯", "Training im Börsenspiel", teile[0], $"{abschnitt}: {(string?)st["was"]}", (double?)st["prozent"] ?? -1, sekunden is { } s ? Jetzt - s : 0);
        }
    }

    public static bool Laeuft(string? nutzer) => !string.IsNullOrEmpty(nutzer) && Staende.ContainsKey(nutzer);

    /// <summary>Der Stand für die Seite. null, wenn gerade nichts läuft.</summary>
    public static object? Lesen(string? nutzer)
    {
        if (string.IsNullOrEmpty(nutzer) || !Staende.TryGetValue(nutzer, out var st)) return null;
        var dauer = Jetzt - st.Beginn;
        if (Jetzt - st.Zuletzt > TotSekunden) { Staende.TryRemove(nutzer, out _); return null; }
        if (st.Fremd is { } fremd) return fremd.DeepClone();
        var schritt = Math.Min(st.Schritt, st.Gesamt);
        // Eine Restzeit erst schätzen, wenn genug Schritte da sind – aus einem einzigen Schritt
        // eine Hochrechnung zu bauen, ergäbe eine Zahl, die wild springt und niemandem hilft.
        // Mit Nachschärfen erst dort: Die Schritte davor sind kurz und sagen nichts über die Dauer.
        var rest = !st.Schaerft && st.Ab <= 0 && st.Bis >= 100 && schritt >= 2 && dauer > 0
            ? (int)Math.Round((double)dauer / schritt * (st.Gesamt - schritt))
            : -1;
        double anteil;
        if (!st.Schaerft) anteil = Math.Min(1, (schritt + st.Teil) / st.Gesamt);
        else if (st.Geschaerft) anteil = .99;
        else if (st.Teil > 0)
        {
            anteil = .15 + .84 * st.Teil;
            if (st.Teil > .01) rest = (int)Math.Round((Jetzt - st.TeilSeit) / st.Teil * (1 - st.Teil));
        }
        else anteil = .15 * Math.Min(1, (double)schritt / Math.Max(1, st.Gesamt - 1));
        var prozent = st.Ab + (st.Bis - st.Ab) * anteil;
        return new
        {
            laeuft = st.Laeuft,
            schritt,
            gesamt = st.Gesamt,
            prozent = Math.Round(prozent, 1),
            was = st.Was,
            abschnitt = st.Abschnitt,
            sekunden = dauer,
            restSekunden = rest,
            endet = SollEnden(nutzer),
        };
    }
}
