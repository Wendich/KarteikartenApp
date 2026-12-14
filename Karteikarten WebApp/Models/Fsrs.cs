namespace Karteikarten_WebApp.Models;

/// <summary>
/// FSRS („Free Spaced Repetition Scheduler“), Fassung 5 – rechnet aus, wann eine Karte
/// wieder abgefragt werden soll.
///
/// Der Unterschied zu den festen Leitner-Stufen: Dort bekommt jede Karte derselben Stufe
/// denselben Abstand (Stufe 3 = immer 3 Tage). FSRS führt für JEDE Karte zwei eigene Werte mit
/// und rechnet daraus ihre persönliche Vergessenskurve:
///
///   • <b>Stabilität</b> (in Tagen): Wie lange es dauert, bis die Erinnerung auf 90 % absinkt.
///     Das ist zugleich der Abstand bis zur nächsten Abfrage.
///   • <b>Schwierigkeit</b> (1–10): Wie zäh diese Karte für diesen Lernenden ist. Eine schwere
///     Karte wächst langsamer, eine leichte schneller.
///
/// So wird eine Vokabel, die man dreimal sofort wusste, nach Monaten gefragt, während eine
/// zähe daneben alle zwei Tage drankommt – obwohl beide „in derselben Stufe“ stecken.
///
/// Die Formeln und die 19 Gewichte stammen unverändert aus dem offiziellen FSRS-5 (MIT-Lizenz,
/// github.com/open-spaced-repetition/fsrs4anki, Wiki „The Algorithm“). Sie wurden auf rund
/// 1,7 Milliarden echten Wiederholungen angepasst – deshalb werden sie hier NICHT verändert.
/// Nachgerechnet wird hier nur, nicht neu erfunden.
///
/// Hinweis zum Verständnis der Zahlen: Bei dem hier eingestellten Ziel von 90 % Behaltensrate
/// ist der Abstand in Tagen genau gleich der Stabilität. Das ist kein Zufall, sondern die
/// Definition von Stabilität.
/// </summary>
public static class Fsrs
{
    /// <summary>Die 19 Gewichte von FSRS-5 (Standardwerte, unverändert übernommen).</summary>
    private static readonly double[] W =
    [
        0.40255, 1.18385, 3.173, 15.69105,   // w0–w3: Start-Stabilität je Bewertung 1–4
        7.1949, 0.5345,                      // w4–w5: Start-Schwierigkeit
        1.4604, 0.0046,                      // w6–w7: Schwierigkeit ändern / Rückzug zur Mitte
        1.54575, 0.1192, 1.01925,            // w8–w10: Stabilität nach richtiger Antwort
        1.9395, 0.11, 0.29605, 2.2698,       // w11–w14: Stabilität nach Fehler
        0.2315, 2.9898,                      // w15–w16: Abschlag „Schwer“, Zuschlag „Leicht“
        0.51655, 0.6621                      // w17–w18: mehrfach am selben Tag
    ];

    /// <summary>Abfall der Vergessenskurve (fest in FSRS-5).</summary>
    private const double Abfall = -0.5;

    /// <summary>Beiwert der Kurve: 19/81, damit R(Stabilität) genau 0,9 ergibt.</summary>
    private const double Beiwert = 19.0 / 81.0;

    /// <summary>
    /// Angestrebte Behaltensrate: Mit welcher Wahrscheinlichkeit soll die Karte beim nächsten
    /// Mal noch sitzen? 0,9 ist der Standardwert von FSRS – darunter lernt man zwar weniger,
    /// vergisst aber spürbar mehr.
    /// </summary>
    public const double Behaltensrate = 0.9;

    /// <summary>Kleinste und größte Stabilität in Tagen (wie im Original).</summary>
    private const double MindestStabilitaet = 0.01;
    private const double HoechstStabilitaet = 36500;

    /// <summary>Der Lernstand einer Karte, wie er in der Datenbank steht.</summary>
    public readonly record struct Stand(double Stabilitaet, double Schwierigkeit)
    {
        /// <summary>true, wenn die Karte noch nie bewertet wurde (dann gelten die Startwerte).</summary>
        public bool Neu => Stabilitaet <= 0;
    }

    /// <summary>Ergebnis einer Bewertung: neuer Lernstand und Wartezeit bis zur Wiederholung.</summary>
    public readonly record struct Ergebnis(double Stabilitaet, double Schwierigkeit, TimeSpan Abstand);

    /// <summary>
    /// Erinnerungswahrscheinlichkeit nach <paramref name="tage"/> Tagen bei dieser Stabilität –
    /// 1,0 = sicher gewusst, 0,9 = gerade fällig, darunter zunehmend vergessen.
    /// </summary>
    public static double Erinnerung(double stabilitaet, double tage)
    {
        if (stabilitaet <= 0) return 0;
        if (tage <= 0) return 1;
        return Math.Pow(1 + Beiwert * tage / stabilitaet, Abfall);
    }

    /// <summary>Abstand in Tagen, bis die Erinnerung auf die angestrebte Rate gefallen ist.</summary>
    public static double AbstandTage(double stabilitaet)
    {
        if (stabilitaet <= 0) return 0;
        var tage = stabilitaet / Beiwert * (Math.Pow(Behaltensrate, 1 / Abfall) - 1);
        return Math.Max(tage, 0);
    }

