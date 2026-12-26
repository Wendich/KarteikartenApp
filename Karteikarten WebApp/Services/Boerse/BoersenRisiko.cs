namespace Karteikarten_WebApp.Services.Boerse;

// „Bestand nach Risiko“: bestimmt nicht WANN, sondern WIE VIEL gehalten wird. Nur der Rechenkern –
// Abruf und Ausgabe stehen in BoersenSpielRisiko.cs, der laufende Agent (Art „risiko“) in
// BoersenSpielAgent.cs. Alle drei benutzen dieselben Regeln von hier.
//
// ───── Warum es das gibt ─────
// Die Messung in benchmarks/07-zielbestand (26.12.2026) hat gezeigt, dass die Kaufzeitpunkte des
// Q-Lerners von Zufall nicht zu unterscheiden sind. Kursrichtungen ließen sich dort nicht
// vorhersagen – die Schwankung eines Papiers dagegen ist recht beständig. Also wird nur sie benutzt:
//
//     Zielbestand = verkraftbarer Einbruch / (Faktor × Jahresschwankung), höchstens 100 %
//
// ───── Was das nicht kann ─────
// Es findet keine guten Zeitpunkte und schlägt „nur halten“ beim Ertrag gewöhnlich nicht. Und der
// Einbruch ist eine Richtgröße, keine Garantie: Ein Kurssprung über Nacht fragt nicht nach ihr.
public static class BoersenRisiko
{
    /// <summary>
    /// Wie viele Jahresschwankungen ein schlimmer Einbruch innerhalb eines Jahres groß ist. Geeicht
    /// in benchmarks/07-zielbestand (Aufruf „risiko“): kleinster Wert, bei dem 2007–2016 höchstens
    /// jedes zehnte Jahr die Grenze riss; geprüft auf 2017–2025.
    /// </summary>
    public const double Faktor = 2.0;
    /// <summary>So viele Tageskerzen braucht die Schwankungsschätzung.</summary>
    public const int Vorlauf = 120;
    /// <summary>Umgeschichtet wird erst, wenn der Bestand um diesen Teil des Ziels daneben liegt.</summary>
    public const double Band = 0.25;

    /// <summary>
    /// Die Jahresschwankung nach jeder Kerze (0,30 = 30 Prozent), nur aus Kerzen bis dorthin: ein
    /// schnelles und ein langsames Mittel, damit weder ein ruhiger Monat noch ein alter Crash allein zählt.
    /// </summary>
    public static double[] Schwankung(IReadOnlyList<Kerze> k)
    {
        var aus = new double[k.Count];
        if (k.Count < 2) return aus;
        // Börsentage je Jahr aus den Kerzen selbst: rund 252 bei Aktien, 365 bei Kryptowährungen
        var jeJahr = Math.Clamp((k.Count - 1) / Math.Max(1e-6, (k[^1].Ts - k[0].Ts) / 31_557_600), 200, 366);
        double kurz = 0, lang = 0;
        double ak = 1 - Math.Pow(.5, 1 / 20.0), al = 1 - Math.Pow(.5, 1 / 180.0);
        for (var i = 1; i < k.Count; i++)
        {
            var q = 0.0;
            if (k[i].Close > 0 && k[i - 1].Close > 0)
            {
                var r = Math.Clamp(Math.Log(k[i].Close / k[i - 1].Close), -.35, .35);
                q = r * r;
            }
            // Am Anfang das einfache Mittel, danach das gleitende – sonst hinge alles an der ersten Kerze.
            kurz += Math.Max(ak, 1.0 / i) * (q - kurz);
            lang += Math.Max(al, 1.0 / i) * (q - lang);
            aus[i] = Math.Max(.05, Math.Sqrt((.7 * kurz + .3 * lang) * jeJahr));
        }
        return aus;
    }

    /// <summary>Der Zielbestand als Anteil des Topfes (0 bis 1).</summary>
    public static double Ziel(double schwankung, double einbruchPct, double faktor = Faktor) =>
        schwankung > 0 ? Math.Clamp(einbruchPct / 100 / (faktor * schwankung), 0, 1) : 0;

    /// <summary>
    /// Wie viel jetzt zu kaufen (+) oder zu verkaufen (−) ist, in Spielwährung; 0 heißt: liegen lassen.
    /// Der erste Kauf darf 2 Prozent Gebühr kosten, jedes Umschichten danach nur ein halbes.
    /// </summary>
    public static double Auftrag(double topf, double bestand, double ziel, Func<double, double> gebuehr)
    {
        if (topf <= 0) return 0;
        var weg = ziel * topf - bestand;
        if (bestand > 0 && Math.Abs(weg) < Math.Max(Band * ziel, .05) * topf) return 0;
        if (weg > 0) weg = Math.Min(weg, topf - bestand);
        var betrag = Math.Abs(weg);
        return betrag >= 1 && gebuehr(betrag) <= betrag * (bestand > 0 ? .005 : .02) ? weg : 0;
    }

    public readonly record struct Lauf(double Ertrag, double Einbruch, int Handel, double Gebuehren, double Investiert);

    /// <summary>Spielt das Verfahren auf alten Kursen durch, von <paramref name="von"/> bis vor <paramref name="bis"/>.</summary>
    /// <param name="fest">Statt des Zielbestands einmal diesen Anteil kaufen und liegen lassen – der Vergleich.</param>
    public static Lauf Spielen(IReadOnlyList<Kerze> k, double[] schwankung, int von, int bis, double start,
        double einbruchPct, Func<double, double> gebuehr, double? fest = null, double faktor = Faktor)
    {
        double geld = start, menge = 0, spitze = start, dd = 0, geb = 0, zeit = 0;
        var handel = 0;
        for (var i = von; i < bis; i++)
        {
            var kurs = k[i].Close;
            if (kurs <= 0) continue;
            var auftrag = fest is double f ? (i == von ? f * start : 0)
                : Auftrag(geld + menge * kurs, menge * kurs, Ziel(schwankung[i], einbruchPct, faktor), gebuehr);
            if (auftrag != 0)
            {
                var g = gebuehr(Math.Abs(auftrag));
                // Beim Kauf steckt die Gebühr im Betrag, beim Verkauf geht sie vom Erlös ab
                menge += (auftrag > 0 ? auftrag - g : auftrag) / kurs;
                geld -= auftrag > 0 ? auftrag : auftrag + g;
                geb += g; handel++;
            }
            var wert = geld + menge * kurs;
            zeit += wert > 0 ? menge * kurs / wert : 0;
            spitze = Math.Max(spitze, wert);
            dd = Math.Max(dd, 1 - wert / spitze);
        }
        return new((geld + menge * k[bis - 1].Close) / start * 100 - 100, dd * 100, handel, geb, zeit / Math.Max(1, bis - von) * 100);
    }
}
