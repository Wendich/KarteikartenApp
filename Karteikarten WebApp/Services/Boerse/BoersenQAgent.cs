namespace Karteikarten_WebApp.Services.Boerse;

// Q-Lerner: die dritte Betriebsart des KI-Agenten. Er sagt keinen Kurs voraus, sondern lernt eine
// Gewohnheit – in welcher Lage sich Kaufen, Halten oder Verkaufen bisher ausgezahlt hat.
//
// ───── Wie er lernt ─────
// Die Lage wird grob eingeteilt (Trend der letzten 5 Takte, Schwankungsbreite, Lage in der Spanne
// der letzten 60 Takte, hält er gerade etwas, steht er damit im Plus oder Minus) – das ergibt 360
// unterscheidbare Lagen. Zu jeder Lage merkt er sich drei Zahlen: Wie gut war bisher halten, wie gut
// kaufen, wie gut verkaufen. Diese Zahlen heißen Q-Werte, daher der Name.
//
// Gelernt wird durch Durchspielen: Er geht das Lernfenster viele Male durch, würfelt am Anfang oft
// (um alles einmal auszuprobieren) und immer seltener, und bekommt nach jedem Takt als Belohnung die
// Wertänderung seines Depots – die Gebühr jedes Handels wird dabei direkt abgezogen. Deshalb lernt
// er von allein, dass ständiges Hin und Her Geld kostet. Das ist der eigentliche Unterschied zum
// Lern-Agenten: Der schätzt eine Wahrscheinlichkeit, dieser hier entscheidet sich für eine Handlung.
//
// ───── Warum er nicht in die Zukunft sieht ─────
// Das Lernfenster endet immer beim Takt VOR der Entscheidung. Jede Belohnung, die er beim Lernen
// bekommen hat, stammt aus einer Kursbewegung, die zum Entscheidungszeitpunkt längst vorbei war.
// Das Modell wird mitgeschoben und regelmäßig neu gelernt, nie einmal auf der ganzen Reihe.
//
// ───── Was er NICHT kann ─────
// Im Training handelt er der Einfachheit halber immer die ganze Position; draußen gelten weiter dein
// Einsatz je Stufe und die Stufenzahl. Und er bleibt, was er ist: eine Tabelle aus Erfahrungen eines
// einzigen Kurses. Der Probelauf stellt ihm deshalb wie allen anderen „nur halten“ gegenüber.

/// <summary>Eine gelernte Gewohnheitstabelle. Liegt nur im Arbeitsspeicher, nie im Spielstand.</summary>
public sealed class BoersenQModell
{
    /// <summary>Q-Werte: [Lage, Handlung].</summary>
    public double[,] Q { get; init; } = new double[0, 0];
    /// <summary>Wie oft jede Lage beim Lernen vorkam – ungesehene Lagen sind nichts wert.</summary>
    public int[] Besuche { get; init; } = [];
    public int Episoden { get; init; }
    public int Schritte { get; init; }
    public int Lagen { get; init; }
    public double Gelernt { get; init; }

    // Je Lage ohne Bestand, in der er lieber draußen bleibt: wie weit „kaufen“ zurückliegt, und
    // welcher Anteil dieser Fälle noch knapper ausgeht. Nach Abstand sortiert, einmal je Tabelle.
    private (double Abstand, double Knapper)[]? _abstaende;

    /// <summary>
    /// Wie weit „kaufen“ hinter „draußen bleiben“ liegen darf, damit bei dieser Kauffreude trotzdem
    /// gekauft wird. Die Zahl kommt aus der Tabelle selbst: Alle Lagen, in denen er sonst draußen
    /// bliebe, werden nach ihrem Abstand geordnet und so oft gezählt, wie sie beim Lernen vorkamen;
    /// Kauffreude 30 nimmt die knappsten 30 Prozent davon mit. Bei 0 keine, bei 100 alle.
    /// </summary>
    internal double Nachsicht(double kaufFreude)
    {
        if (kaufFreude <= 0) return -1;
        var liste = _abstaende ??= AbstaendeRechnen();
        double grenze = -1;
        foreach (var (abstand, knapper) in liste)
        {
            if (knapper >= kaufFreude / 100) break;
            grenze = abstand;
        }
        return grenze;
    }

