using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Zwei Nachbeurteilungen des Prüfteils, die neben dem bisherigen Urteil stehen und NICHT an seine
// Stelle treten. Beide beantworten eine Frage, die der Vergleich mit „nur halten“ strukturell
// nicht beantworten kann.
//
// ───── Warum der Vergleich mit „nur halten“ allein nicht reicht ─────
// Er sagt, ob am Ende mehr Geld da war. Er sagt nicht, WOHER es kam. Ein Lerner, der die halbe
// Zeit im Markt stand, verdient in einem steigenden Markt Geld, ohne irgendetwas zu wissen – und
// verliert gegen „nur halten“, ohne irgendetwas falsch gemacht zu haben. Beides sieht in der
// bisherigen Zahl gleich aus.
public sealed partial class BoersenSpiel
{
    /// <summary>Wie viele Zufalls-Gegenspieler antreten. 200 ist der übliche Wert: Die Streuung des
    /// Perzentils liegt dann bei rund 3 Prozentpunkten, und die Rechnung bleibt in Millisekunden.</summary>
    private const int ZufallsProben = 200;

    /// <summary>
    /// <b>A – Der Zufalls-Gegenspieler mit gleicher Marktzeit</b> (Monte-Carlo-Permutationstest).
    ///
    /// <para>Der Lerner tritt gegen <see cref="ZufallsProben"/> Händler an, die <b>gleich oft</b>
    /// kaufen, <b>gleich lange</b> halten, <b>gleich viel</b> einsetzen und <b>dieselben Gebühren</b>
    /// zahlen – nur zu anderen Zeitpunkten. Übrig bleibt als einziger Unterschied, ob die Zeitpunkte
    /// etwas taugten. Genau das ist die Frage „taugt das Kaufverhalten?“.</para>
    ///
    /// <para><b>Warum die Marktzeit gleich bleiben MUSS.</b> Die naheliegende Bauart – die
    /// Handelsrichtung würfeln – ist bei einem Lerner, der nur kaufen und verkaufen kann (nie
    /// leerverkaufen), nachweislich blind: Der Aufwärtstrend bleibt in der Mischung erhalten, und
    /// der Test bescheinigt Können, wo keines ist. Deshalb wird hier nicht die Richtung gewürfelt,
    /// sondern die <b>Reihenfolge der Zeitabschnitte</b>. Die Dauern bleiben Stück für Stück
    /// dieselben, nur ihre Lage im Kursverlauf wird vertauscht. Damit frisst der Zufallshändler
    /// denselben Trend und dieselben Gebühren wie der Lerner.</para>
    ///
    /// <para><b>Wie die Gebühren gleich gemacht werden.</b> Der Lerner steigt über mehrere Stufen
    /// ein und zahlt deshalb mehr Einzelgebühren als ein Händler, der eine Spanne in einem Stück
    /// kauft. Darum bekommt der Zufallshändler nicht „die normale Gebühr“, sondern genau den
    /// Gebührenbetrag des Lerners, gleichmäßig auf seine Spannen verteilt. Sonst gewänne er allein
    /// dadurch, dass er seltener handelt – und das wäre kein Vergleich, sondern ein anderer Test.</para>
    ///
    /// <para><b>Wie der Einsatz gleich gemacht wird.</b> Mit jeder Spanne wandert der Anteil mit, den der Lerner
    /// darin Takt für Takt im Markt hatte. Bis zum 27.12.2026 steckte der Zufallshändler jedes Mal sofort alles
    /// Geld hinein, der Lerner aber nur Stufe für Stufe; bei steigenden Kursen gewann er schon dadurch.</para>
    /// </summary>
    private object? ZufallsVergleich(IReadOnlyList<Kerze> kerzen, int von, int bis, double start, double[] anteile,
        List<(int Ein, int Aus)> spannen, double gebuehrenGesamt, double agentEndwert)
    {
        // Ohne Spanne gibt es nichts zu vergleichen: Wer nie im Markt war, hat kein Kaufverhalten,
        // das man beurteilen könnte. Das ist keine Panne, sondern eine eigene Auskunft.
        if (spannen.Count == 0 || bis - von < 8) return null;

        // ── Zu wenige Spannen: Der Test wäre zwar rechenbar, aber er LÖGE ──
        // Bei einer einzigen Marktzeit-Spanne gibt es nur zwei Arten, sie und ihre beiden Lücken
        // umzustellen. Die 200 Proben liefern dann 200 Kopien von zwei Ergebnissen, und daraus
        // „p = 1,00, 0. Perzentil“ zu machen, täuscht eine Gewissheit vor, die auf zwei Fällen
        // beruht. Genau das stand im ersten DAX-Lauf bei acht von vierundzwanzig Wertpapieren –
        // darunter eines der beiden, die „bestanden“ hatten.
        //
        // Ab vier Spannen gibt es 4! × 5! = 2880 Anordnungen; damit sind 200 Proben eine echte
        // Stichprobe und kein Abzählen von zwei Fällen.
        if (spannen.Count < 4)
            return new
            {
                zuWenig = true,
                segmente = spannen.Count,
                satz = $"Der Lerner war im Prüfteil nur {spannen.Count}-mal im Markt. Für den "
                    + "Zufallstest ist das zu wenig: Bei so wenigen Zeitabschnitten gibt es nur eine "
                    + "Handvoll Arten, sie umzustellen – ein Perzentil daraus wäre eine Scheingenauigkeit. "
                    + "Ab vier Marktzeiten rechnet er wieder.",
            };

        // Die Abschnitte, aus denen der Prüfteil besteht: abwechselnd draußen und drinnen.
        // Beide Längenlisten werden gleich getrennt gemischt und wieder abwechselnd ausgelegt –
        // so bleiben Anzahl und Dauer erhalten, nur die Lage ändert sich.
        var drin = spannen.Select(x => (x.Ein, Lang: Math.Max(1, x.Aus - x.Ein))).ToList();
        var draussen = new List<(int Ein, int Lang)>();
        var vorher = von;
        foreach (var (ein, aus) in spannen)
        {
            draussen.Add((vorher, Math.Max(0, ein - vorher)));
            vorher = aus;
        }
        draussen.Add((vorher, Math.Max(0, bis - 1 - vorher)));

        // Gebühr je Seite, so dass der Zufallshändler in der Summe genau so viel zahlt wie der Lerner.
        var jeSeite = spannen.Count > 0 ? gebuehrenGesamt / (2.0 * spannen.Count) : 0;

        // Fester Samen: Zwei Läufe mit denselben Zahlen sollen dasselbe Urteil ergeben. Ein
        // Perzentil, das bei jedem Neuladen wackelt, ist wertlos – man würde so lange neu rechnen,
        // bis es gefällt, und hätte damit genau die Überanpassung eingebaut, die der Test aufdecken
        // soll.
        var wuerfel = new Random(20261225);
        var ergebnisse = new double[ZufallsProben];
        for (var p = 0; p < ZufallsProben; p++)
        {
            var d1 = drin.ToArray();
            var d0 = draussen.ToArray();
            Mischen(d1, wuerfel);
            Mischen(d0, wuerfel);

            var geld = start;
            var i = von;
            // Ein Abschnitt des Lerners an der Stelle i: derselbe Anteil im Markt, aber die Kurse von hier.
            void Abschnitt((int Ein, int Lang) teil)
            {
                for (var t = 0; t < teil.Lang && i < bis - 1; t++, i++)
                    if (kerzen[i].Close > 0 && kerzen[i + 1].Close > 0)
                        geld *= 1 + anteile[teil.Ein + t - von] * (kerzen[i + 1].Close / kerzen[i].Close - 1);
            }
            for (var k = 0; k < d0.Length; k++)
            {
                Abschnitt(d0[k]);
                if (k >= d1.Length) continue;
                geld -= jeSeite;
                Abschnitt(d1[k]);
                geld -= jeSeite;
            }
            ergebnisse[p] = geld;
        }

        Array.Sort(ergebnisse);
        var schlechter = ergebnisse.Count(x => x < agentEndwert);
        var besser = ergebnisse.Count(x => x > agentEndwert);
        var mittel = ergebnisse.Average();
        var streuung = ergebnisse.Length > 1
            ? Math.Sqrt(ergebnisse.Sum(x => (x - mittel) * (x - mittel)) / (ergebnisse.Length - 1))
            : 0;
        // Der p-Wert zählt den Lerner selbst mit (+1 im Nenner): Er ist eine Probe unter vielen,
        // und ohne das wäre bei null besseren Zufallsläufen p = 0 – eine Gewissheit, die 200 Proben
        // nicht hergeben können.
        var pWert = (besser + 1.0) / (ZufallsProben + 1.0);

        return new
        {
            proben = ZufallsProben,
            segmente = spannen.Count,
            marktzeit = Math.Round(100.0 * drin.Sum(x => x.Lang) / Math.Max(1, bis - 1 - von), 1),
            schlechter,
            besser,
            perzentil = Math.Round(100.0 * schlechter / ZufallsProben, 1),
            pWert = Math.Round(pWert, 4),
            mittelErtrag = start > 0 ? Math.Round((mittel / start - 1) * 100, 2) : 0,
            streuung = start > 0 ? Math.Round(streuung / start * 100, 2) : 0,
            agentErtrag = start > 0 ? Math.Round((agentEndwert / start - 1) * 100, 2) : 0,
            bestErtrag = start > 0 ? Math.Round((ergebnisse[^1] / start - 1) * 100, 2) : 0,
            schlechtErtrag = start > 0 ? Math.Round((ergebnisse[0] / start - 1) * 100, 2) : 0,
            urteil = ZufallsUrteil(pWert, schlechter),
        };
    }

