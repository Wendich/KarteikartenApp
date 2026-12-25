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
}

public static class BoersenQAgent
{
    public const int Aktionen = 3;
    public static readonly string[] AktionNamen = ["halten", "kaufen", "verkaufen"];

    /// <summary>So viele Takte Vorlauf braucht die Lagebestimmung (wie beim Lern-Agenten).</summary>
    public const int Vorlauf = BoersenLernAgent.Vorlauf;

    private const int TrendKlassen = 5, VolaKlassen = 3, LageKlassen = 3, GewinnKlassen = 4;
    public const int Lagen = TrendKlassen * VolaKlassen * LageKlassen * 2 * GewinnKlassen;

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

    /// <summary>
    /// Nur die Handlung (0 halten, 1 kaufen, 2 verkaufen) – ohne Q-Werte und ohne Worte. Für
    /// Massenrechnungen wie den Mischer, wo jede Zuteilung eines Feldes ins Gewicht fällt.
    /// Kennt er die Lage nicht, hält er.
    /// </summary>
    public static int Handlung(BoersenQModell m, int[] grund, int i, bool haelt, double gewinnPct,
        double kaufFreude = 0)
    {
        if (Lage(grund, i, haelt, gewinnPct) is not int lage) return 0;
        return m.Besuche[lage] > 0 ? Beste(m.Q, lage, kaufFreude) : 0;
    }

    /// <summary>
    /// Taugt dieses Kursbild zum Einstieg? Gefragt wird die Tabelle in der Lage <b>„kein
    /// Bestand“</b> – auch dann, wenn schon etwas im Depot liegt.
    ///
    /// <para><b>Warum nicht einfach die gewöhnliche Entscheidung?</b> Gelernt wird oben in einer
    /// Welt mit genau einer Position: ganz drin oder ganz draußen (siehe <see cref="Lernen"/>,
    /// „im Training immer die ganze Position“). „Kaufen, während ich schon halte“ ist dort nie
    /// geübt worden – dieser Eintrag der Tabelle wird nur von zufälligen Neugier-Zügen gestreift,
    /// bei denen gar nichts passiert, und steht am Ende etwa gleichauf mit „halten“. Welcher der
    /// beiden gewinnt, entscheidet damit Rauschen in der letzten Nachkommastelle.</para>
    ///
    /// <para>Die Folge war im Schnell-Training deutlich zu sehen: Ein Papier wurde <b>einmal</b>
    /// gekauft – eine einzige Stufe, also ein Viertel des vorgesehenen Geldes – und danach nie
    /// wieder angefasst, nur noch nach und nach verkauft. Die Stufen 2 bis 4 kamen allenfalls
    /// durch Zufall zustande.</para>
    ///
    /// <para>Deshalb diese zweite, saubere Frage. Sie trennt, was ohnehin zwei Dinge sind: Der
    /// Lerner sagt, ob das <i>Kursbild</i> zum Einsteigen taugt – das hat er gelernt, in genau
    /// dieser Lage, und zwar gut. Die Stufen sagen, wie viel Geld das wert ist; sie sind eine
    /// Regel <b>über</b> dem Lerner, wie Notbremse und Pause. Verkaufen hat überall Vorrang: Sagt
    /// seine wirkliche Lage „verkaufen“, wird nicht nachgekauft.</para>
    /// </summary>
    public static bool WillRein(BoersenQModell m, IReadOnlyList<Kerze> k, int i, int[]? grund = null,
        double kaufFreude = 0)
    {
        if ((grund is null ? Lage(k, i, false, 0) : Lage(grund, i, false, 0)) is not int lage)
            return false;
        return m.Besuche[lage] > 0 && Beste(m.Q, lage, kaufFreude) == 1;
    }

