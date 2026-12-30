namespace Karteikarten_WebApp.Services.Boerse;

// Der gemeinsame Lerner: EINE Q-Tabelle für alle Wertpapiere eines Index. Nur der Rechenkern –
// Kurse und Ausgabe stehen in BoersenSpielMitlauf.cs.
// Gelernt wird seit dem 30.12.2026 nicht mehr (die Index-Reihe ist entfernt), nur noch weitergespielt, was schon gespeichert ist.
//
// ───── Warum gemeinsam ─────
// Vierzig einzelne Lerner hatten im DAX-40-Lauf vom 25.12.2026 im Schnitt +21 % im Lernteil und
// −3 % im Prüfteil: Jeder hatte die Eigenheiten seiner einen Aktie auswendig gelernt. Eine Regel,
// die für alle zugleich gelten muss, kann das viel schlechter.
//
// ───── Drei Abschnitte statt zwei, geschnitten nach DATUM ─────
//   Lernen (50 %)       – hier entsteht die Tabelle
//   Auswahl (25 %)      – hier wird unter wenigen Einstellungen gewählt
//   Endprüfung (25 %)   – läuft genau einmal, mit der gewählten Einstellung
// Der Schnitt liegt für alle Papiere am selben Zeitpunkt. Schnitte man nach Anzahl der Takte, sähe
// die Tabelle über ein Papier schon Tage, die bei einem anderen noch Prüfung sind – und Aktien
// eines Index bewegen sich gemeinsam, das wäre ein Blick in die Zukunft.
public static class BoersenGemeinsamLerner
{
    /// <summary>Ein Wertpapier mit seinen Kursen und den Grenzen der drei Abschnitte (Taktnummern).</summary>
    public sealed record Papier(string Symbol, IReadOnlyList<Kerze> Kerzen, int Von, int AuswahlAb, int EndeAb);

    public readonly record struct Einstellung(int Weitblick, int MindestHalten);

    /// <summary>Was die Tabelle bei einem Papier in einem Abschnitt erreicht hat.</summary>
    public sealed record Lauf(double Ertrag, double Halten, double GebuehrAnteil, int Handel, double Rueckschlag,
        double Marktzeit, double Unbekannt, bool[] Drin, double[] Schritte)
    {
        /// <summary>
        /// Was die Zeitpunkte wert waren, nach Gebühren: Kursgewinn im Markt minus das, was dieselbe
        /// Marktzeit im Schnitt gebracht hätte. Danach wird ausgewählt und NICHT nach dem Ertrag –
        /// sonst gewänne in einem steigenden Markt immer die Einstellung, die am längsten drin ist.
        /// </summary>
        public double Vorsprung => Verschoben(this, 0) - Marktzeit / 100 * Schritte.Sum() - GebuehrAnteil;
    }

    private const int Verschiebungen = 500;

    /// <summary>
    /// Eine eingefrorene Tabelle ab <c>EndeAb</c> weiterspielen; gelernt und gewählt wird nichts mehr.
    /// Der Zufallstest läuft nur auf Wunsch und nur auf den Takten von <c>EndeAb</c> bis <c>AuswahlAb</c>.
    /// </summary>
    public static (Lauf[] Laeufe, double? PWert) Mitlaufen(IReadOnlyList<Papier> papiere, IReadOnlyList<BoersenGrenzen> grenzen,
        BoersenQModell tabelle, Einstellung e, double start, Func<double, double> gebuehr, bool mitTest)
    {
        var grund = papiere.Select((p, n) => Einteilen(p, grenzen[n])).ToArray();
        var laeufe = papiere.Select((p, n) => Spielen(p, grund[n], tabelle, p.EndeAb, p.Kerzen.Count, e, start, gebuehr)).ToArray();
        if (!mitTest) return (laeufe, null);
        var fenster = papiere.Select((p, n) => (p, n)).Where(x => x.p.AuswahlAb - x.p.EndeAb >= 2)
            .Select(x => Spielen(x.p, grund[x.n], tabelle, x.p.EndeAb, x.p.AuswahlAb, e, start, gebuehr)).ToArray();
        return (laeufe, fenster.Length > 0 ? GruppenTest(fenster).PWert : null);
    }

    private static BoersenGrundlage Einteilen(Papier p, BoersenGrenzen g)
    {
        var klassen = new int[p.Kerzen.Count];
        var bewegung = new double[p.Kerzen.Count];
        for (var i = 0; i < klassen.Length; i++)
            (klassen[i], bewegung[i]) = BoersenLernAgent.Merkmale(p.Kerzen, i) is double[] m ? (g.Klasse(m), m[3]) : (-1, -1);
        return new BoersenGrundlage { Klassen = klassen, Grenzen = g, Bewegung = bewegung };
    }