    private (double, double)[] AbstaendeRechnen()
    {
        var roh = new List<(double Abstand, double Gewicht)>();
        for (var lage = 0; lage < Besuche.Length; lage += BoersenQAgent.LagenJeBild)
        {
            if (Besuche[lage] <= 0) continue;
            var abstand = BoersenQAgent.KaufAbstand(Q, lage);
            if (abstand >= 0) roh.Add((abstand, Besuche[lage]));
        }
        roh.Sort((a, b) => a.Abstand.CompareTo(b.Abstand));
        var summe = roh.Sum(x => x.Gewicht);
        var aus = new (double, double)[roh.Count];
        double bisher = 0;
        for (var i = 0; i < roh.Count; i++)
        {
            aus[i] = (roh[i].Abstand, bisher / summe);
            bisher += roh[i].Gewicht;
        }
        return aus;
    }
}

public static class BoersenQAgent
{
    public const int Aktionen = 3;
    public static readonly string[] AktionNamen = ["halten", "kaufen", "verkaufen"];

    /// <summary>So viele Takte Vorlauf braucht die Lagebestimmung (wie beim Lern-Agenten).</summary>
    public const int Vorlauf = BoersenLernAgent.Vorlauf;

    private const int TrendKlassen = 5, VolaKlassen = 3, LageKlassen = 3, GewinnKlassen = 4;
    public const int Lagen = TrendKlassen * VolaKlassen * LageKlassen * 2 * GewinnKlassen;
    /// <summary>So viele Lagen gehören zu einem Kursbild; die erste davon ist „kein Bestand“.</summary>
    internal const int LagenJeBild = 2 * GewinnKlassen;

    private const double Lernrate = 0.1;
    private const double Abzinsung = 0.95;
    private const double NeugierStart = 0.35;
    private const double NeugierEnde = 0.03;

    /// <summary>
    /// Die Lage des Takts <paramref name="i"/> als eine Zahl von 0 bis 359 – nur aus Kerzen bis
    /// einschließlich <paramref name="i"/> und dem eigenen Bestand. null bei zu wenig Verlauf.
    /// </summary>
    public static int? Lage(IReadOnlyList<Kerze> k, int i, bool haelt, double gewinnPct)
    {
        if (BoersenLernAgent.Merkmale(k, i) is not double[] m) return null;
        var trend = m[1] switch { < -3 => 0, < -1 => 1, < 1 => 2, < 3 => 3, _ => 4 };
        var vola = m[3] switch { < 1 => 0, < 2.5 => 1, _ => 2 };
        var spanne = m[4] switch { < 33 => 0, < 66 => 1, _ => 2 };
        var gewinn = !haelt ? 0 : gewinnPct switch { < -3 => 1, < 3 => 2, _ => 3 };
        return ((((trend * VolaKlassen + vola) * LageKlassen + spanne) * 2 + (haelt ? 1 : 0)) * GewinnKlassen) + gewinn;
    }

    /// <summary>
    /// Der kursabhängige Teil der Lage (Trend, Schwankung, Lage in der Spanne) für jeden Takt –
    /// einmal ausgerechnet statt bei jedem Lernschritt neu. <c>-1</c> heißt: zu wenig Verlauf.
    ///
    /// Das ist reine Rechenersparnis, kein neues Verhalten: <see cref="Merkmale"/> hängt nur an den
    /// Kerzen und am Takt, nicht am Bestand. Beim Lernen wurde dieselbe Zahl bisher je Schritt
    /// zweimal aus 80 Kerzen neu gebildet – bei 100 Durchgängen also hundertmal dasselbe.
    /// </summary>
    public static int[] Grundlagen(IReadOnlyList<Kerze> k)
    {
        var aus = new int[k.Count];
        for (var i = 0; i < k.Count; i++)
        {
            if (BoersenLernAgent.Merkmale(k, i) is not double[] m) { aus[i] = -1; continue; }
            var trend = m[1] switch { < -3 => 0, < -1 => 1, < 1 => 2, < 3 => 3, _ => 4 };
            var vola = m[3] switch { < 1 => 0, < 2.5 => 1, _ => 2 };
            var spanne = m[4] switch { < 33 => 0, < 66 => 1, _ => 2 };
            aus[i] = (trend * VolaKlassen + vola) * LageKlassen + spanne;
        }
        return aus;
    }

