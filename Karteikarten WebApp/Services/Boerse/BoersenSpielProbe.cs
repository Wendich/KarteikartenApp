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
    /// </summary>
    private object? ZufallsVergleich(BoersenStand s, IReadOnlyList<Kerze> kerzen, int von, int bis,
        double start, double einsatz, int stufen, string typ,
        List<(int Ein, int Aus)> spannen, double gebuehrenGesamt, double agentEndwert)
    {
        // Ohne Spanne gibt es nichts zu vergleichen: Wer nie im Markt war, hat kein Kaufverhalten,
        // das man beurteilen könnte. Das ist keine Panne, sondern eine eigene Auskunft.
        if (spannen.Count == 0 || bis - von < 8) return null;

        // Die Abschnitte, aus denen der Prüfteil besteht: abwechselnd draußen und drinnen.
        // Beide Längenlisten werden gleich getrennt gemischt und wieder abwechselnd ausgelegt –
        // so bleiben Anzahl und Dauer erhalten, nur die Lage ändert sich.
        var drin = spannen.Select(x => Math.Max(1, x.Aus - x.Ein)).ToList();
        var draussen = new List<int>();
        var vorher = von;
        foreach (var (ein, aus) in spannen)
        {
            draussen.Add(Math.Max(0, ein - vorher));
            vorher = aus;
        }
        draussen.Add(Math.Max(0, bis - 1 - vorher));

        // Gebühr je Seite, so dass der Zufallshändler in der Summe genau so viel zahlt wie der Lerner.
        var jeSeite = spannen.Count > 0 ? gebuehrenGesamt / (2.0 * spannen.Count) : 0;
        var vollEinsatz = einsatz * stufen;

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
            for (var k = 0; k < d1.Length && i < bis - 1; k++)
            {
                i += k < d0.Length ? d0[k] : 0;                 // erst draußen warten
                if (i >= bis - 1) break;
                var ein = i;
                var aus = Math.Min(bis - 1, ein + d1[k]);        // dann so lange halten wie der Lerner
                if (aus <= ein) break;

                var kurs = kerzen[ein].Close;
                var summe = Math.Min(geld, vollEinsatz);
                if (summe <= jeSeite || kurs <= 0) { i = aus; continue; }
                // Dieselbe Stückelung wie im echten Lauf: Aktien ganzzahlig, Krypto in Bruchstücken.
                var stueck = AgentStueck(s, summe - jeSeite, kurs, typ);
                if (stueck <= 0) { i = aus; continue; }
                geld -= stueck * kurs + jeSeite;
                geld += stueck * kerzen[aus].Close - jeSeite;
                i = aus;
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
            marktzeit = Math.Round(100.0 * drin.Sum() / Math.Max(1, bis - 1 - von), 1),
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

    private static void Mischen(int[] feld, Random r)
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