    /// <summary>
    /// Die Handlung mit dem größten Q-Wert – und, wenn eine <paramref name="kaufFreude"/> gesetzt
    /// ist, ein Daumen auf der Waagschale von „kaufen“.
    ///
    /// <para><b>Wozu.</b> Der Lerner rechnet die Gebühr mit (<c>gebuehrAnteil</c> in
    /// <see cref="Lernen"/>). In feinen Takten oder bei kleinen Stufen kostet ein Hin und Zurück
    /// mehr, als der Kurs in mehreren Takten überhaupt zurücklegt – dann lernt er das einzig
    /// Richtige: gar nicht handeln. Heraus kommt ein Abschnitt ohne einen einzigen Handel, in dem
    /// alle Einstellungen gleich aussehen. Wer trotzdem sehen will, <i>was</i> er täte, dreht hier
    /// auf.</para>
    ///
    /// <para><b>Die Zahl.</b> 0 heißt: nur kaufen, wenn „kaufen“ von sich aus vorn liegt – Vorgabe,
    /// ändert nichts. 100 heißt: immer kaufen, solange er nicht verkaufen will. Dazwischen zählt,
    /// wie knapp „kaufen“ hinter dem Sieger liegt, gemessen in Anteilen der <b>Spanne dieser
    /// Lage</b> (bester minus schlechtester Q-Wert). Das macht die Zahl unabhängig von Wertpapier
    /// und Takt: 30 heißt überall „kaufen, wenn es höchstens ein knappes Drittel der Spanne hinter
    /// dem Sieger liegt“.</para>
    ///
    /// <para><b>Verkaufen behält Vorrang</b> – auch bei 100. Die Kauffreude macht ihn mutiger,
    /// nicht blind.</para>
    ///
    /// <para><b>Ehrlich bleiben:</b> Das ist keine bessere Einsicht, sondern eine Übersteuerung.
    /// Jeder Handel kostet weiter Gebühr, und die zahlt der Ertrag. Wollte der Lerner bei 0 nicht
    /// handeln, hatte er dafür meistens recht.</para>
    /// </summary>
    private static int Beste(double[,] q, int lage, double kaufFreude = 0)
    {
        var beste = 0;
        for (var a = 1; a < Aktionen; a++) if (q[lage, a] > q[lage, beste]) beste = a;
        if (kaufFreude <= 0 || beste != 0) return beste;   // nichts zu tun – kaufen oder verkaufen liegt vorn
        var hoch = q[lage, 0];
        var tief = Math.Min(q[lage, 0], Math.Min(q[lage, 1], q[lage, 2]));
        var spanne = hoch - tief;
        // Liegen alle drei gleichauf, ist jede Wahl gleich gut begründet – dann entscheidet der Daumen.
        if (spanne <= 0) return 1;
        return q[lage, 1] >= hoch - Math.Clamp(kaufFreude, 0, 100) / 100.0 * spanne ? 1 : beste;
    }

    /// <summary>
    /// Die Entscheidung für den Takt <paramref name="i"/>: Handlung, die drei Q-Werte und die Lage
    /// in Worten. <c>Besuche</c> sagt, wie oft diese Lage beim Lernen überhaupt vorkam – bei 0 hat
    /// der Agent keine Erfahrung und es wird gehalten.
    /// </summary>
    public static (int Aktion, double[] Werte, int Lage, string Text, int Besuche)? Entscheiden(
        BoersenQModell m, IReadOnlyList<Kerze> k, int i, bool haelt, double gewinnPct, int[]? grund = null,
        double kaufFreude = 0)
    {
        if ((grund is null ? Lage(k, i, haelt, gewinnPct) : Lage(grund, i, haelt, gewinnPct)) is not int lage)
            return null;
        var werte = new[] { m.Q[lage, 0], m.Q[lage, 1], m.Q[lage, 2] };
        var besuche = m.Besuche[lage];
        var aktion = besuche > 0 ? Beste(m.Q, lage, kaufFreude) : 0;
        return (aktion, werte, lage, LageText(lage), besuche);
    }
}