    /// <summary>Die vollständige Lage aus einer vorgerechneten Grundlage und dem eigenen Bestand.</summary>
    public static int? Lage(int[] grund, int i, bool haelt, double gewinnPct)
    {
        if (i < 0 || i >= grund.Length || grund[i] < 0) return null;
        var gewinn = !haelt ? 0 : gewinnPct switch { < -3 => 1, < 3 => 2, _ => 3 };
        return (grund[i] * 2 + (haelt ? 1 : 0)) * GewinnKlassen + gewinn;
    }

    /// <summary>Dieselbe Lage in Worten – damit im Tagebuch steht, warum er so entschieden hat.</summary>
    public static string LageText(int lage)
    {
        var gewinn = lage % GewinnKlassen;
        var rest = lage / GewinnKlassen;
        var haelt = rest % 2 == 1;
        rest /= 2;
        var spanne = rest % LageKlassen;
        rest /= LageKlassen;
        var vola = rest % VolaKlassen;
        var trend = rest / VolaKlassen;
        string[] trendText = ["stark gefallen", "gefallen", "seitwärts", "gestiegen", "stark gestiegen"];
        string[] volaText = ["ruhig", "normal bewegt", "sehr bewegt"];
        string[] spanneText = ["im unteren Drittel der Spanne", "in der Mitte der Spanne", "im oberen Drittel der Spanne"];
        string[] gewinnText = ["kein Bestand", "Bestand im Minus", "Bestand etwa bei null", "Bestand im Plus"];
        return $"{trendText[trend]}, {volaText[vola]}, {spanneText[spanne]}, "
            + (haelt ? gewinnText[gewinn] : "kein Bestand");
    }