    /// <summary>
    /// Ein Abschnitt mit fertiger Tabelle: immer ganz drin oder ganz draußen, genau wie beim Lernen.
    /// Gekauft wird mit dem Geld, das gerade da ist – auch nach einem Verlust.
    /// </summary>
    private static Lauf Spielen(Papier p, BoersenGrundlage g, BoersenQModell m, int von, int bis,
        Einstellung e, double start, Func<double, double> gebuehr)
    {
        var k = p.Kerzen;
        var laenge = Math.Max(0, bis - von - 1);
        var drin = new bool[laenge];
        var schritte = new double[laenge];
        double geld = start, stueck = 0, einstand = 0, gebuehren = 0, spitze = start, rueck = 0;
        int handel = 0, unbekannt = 0, gekauftAm = 0;
        for (var i = von; i < bis; i++)
        {
            var kurs = k[i].Close;
            if (kurs <= 0) continue;
            var haelt = stueck > 0;
            var (zug, fremd) = BoersenQAgent.HandlungMitKenntnis(m, g, i, haelt, haelt ? (kurs / einstand - 1) * 100 : 0);
            if (fremd) unbekannt++;
            // Auf dem letzten Takt wird nichts mehr eröffnet – der Kauf kostete nur noch Gebühr.
            if (zug == 1 && !haelt && i < bis - 1)
            {
                var geb = gebuehr(geld);
                if (geld > geb)
                {
                    stueck = (geld - geb) / kurs;
                    einstand = geld / stueck;
                    geld = 0; gebuehren += geb; handel++; gekauftAm = i;
                }
            }
            else if (zug == 2 && haelt && i - gekauftAm >= e.MindestHalten)
            {
                var brutto = stueck * kurs;
                var geb = Math.Min(brutto, gebuehr(brutto));
                geld = brutto - geb; stueck = 0; gebuehren += geb; handel++;
            }
            var wert = geld + stueck * kurs;
            spitze = Math.Max(spitze, wert);
            rueck = Math.Max(rueck, (spitze - wert) / spitze * 100);
            if (i < bis - 1)
            {
                drin[i - von] = stueck > 0;
                schritte[i - von] = k[i + 1].Close > 0 ? Math.Log(k[i + 1].Close / kurs) * 100 : 0;
            }
        }
        var ende = geld + stueck * k[bis - 1].Close;
        var halten = (start - gebuehr(start)) / k[von].Close * k[bis - 1].Close;
        return new Lauf((ende / start - 1) * 100, (halten / start - 1) * 100, gebuehren / start * 100, handel, rueck,
            laenge > 0 ? 100.0 * drin.Count(x => x) / laenge : 0, 100.0 * unbekannt / Math.Max(1, bis - von), drin, schritte);
    }

    /// <summary>Kursgewinn (logarithmisch, Prozent), wenn dieselben Marktzeiten um diesen Bruchteil
    /// des Abschnitts verschoben lägen; was hinten herausfällt, kommt vorn wieder herein.</summary>
    private static double Verschoben(Lauf l, double bruchteil)
    {
        var n = l.Drin.Length;
        var versatz = (int)(bruchteil * n);
        var summe = 0.0;
        for (var i = 0; i < n; i++) if (l.Drin[(i + versatz) % n]) summe += l.Schritte[i];
        return summe;
    }

    /// <summary>
    /// Ein Zufallstest für die ganze Gruppe: Alle Marktzeiten werden um DENSELBEN Bruchteil
    /// verschoben. Marktzeit, Haltedauern und Gebühren bleiben gleich, nur die Zeitpunkte stimmen
    /// nicht mehr. Gemeinsam verschoben wird, weil die Aktien eines Index zusammen steigen und
    /// fallen: Vierzig einzeln gewürfelte Tests täten so, als wären es vierzig unabhängige Belege.
    /// </summary>
    private static (double PWert, double Echt, double Zufall) GruppenTest(Lauf[] laeufe)
    {
        var echt = laeufe.Average(l => Verschoben(l, 0));
        var proben = Enumerable.Range(0, Verschiebungen)
            .Select(s => 0.02 + 0.96 * s / (Verschiebungen - 1.0))
            .Select(f => laeufe.Average(l => Verschoben(l, f))).ToArray();
        return ((proben.Count(x => x >= echt - 1e-9) + 1.0) / (Verschiebungen + 1.0), echt, proben.Average());
    }
}
