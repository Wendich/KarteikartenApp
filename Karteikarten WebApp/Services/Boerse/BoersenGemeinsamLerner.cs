namespace Karteikarten_WebApp.Services.Boerse;

// Der gemeinsame Lerner: EINE Q-Tabelle für alle Wertpapiere eines Index. Nur der Rechenkern –
// Kurse holen, Fortschritt und Ausgabe stehen in BoersenSpielGemeinsam.cs.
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

    public sealed record Ergebnis(Einstellung Gewaehlt, (Einstellung E, double Vorsprung)[] Auswahl,
        Lauf[] Laeufe, BoersenQModell Tabelle, BoersenGrenzen[] Grenzen, double JeLage, double PWert, double Zeitpunkte, double ZeitpunkteZufall);

    /// <summary>Bewusst wenige: Jede weitere Einstellung ist ein weiteres Los in der Lotterie.</summary>
    public static readonly Einstellung[] Kandidaten =
        [new(20, 0), new(20, 10), new(20, 40), new(80, 0), new(80, 10), new(80, 40)];

    private const int Durchgaenge = 30, Verschiebungen = 500;

    public static Ergebnis Rechnen(IReadOnlyList<Papier> papiere, double start, Func<double, double> gebuehr, int kerne = 6)
    {
        var anteil = Math.Clamp(gebuehr(start) / start, 0, 0.05);
        var art = new ParallelOptions { MaxDegreeOfParallelism = kerne };

        // ── Auswahl: gelernt nur auf dem ersten Abschnitt, verglichen auf dem zweiten ──
        var frueh = papiere.Select(p => Einteilen(p, p.AuswahlAb)).ToArray();
        var weiten = Kandidaten.Select(x => x.Weitblick).Distinct().ToArray();
        var tabellen = new BoersenQModell[weiten.Length];
        Parallel.For(0, weiten.Length, art, w => tabellen[w] = Lernen(papiere, frueh, p => p.AuswahlAb, weiten[w], anteil));
        var auswahl = Kandidaten.Select(k =>
        {
            var m = tabellen[Array.IndexOf(weiten, k.Weitblick)];
            return (E: k, Vorsprung: papiere.Select((p, n) =>
                Spielen(p, frueh[n], m, p.AuswahlAb, p.EndeAb, k, start, gebuehr).Vorsprung).Average());
        }).ToArray();
        var beste = auswahl.MaxBy(x => x.Vorsprung).E;

        // ── Endprüfung: neu gelernt auf den ersten beiden Abschnitten, dann ein einziger Lauf ──
        var spaet = papiere.Select(p => Einteilen(p, p.EndeAb)).ToArray();
        var tabelle = Lernen(papiere, spaet, p => p.EndeAb, beste.Weitblick, anteil);
        var laeufe = papiere.Select((p, n) =>
            Spielen(p, spaet[n], tabelle, p.EndeAb, p.Kerzen.Count, beste, start, gebuehr)).ToArray();

        var (pWert, echt, zufall) = GruppenTest(laeufe);
        var beobachtungen = papiere.Sum(p => (double)(p.EndeAb - p.Von));
        return new Ergebnis(beste, auswahl, laeufe, tabelle, [.. spaet.Select(g => g.Grenzen)],
            tabelle.Lagen > 0 ? beobachtungen / tabelle.Lagen : 0, pWert, echt, zufall);
    }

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

    /// <summary>
    /// Die Marktlagen eines Papiers. Die Klassengrenzen kommen nur aus Kursen VOR
    /// <paramref name="bis"/> – wie bewegt ein Papier „normalerweise“ ist, darf nicht aus dem
    /// Abschnitt stammen, der erst noch geprüft wird.
    /// </summary>
    private static BoersenGrundlage Einteilen(Papier p, int bis) =>
        Einteilen(p, BoersenQAgent.Grundlagen(p.Kerzen.Take(bis).ToList()).Grenzen);

    private static BoersenGrundlage Einteilen(Papier p, BoersenGrenzen g)
    {
        var klassen = new int[p.Kerzen.Count];
        var bewegung = new double[p.Kerzen.Count];
        for (var i = 0; i < klassen.Length; i++)
            (klassen[i], bewegung[i]) = BoersenLernAgent.Merkmale(p.Kerzen, i) is double[] m ? (g.Klasse(m), m[3]) : (-1, -1);
        return new BoersenGrundlage { Klassen = klassen, Grenzen = g, Bewegung = bewegung };
    }

    /// <summary>
    /// Eine Tabelle aus allen Papieren. Zwei Unterschiede zu <see cref="BoersenQAgent.Lernen"/>:
    /// <para><b>Die Lernrate sinkt mit der Zahl der Besuche.</b> Bei festen 0,1 zählen praktisch nur
    /// die letzten zehn Fälle je Lage – vierzigmal so viele Daten wären wirkungslos.</para>
    /// <para><b>Belohnt wird in der üblichen Bewegung des Papiers</b> statt in Prozent. Sonst
    /// bestimmten die drei wildesten Aktien, was die Tabelle über alle vierzig sagt.</para>
    /// </summary>
    private static BoersenQModell Lernen(IReadOnlyList<Papier> papiere, BoersenGrundlage[] grund,
        Func<Papier, int> bis, int weitblick, double anteil)
    {
        var q = new double[BoersenQAgent.Lagen, BoersenQAgent.Aktionen];
        var zuege = new int[BoersenQAgent.Lagen, BoersenQAgent.Aktionen];
        var abzinsung = BoersenQAgent.AbzinsungAus(weitblick);
        var zufall = new Random(12345);
        var reihenfolge = Enumerable.Range(0, papiere.Count).ToArray();
        var gebuehrLog = Math.Log(1 - anteil) * 100;
        var schritte = 0;

        for (var runde = 0; runde < Durchgaenge; runde++)
        {
            var neugier = 0.35 + (0.03 - 0.35) * runde / (Durchgaenge - 1.0);
            zufall.Shuffle(reihenfolge);
            foreach (var n in reihenfolge)
            {
                var k = papiere[n].Kerzen;
                var g = grund[n];
                var mass = g.Schwankung > 0 ? 1 / g.Schwankung : 1;
                var haelt = false;
                double einstand = 0;
                // Der letzte Schritt endet auf dem letzten Takt des Abschnitts, nicht dahinter.
                for (var i = papiere[n].Von; i < bis(papiere[n]) - 1; i++)
                {
                    double kurs = k[i].Close, naechster = k[i + 1].Close;
                    if (kurs <= 0 || naechster <= 0) continue;
                    if (BoersenQAgent.Lage(g, i, haelt, haelt ? (kurs / einstand - 1) * 100 : 0) is not int lage) continue;
                    var zug = zufall.NextDouble() < neugier ? zufall.Next(BoersenQAgent.Aktionen) : Beste(q, lage);

                    var lohn = 0.0;
                    if (zug == 1 && !haelt) { haelt = true; einstand = kurs * (1 + anteil); lohn = gebuehrLog; }
                    else if (zug == 2 && haelt) { haelt = false; lohn = gebuehrLog; }
                    if (haelt) lohn += Math.Log(naechster / kurs) * 100;

                    var zukunft = BoersenQAgent.Lage(g, i + 1, haelt, haelt ? (naechster / einstand - 1) * 100 : 0)
                        is int nl ? q[nl, Beste(q, nl)] : 0;
                    var rate = Math.Max(0.001, 1 / Math.Pow(1 + ++zuege[lage, zug], 0.65));
                    q[lage, zug] += rate * (lohn * mass + abzinsung * zukunft - q[lage, zug]);
                    schritte++;
                }
            }
        }

        var besuche = new int[BoersenQAgent.Lagen];
        for (var l = 0; l < besuche.Length; l++) besuche[l] = zuege[l, 0] + zuege[l, 1] + zuege[l, 2];
        return new BoersenQModell
        {
            Q = q, Besuche = besuche, Episoden = Durchgaenge, Schritte = schritte, Lagen = besuche.Count(b => b > 0),
        };
    }

    private static int Beste(double[,] q, int lage)
    {
        var b = 0;
        for (var a = 1; a < BoersenQAgent.Aktionen; a++) if (q[lage, a] > q[lage, b]) b = a;
        return b;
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
