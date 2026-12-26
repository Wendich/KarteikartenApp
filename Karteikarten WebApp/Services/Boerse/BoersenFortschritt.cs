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
        public bool Laeuft;
        /// <summary>Wie weit der laufende Schritt schon ist (0 bis 1) und seit wann er läuft.</summary>
        public double Teil;
        public long TeilSeit;
        /// <summary>Beim Tiefentraining der fertige Stand aus dem Rechenprogramm.</summary>
        public System.Text.Json.Nodes.JsonNode? Fremd;
    }

    private static readonly ConcurrentDictionary<string, Stand> Staende = new();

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
    public static void Starten(string? nutzer, int gesamt, string abschnitt, string? was = null)
    {
        if (string.IsNullOrEmpty(nutzer)) return;
        Staende[nutzer] = new Stand
        {
            Schritt = 0, Gesamt = Math.Max(1, gesamt), Abschnitt = abschnitt,
            Was = string.IsNullOrWhiteSpace(was) ? abschnitt : was, Beginn = Jetzt, Laeuft = true,
        };
    }

    /// <summary>Ein Schritt ist fertig. <paramref name="was"/> beschreibt, was gerade dran ist.</summary>
    public static void Schritt(string? nutzer, string was)
    {
        if (string.IsNullOrEmpty(nutzer) || !Staende.TryGetValue(nutzer, out var st)) return;
        Interlocked.Increment(ref st.Schritt);
        st.Teil = 0;
        st.Was = was;
    }

    /// <summary>Wie weit der laufende Schritt ist (0 bis 1) – für das Nachschärfen, das den längsten Teil ausmacht.</summary>
    public static void Teil(string? nutzer, double anteil, string was)
    {
        if (string.IsNullOrEmpty(nutzer) || !Staende.TryGetValue(nutzer, out var st)) return;
        if (st.Teil <= 0) st.TeilSeit = Jetzt;
        st.Was = was;
        st.Teil = Math.Clamp(anteil, 0, 1);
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
    public static void Abschnitt(string? nutzer, int gesamt, string abschnitt)
    {
        if (string.IsNullOrEmpty(nutzer)) return;
        if (!Staende.TryGetValue(nutzer, out var st))
        {
            Staende[nutzer] = new Stand { Gesamt = Math.Max(1, gesamt), Abschnitt = abschnitt, Was = abschnitt, Beginn = Jetzt, Laeuft = true };
            return;
        }
        st.Schritt = 0;
        st.Teil = 0;
        st.Gesamt = Math.Max(1, gesamt);
        st.Abschnitt = abschnitt;
        st.Was = abschnitt;
    }

    /// <summary>Die Rechnung ist durch (oder abgebrochen).</summary>
    public static void Fertig(string? nutzer)
    {
        if (!string.IsNullOrEmpty(nutzer)) Staende.TryRemove(nutzer, out _);
    }

    /// <summary>Den Stand aus dem Rechenprogramm des Tiefentrainings weiterreichen (BoersenTief).</summary>
    public static void Uebernehmen(string nutzer, System.Text.Json.Nodes.JsonNode? stand)
    {
        if (Staende.TryGetValue(nutzer, out var st)) st.Fremd = stand;
    }

    /// <summary>Der Stand für die Seite. null, wenn gerade nichts läuft.</summary>
    public static object? Lesen(string? nutzer)
    {
        if (string.IsNullOrEmpty(nutzer) || !Staende.TryGetValue(nutzer, out var st)) return null;
        var dauer = Jetzt - st.Beginn;
        if (dauer > TotSekunden) { Staende.TryRemove(nutzer, out _); return null; }
        if (st.Fremd is { } fremd) return fremd.DeepClone();
        var schritt = Math.Min(st.Schritt, st.Gesamt);
        // Eine Restzeit erst schätzen, wenn genug Schritte da sind – aus einem einzigen Schritt
        // eine Hochrechnung zu bauen, ergäbe eine Zahl, die wild springt und niemandem hilft.
        var rest = schritt >= 2 && dauer > 0
            ? (int)Math.Round((double)dauer / schritt * (st.Gesamt - schritt))
            : -1;
        var prozent = 100.0 * schritt / st.Gesamt;
        if (st.Teil > 0)
        {
            rest = (int)Math.Round((Jetzt - st.TeilSeit) / st.Teil * (1 - st.Teil));
            prozent += (99 - Math.Min(99, prozent)) * st.Teil;
        }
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
        };
    }
}