    /// <summary>
    /// <b>Die Datenlage.</b> Die Frage vor allen anderen: Hatte der Lerner überhaupt genug Stoff?
    ///
    /// <para>Die Q-Tabelle hat <see cref="BoersenQAgent.Lagen"/> = 360 Fächer (5 Trendklassen × 3
    /// Schwankungsklassen × 3 Kurslagen × 2 × 4 Gewinnklassen). Jedes Fach muss mehrfach besucht
    /// werden, bevor darin etwas anderes steht als Rauschen. Zwei Jahre im Tagestakt sind aber nur
    /// rund 500 Börsentage, davon etwa 340 im Lernteil – <b>weniger als eine Beobachtung je
    /// Fach</b>. Im Fünf-Tage-Takt sind es 68.</para>
    ///
    /// <para>Das ist keine Feinheit, sondern der Grund, warum ein Lernteil von +90 Prozent und ein
    /// Prüfteil von −10 Prozent nebeneinander stehen können: Mit mehr freien Fächern als
    /// Beobachtungen lässt sich jede Vergangenheit perfekt nachzeichnen und keine Zukunft treffen.
    /// Gezählt werden deshalb die <b>tatsächlich besuchten</b> Fächer, nicht alle 360 – der Markt
    /// besucht sie nie gleichmäßig, und die ehrlichere Zahl ist die kleinere.</para>
    /// </summary>
    private static object Datenlage(int lernTakte, int lernLagen, int pruefTakte, string taktName)
    {
        var jeLage = lernLagen > 0 ? (double)lernTakte / lernLagen : 0;
        // Die Schwellen sind Faustwerte und als solche benannt: Unter 3 Besuchen je Fach ist eine
        // Q-Tabelle Rauschen, ab etwa 10 fängt sie an, etwas zu tragen. Genauer geht es nicht, weil
        // es davon abhängt, wie ungleich der Markt die Fächer besucht.
        var stufe = jeLage switch { < 3 => "schlecht", < 10 => "duenn", _ => "gut" };
        return new
        {
            lernTakte,
            pruefTakte,
            lagen = lernLagen,
            moeglich = BoersenQAgent.LagenMoeglich(BoersenTief.An),
            jeLage = Math.Round(jeLage, 2),
            stufe,
            satz = stufe switch
            {
                "schlecht" => $"Der Lernteil hat {lernTakte} Takte und der Lerner hat darin "
                    + $"{lernLagen} verschiedene Marktlagen gesehen – das sind {jeLage:0.0} "
                    + "Beobachtungen je Lage. Damit kann er nichts gelernt haben: Er hat mehr Fächer "
                    + "zum Füllen als Beobachtungen zum Hineinlegen, und was er dann tut, ist "
                    + "Auswendiglernen der Vergangenheit, nicht Lernen. Ein hoher Lernteil bei "
                    + "schwachem Prüfteil ist in dieser Lage kein Zufall, sondern die Regel.",
                "duenn" => $"Der Lernteil hat {lernTakte} Takte auf {lernLagen} gesehene Marktlagen, "
                    + $"also {jeLage:0.0} Beobachtungen je Lage. Das ist dünn. Ein Teil der Tabelle "
                    + "steht auf ein oder zwei Beobachtungen – die tragen nicht.",
                _ => $"Der Lernteil hat {lernTakte} Takte auf {lernLagen} gesehene Marktlagen, also "
                    + $"{jeLage:0.0} Beobachtungen je Lage. Das reicht, damit die Tabelle mehr ist "
                    + "als Rauschen.",
            },
            // Was konkret hülfe – gerechnet, nicht geraten. Ziel sind 10 Beobachtungen je Lage.
            noetig = lernLagen > 0 ? (int)Math.Ceiling(lernLagen * 10.0) : 0,
            taktName,
        };
    }