    /// <summary>
    /// Lernt die Gewohnheitstabelle für den Entscheidungstakt <paramref name="jetzt"/>. Das
    /// Lernfenster endet beim Takt davor. <paramref name="gebuehrAnteil"/> ist die Gebühr als Anteil
    /// eines Handels (0,002 = 0,2 Prozent). null heißt: zu wenig Verlauf zum Lernen.
    /// </summary>
    /// <param name="weiter">
    /// Ein Modell vom vorigen Mal: Dann wird darauf aufgebaut (nachgelernt) statt bei null anzufangen –
    /// das ist der Sinn des rollenden Lernens und spart im Probelauf viel Rechenzeit.
    /// </param>
    /// <param name="episodenUeberschreiben">Weniger Durchgänge beim Nachlernen.</param>
    /// <param name="grund">
    /// Vorgerechnete Grundlagen (<see cref="Grundlagen"/>). Wer <c>Lernen</c> oft auf derselben
    /// Kursreihe aufruft, reicht sie durch und spart sich das Nachrechnen.
    /// </param>
    public static BoersenQModell? Lernen(IReadOnlyList<Kerze> k, int jetzt, BoersenQLernen e,
        double gebuehrAnteil, double zeit, BoersenQModell? weiter = null, int? episodenUeberschreiben = null,
        int[]? grund = null)
    {
        var letzte = Math.Min(jetzt - 1, k.Count - 1);
        var erste = Math.Max(Vorlauf, letzte - Math.Clamp(e.Lernfenster, 60, 4000) + 1);
        if (letzte - erste < 40) return null;

        grund ??= Grundlagen(k);
        var episoden = Math.Clamp(episodenUeberschreiben ?? e.Episoden, 1, 1000);
        var q = new double[Lagen, Aktionen];
        var besuche = new int[Lagen];
        if (weiter is not null)
        {
            Array.Copy(weiter.Q, q, q.Length);
            Array.Copy(weiter.Besuche, besuche, besuche.Length);
        }
        var zufall = new Random(12345);        // fester Startwert: derselbe Lauf gibt dasselbe Ergebnis
        var schritte = weiter?.Schritte ?? 0;

        for (var ep = 0; ep < episoden; ep++)
        {
            // Neugier fällt von 35 % auf 3 % – erst ausprobieren, dann ausnutzen
            var anfang = weiter is null ? NeugierStart : (NeugierStart + NeugierEnde) / 2;
            var neugier = anfang + (NeugierEnde - anfang) * ep / Math.Max(1, episoden - 1.0);
            var haelt = false;
            double stueck = 0, geld = 1, einstand = 0;

            for (var i = erste; i < letzte; i++)
            {
                var kurs = k[i].Close;
                if (kurs <= 0) continue;
                var wertVorher = geld + stueck * kurs;
                if (wertVorher <= 0) break;
                var gewinnPct = haelt && einstand > 0 ? (kurs - einstand) / einstand * 100 : 0;
                if (Lage(grund, i, haelt, gewinnPct) is not int lage) continue;

                var aktion = zufall.NextDouble() < neugier
                    ? zufall.Next(Aktionen)
                    : Beste(q, lage);

                // Handeln – im Training immer die ganze Position, Gebühr sofort abgezogen
                if (aktion == 1 && !haelt)
                {
                    stueck = geld * (1 - gebuehrAnteil) / kurs;
                    geld = 0;
                    einstand = kurs * (1 + gebuehrAnteil);
                    haelt = true;
                }
                else if (aktion == 2 && haelt)
                {
                    geld = stueck * kurs * (1 - gebuehrAnteil);
                    stueck = 0;
                    einstand = 0;
                    haelt = false;
                }

                var naechsterKurs = k[i + 1].Close;
                if (naechsterKurs <= 0) continue;
                var wertNachher = geld + stueck * naechsterKurs;
                var belohnung = (wertNachher - wertVorher) / wertVorher * 100;

                var gewinnNeu = haelt && einstand > 0 ? (naechsterKurs - einstand) / einstand * 100 : 0;
                var naechsteLage = Lage(grund, i + 1, haelt, gewinnNeu);
                var zukunft = naechsteLage is int nl ? Math.Max(q[nl, 0], Math.Max(q[nl, 1], q[nl, 2])) : 0;

                q[lage, aktion] += Lernrate * (belohnung + Abzinsung * zukunft - q[lage, aktion]);
                besuche[lage]++;
                schritte++;
            }
        }

        if (schritte < 200) return null;
        var neuGelernt = schritte - (weiter?.Schritte ?? 0);
        if (neuGelernt < 1 && weiter is null) return null;
        return new BoersenQModell
        {
            Q = q, Besuche = besuche, Episoden = episoden, Schritte = schritte,
            Lagen = besuche.Count(b => b > 0), Gelernt = zeit,
        };
    }

    // ───────────────────────────── Das Mitschieben ─────────────────────────────

    /// <summary>
    /// Alle wie viel Takte neu gelernt wird: der Wunsch aus der Einstellung, aber höchstens
    /// <paramref name="maxLernen"/> Durchgänge im ganzen Abschnitt – sonst dauert ein Training
    /// Minuten statt Sekunden.
    /// </summary>
    public static int NeuAlle(int wunsch, int takte, int maxLernen)
    {
        var neuAlle = Math.Clamp(wunsch, 1, 250);
        return takte / neuAlle > maxLernen ? (int)Math.Ceiling((double)takte / maxLernen) : neuAlle;
    }