    /// <summary>
    /// Rechnet eine Bewertung durch: aus altem Stand, der seither vergangenen Zeit und der
    /// Selbstbewertung (1 Nochmal … 4 Leicht) werden neue Stabilität, neue Schwierigkeit und
    /// der nächste Abstand.
    /// </summary>
    /// <param name="stand">Bisheriger Lernstand der Karte.</param>
    /// <param name="vergangen">Zeit seit der letzten Bewertung (für eine neue Karte egal).</param>
    /// <param name="bewertung">1 = Nochmal, 2 = Schwer, 3 = Gut, 4 = Leicht.</param>
    public static Ergebnis Bewerten(Stand stand, TimeSpan vergangen, KarteGruppe.Bewertung bewertung)
    {
        var note = (int)bewertung;
        if (note is < 1 or > 4)
            note = 3;

        double stabilitaet, schwierigkeit;
        if (stand.Neu)
        {
            // Erste Bewertung: Startwerte aus den Gewichten.
            stabilitaet = W[note - 1];
            schwierigkeit = StartSchwierigkeit(note);
        }
        else
        {
            var tage = Math.Max(vergangen.TotalDays, 0);
            schwierigkeit = NeueSchwierigkeit(stand.Schwierigkeit <= 0
                ? StartSchwierigkeit(3)
                : stand.Schwierigkeit, note);

            if (tage < 1)
            {
                // Mehrfach am selben Tag: eigene, viel flachere Formel. Ohne sie würde jede
                // Wiederholung im selben Lerndurchgang den Abstand künstlich aufblähen.
                stabilitaet = stand.Stabilitaet * Math.Exp(W[17] * (note - 3 + W[18]));
            }
            else
            {
                var erinnerung = Erinnerung(stand.Stabilitaet, tage);
                stabilitaet = note == 1
                    ? NachFehler(stand.Stabilitaet, schwierigkeit, erinnerung)
                    : NachErfolg(stand.Stabilitaet, schwierigkeit, erinnerung, note);
            }
        }

        stabilitaet = Math.Clamp(stabilitaet, MindestStabilitaet, HoechstStabilitaet);
        schwierigkeit = Math.Clamp(schwierigkeit, 1, 10);

        // „Nochmal“ heißt: gleich noch einmal in dieser Lerneinheit. Die Website kennt keine
        // Lernschritte wie Anki, deshalb kommt die Karte sofort wieder – der gerechnete
        // Lernstand bleibt davon unberührt und gilt ab der nächsten richtigen Antwort.
        var abstand = note == 1
            ? TimeSpan.Zero
            : TimeSpan.FromDays(AbstandTage(stabilitaet));
        if (note != 1 && abstand < TimeSpan.FromMinutes(10))
            abstand = TimeSpan.FromMinutes(10);

        return new Ergebnis(stabilitaet, schwierigkeit, abstand);
    }

    /// <summary>Start-Schwierigkeit nach der ersten Bewertung (1–10).</summary>
    private static double StartSchwierigkeit(int note)
        => Math.Clamp(W[4] - Math.Exp(W[5] * (note - 1)) + 1, 1, 10);

    /// <summary>
    /// Neue Schwierigkeit. „Nochmal“ macht die Karte schwerer, „Leicht“ leichter; zusätzlich
    /// zieht sie langsam zur Schwierigkeit einer leicht gelernten Karte zurück, damit ein
    /// einzelner schlechter Tag eine Karte nicht für immer als „schwer“ abstempelt.
    /// </summary>
    private static double NeueSchwierigkeit(double schwierigkeit, int note)
    {
        var geaendert = schwierigkeit - W[6] * (note - 3) * (10 - schwierigkeit) / 9;
        var zurueck = W[7] * StartSchwierigkeit(4) + (1 - W[7]) * geaendert;
        return Math.Clamp(zurueck, 1, 10);
    }

    /// <summary>
    /// Stabilität nach einer richtigen Antwort. Sie wächst umso stärker, je schwächer die
    /// Erinnerung beim Abfragen schon war – wer eine Karte „gerade noch so“ weiß, lernt daran
    /// am meisten. Große Stabilitäten wachsen langsamer (der Term mit w9).
    /// </summary>
    private static double NachErfolg(double stabilitaet, double schwierigkeit, double erinnerung, int note)
    {
        var abschlag = note == 2 ? W[15] : 1.0;   // Schwer
        var zuschlag = note == 4 ? W[16] : 1.0;   // Leicht
        var wachstum = Math.Exp(W[8])
            * (11 - schwierigkeit)
            * Math.Pow(stabilitaet, -W[9])
            * (Math.Exp((1 - erinnerung) * W[10]) - 1)
            * abschlag * zuschlag;
        return stabilitaet * (1 + wachstum);
    }

    /// <summary>
    /// Stabilität nach einem Fehler. Sie fällt deutlich, aber nicht auf null – gelernt bleibt
    /// gelernt. FSRS-5 lässt sie dabei nie über den vorherigen Wert steigen.
    /// </summary>
    private static double NachFehler(double stabilitaet, double schwierigkeit, double erinnerung)
    {
        var neu = W[11]
            * Math.Pow(schwierigkeit, -W[12])
            * (Math.Pow(stabilitaet + 1, W[13]) - 1)
            * Math.Exp((1 - erinnerung) * W[14]);
        return Math.Min(neu, stabilitaet);
    }
}