    private static void Mischen<T>(T[] feld, Random r)
    {
        for (var i = feld.Length - 1; i > 0; i--)
        {
            var j = r.Next(i + 1);
            (feld[i], feld[j]) = (feld[j], feld[i]);
        }
    }

    private static string ZufallsUrteil(double p, int schlechter) => p switch
    {
        <= 0.05 => $"Der Lerner schlug {schlechter} von {ZufallsProben} Zufallshändlern mit genau "
            + "derselben Marktzeit. So etwas kommt zufällig in weniger als einem von zwanzig Fällen "
            + "vor – die Zeitpunkte haben hier etwas getaugt.",
        <= 0.20 => $"Der Lerner schlug {schlechter} von {ZufallsProben} Zufallshändlern. Das reicht "
            + "für einen Hinweis, nicht für einen Beweis: Jeder fünfte reine Zufallslauf schafft das "
            + "auch. Rechne ihn über andere Zeiträume nach, bevor du darauf setzt.",
        <= 0.80 => $"Der Lerner lag im Mittelfeld – {schlechter} von {ZufallsProben} Zufallshändlern "
            + "waren schlechter, der Rest besser. Was er verdient oder verloren hat, kam aus der "
            + "Marktzeit, nicht aus den Zeitpunkten. Dasselbe Geld hätte man mit gewürfelten "
            + "Einstiegen genauso verdient.",
        _ => $"Der Lerner lag HINTER dem Zufall: Nur {schlechter} von {ZufallsProben} gewürfelten "
            + "Händlern waren schlechter als er. Seine Zeitpunkte waren also schlechter als keine "
            + "Zeitpunkte – das ist ein Befund gegen diese Einstellung, nicht bloß ein schwacher für sie.",
    };