    /// <summary>
    /// Schiebt die Tabelle einmal entlang der Kursreihe mit und hebt jeden Stand auf: ab welchem
    /// Takt welche Tabelle gilt. Jede davon kennt nur Kurse vor ihrem Takt.
    ///
    /// <para>Der Sinn des Aufhebens: Eine Tabelle hängt an Kursen, Gedächtnis und Gebühr – nicht an
    /// Notbremse, Verkaufsanteil, Pause oder Kauffreude. Wer 96 solche Einstellungen vergleicht,
    /// lernt deshalb einmal und spielt 96-mal, und das Ergebnis ist auf die Stelle dasselbe, als
    /// hätte er jedes Mal neu gelernt.</para>
    /// </summary>
    /// <param name="bisher">Ein früheres Stück derselben Reihe, das hier fortgesetzt wird.</param>
    public static (int Ab, BoersenQModell Modell)[] Mitschieben(IReadOnlyList<Kerze> k, int[] grund, int von, int bis,
        BoersenQLernen q, double gebuehrAnteil, int neuAlle, (int Ab, BoersenQModell Modell)[]? bisher = null)
    {
        var aus = new List<(int Ab, BoersenQModell Modell)>(bisher ?? []);
        var modell = aus.Count > 0 ? aus[^1].Modell : null;
        var zuletzt = aus.Count > 0 ? aus[^1].Ab : 0;
        for (var i = von; i < bis; i++)
        {
            // Solange der Verlauf zum Lernen nicht reicht, wird es in jedem Takt neu versucht.
            if (modell is not null && i - zuletzt < neuAlle) continue;
            if (k[i].Close <= 0) continue;
            var neu = Lernen(k, i, q, gebuehrAnteil, k[i].Ts, weiter: modell,
                episodenUeberschreiben: modell is null ? null : Math.Max(5, q.Episoden / 8), grund: grund);
            zuletzt = i;
            if (neu is not null) { modell = neu; aus.Add((i, neu)); }
        }
        return [.. aus];
    }

    // ───────────────────────────── Die Entscheidung ─────────────────────────────

    /// <summary>
    /// Nur die Handlung (0 halten, 1 kaufen, 2 verkaufen) – ohne Q-Werte und ohne Worte. Für
    /// Massenrechnungen, wo jede Zuteilung eines Feldes ins Gewicht fällt. Dieselbe Regel wie
    /// <see cref="Entscheiden"/>; „kaufen“ heißt auch hier „nachkaufen“, wenn er schon hält.
    /// </summary>
    public static int Handlung(BoersenQModell m, int[] grund, int i, bool haelt, double gewinnPct,
        double kaufFreude = 0) =>
        Lage(grund, i, haelt, gewinnPct) is int lage ? Zug(m, lage, haelt, kaufFreude) : 0;

    /// <summary>
    /// <b>Die</b> Entscheidungsregel – eine Stelle für Motor, Probelauf, Training, Korb und Mischer.
    ///
    /// <para><b>Ohne Bestand</b> gibt es nur zwei Möglichkeiten, einsteigen oder draußen bleiben;
    /// die Frage beantwortet <see cref="Einstieg"/>.</para>
    ///
    /// <para><b>Mit Bestand</b> wird zuerst gefragt, ob er verkaufen will – das hat immer Vorrang.
    /// Sonst entscheidet noch einmal <see cref="Einstieg"/>, diesmal übers Nachkaufen, und zwar
    /// ausdrücklich für die Lage <i>ohne</i> Bestand. Der Grund: Gelernt wird in einer Welt mit
    /// genau einer Position, ganz drin oder ganz draußen (siehe <see cref="Lernen"/>). „Kaufen,
    /// während ich schon halte“ bewirkt dort nichts und wird nur von Neugier-Zügen gestreift – der
    /// Eintrag steht am Ende etwa gleichauf mit „halten“, und wer vorn liegt, ist Rauschen. Ob das
    /// Kursbild zum Einsteigen taugt, hat er dagegen gut gelernt, eben ohne Bestand. Die Stufen
    /// sagen dann, wie viel Geld das wert ist; sie sind eine Regel über dem Lerner, wie Notbremse
    /// und Pause.</para>
    /// </summary>
    private static int Zug(BoersenQModell m, int lage, bool haelt, double kaufFreude)
    {
        if (haelt && m.Besuche[lage] > 0 && Beste(m.Q, lage) == 2) return 2;
        return Einstieg(m, lage - lage % LagenJeBild, kaufFreude) ? 1 : 0;
    }

    /// <summary>
    /// Taugt dieses Kursbild zum Einstieg? Gefragt wird die Lage „kein Bestand“. Eine Lage, die er
    /// beim Lernen nie gesehen hat, zählt nie als Kaufsignal.
    ///
    /// <para><b>Kauffreude.</b> Der Lerner rechnet die Gebühr mit. In feinen Takten oder bei kleinen
    /// Stufen kostet ein Hin und Zurück mehr, als der Kurs in mehreren Takten zurücklegt – dann
    /// lernt er, gar nicht zu handeln, und ein ganzer Abschnitt bleibt ohne einen einzigen Handel.
    /// Die Kauffreude (0 bis 100) lässt ihn trotzdem einsteigen, und zwar zuerst dort, wo die
    /// Entscheidung am knappsten war: 30 heißt, er nimmt von den Fällen, in denen er sonst draußen
    /// bliebe, die knappsten 30 Prozent mit (<see cref="BoersenQModell.Nachsicht"/>). 0 ändert
    /// nichts, 100 kauft immer, wenn er etwas sieht, das er kennt. Weil in Fällen gezählt wird und
    /// nicht in Kursprozenten, bedeutet dieselbe Zahl bei jedem Papier und Takt dasselbe.</para>
    ///
    /// <para><b>Ehrlich bleiben:</b> Das ist keine bessere Einsicht, sondern eine Übersteuerung.
    /// Jeder Handel kostet weiter Gebühr. Wollte er bei 0 nicht handeln, hatte er meistens
    /// recht.</para>
    /// </summary>
    private static bool Einstieg(BoersenQModell m, int leer, double kaufFreude)
    {
        if (m.Besuche[leer] <= 0) return false;
        var abstand = KaufAbstand(m.Q, leer);
        return abstand < 0 || (kaufFreude > 0 && abstand <= m.Nachsicht(kaufFreude));
    }

    /// <summary>
    /// Wie weit „kaufen“ in einer Lage ohne Bestand hinter „draußen bleiben“ liegt; negativ heißt,
    /// es liegt vorn. „Halten“ und „verkaufen“ sind hier dasselbe – es ist ja nichts da –, deshalb
    /// zählt der bessere der beiden Werte.
    /// </summary>
    internal static double KaufAbstand(double[,] q, int leer) => Math.Max(q[leer, 0], q[leer, 2]) - q[leer, 1];

    /// <summary>Die Handlung mit dem größten Q-Wert; bei Gleichstand gewinnt „halten“.</summary>
    private static int Beste(double[,] q, int lage)
    {
        var beste = 0;
        for (var a = 1; a < Aktionen; a++) if (q[lage, a] > q[lage, beste]) beste = a;
        return beste;
    }

    /// <summary>
    /// Die Entscheidung für den Takt <paramref name="i"/> samt den drei Q-Werten und der Lage in
    /// Worten. <c>Besuche</c> sagt, wie oft diese Lage beim Lernen überhaupt vorkam.
    /// </summary>
    public static (int Aktion, double[] Werte, int Lage, string Text, int Besuche)? Entscheiden(
        BoersenQModell m, IReadOnlyList<Kerze> k, int i, bool haelt, double gewinnPct, int[]? grund = null,
        double kaufFreude = 0)
    {
        if ((grund is null ? Lage(k, i, haelt, gewinnPct) : Lage(grund, i, haelt, gewinnPct)) is not int lage)
            return null;
        // Beim Kaufen und Nachkaufen zählen die Werte ohne Bestand – die gehören dann auch ins Tagebuch.
        var aktion = Zug(m, lage, haelt, kaufFreude);
        var gefragt = aktion == 1 ? lage - lage % LagenJeBild : lage;
        var werte = new[] { m.Q[gefragt, 0], m.Q[gefragt, 1], m.Q[gefragt, 2] };
        return (aktion, werte, lage, LageText(lage), m.Besuche[gefragt]);
    }
}