    /// <summary>
    /// <b>B – Die Gebühren-Schmerzgrenze.</b> Derselbe Prüfteil, derselbe Lerner, dieselben
    /// Entscheidungen – nur die Gebühr wird verändert. Gesucht ist die Stelle, an der der Vorsprung
    /// gegenüber „nur halten“ auf null fällt.
    ///
    /// <para>Das beantwortet eine Frage, die sonst offenbleibt: Ist ein schwaches Ergebnis knapp
    /// oder hoffnungslos? Ein Vorsprung, der erst bei 50 Cent je Handel kippt, ist etwas anderes als
    /// einer, der bis 20 Euro trägt – auch wenn beide heute dieselbe Zahl zeigen.</para>
    ///
    /// <para><b>Was hier bewusst NICHT geschieht:</b> Der Lerner wird nicht neu gelernt. Seine
    /// Tabellen entstanden unter der echten Gebühr und bleiben, wie sie sind. Die Frage lautet
    /// „was kostet dieses Verhalten bei anderen Gebühren“, nicht „wie verhielte er sich, wenn
    /// Handeln billiger wäre“ – das wäre eine andere, viel teurere Rechnung.</para>
    /// </summary>
    private object? GebuehrenGrenze(Func<Func<double, double>, (double Ertrag, double Halten)> laufen,
        double echteGebuehr)
    {
        // Feste Beträge je Handel, von geschenkt bis unbezahlbar. Bewusst absolute Beträge und
        // keine Prozente: Eine Mindestgebühr ist genau das, und sie ist der Grund, warum kleine
        // Handel teuer sind.
        double[] stufenleiter = [0, 0.5, 1, 2, 3, 5, 7.5, 10, 15, 20, 30, 50];
        var punkte = new List<(double Gebuehr, double Ertrag, double Halten, double Vorsprung)>();
        foreach (var g in stufenleiter)
        {
            var (ertrag, halten) = laufen(_ => g);
            punkte.Add((g, Math.Round(ertrag, 2), Math.Round(halten, 2), Math.Round(ertrag - halten, 2)));
        }

        // Die Schmerzgrenze: der letzte Betrag, bei dem der Vorsprung noch über null liegt, linear
        // zwischen den beiden umschließenden Punkten geschätzt.
        double? grenze = null;
        for (var i = 1; i < punkte.Count; i++)
        {
            var a = punkte[i - 1];
            var b = punkte[i];
            if (a.Vorsprung > 0 && b.Vorsprung <= 0)
            {
                var spanne = a.Vorsprung - b.Vorsprung;
                grenze = Math.Round(spanne > 0
                    ? a.Gebuehr + (b.Gebuehr - a.Gebuehr) * (a.Vorsprung / spanne)
                    : a.Gebuehr, 2);
                break;
            }
        }

        return new
        {
            echteGebuehr = Math.Round(echteGebuehr, 2),
            grenze,
            traegtImmer = punkte[^1].Vorsprung > 0,
            traegtNie = punkte[0].Vorsprung <= 0,
            punkte = punkte.Select(x => new
            {
                gebuehr = x.Gebuehr, ertrag = x.Ertrag, halten = x.Halten, vorsprung = x.Vorsprung,
            }),
        };
    }
}
