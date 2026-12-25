namespace Karteikarten_WebApp.Services.Boerse;

// Die Stufen und der Teilverkauf – eine Stelle für alle, die handeln oder Handel durchrechnen:
// Motor und Probelauf (BoersenSpielAgent, BoersenSpielProbelauf), Schnell-Training
// (BoersenSpielTraining, BoersenKorbLauf), Antrainieren und die Mischer.
//
// Vorher stand dieselbe Regel an sieben Stellen. Solange sie überall gleich lautet, misst das
// Training dasselbe Verhalten, das der Agent später zeigt; sobald eine Stelle abweicht, stimmt die
// Zahl aus dem Training nicht mehr – und man sieht es ihr nicht an.
public static class BoersenStufen
{
    /// <summary>
    /// Wie viele Stufen nach einem <b>Teilverkauf</b> noch als gezogen gelten. Gezählt wird das
    /// Geld, das noch drinsteckt: so viele Stufen, wie es füllt, angebrochene zählen ganz.
    ///
    /// <para>Abrunden wäre falsch: Aus vier Stufen werden nach 30 Prozent Verkauf 2,8 – abgerundet
    /// zwei, also dürfte er zwei nachkaufen und stünde bei 4,8 Stufen. Über mehrere Runden wächst
    /// das auf über sechs, und „höchstens so viel im Markt“ stimmt nicht mehr. Einfach die Stufen
    /// stehen zu lassen wäre aber genauso falsch: Dann könnte er nach dem ersten Teilverkauf nie
    /// wieder nachkaufen.</para>
    /// </summary>
    /// <param name="jeStufe">Der vorgesehene Einsatz je Stufe, Gebühr eingeschlossen.</param>
    public static int NachVerkauf(int stufe, double kostenVorher, double kostenRest, double jeStufe)
    {
        if (stufe <= 0 || kostenRest <= 0) return 0;
        // Sätze können einen eigenen Einsatz nennen („für 500 Euro“) – dann ist eine Stufe so groß
        // wie das, was sie im Schnitt wirklich gekostet hat.
        var einheit = Math.Max(jeStufe, kostenVorher / stufe);
        if (einheit <= 0) return stufe;
        // Die 0,05 fangen Rundung und den kleinen Kursunterschied bis zur Ausführung ab.
        return Math.Clamp((int)Math.Ceiling(kostenRest / einheit - 0.05), 1, stufe);
    }

    /// <summary>
    /// Wie viel Prozent des Bestands wirklich verkauft werden. Bliebe ein Rest liegen, der einen
    /// eigenen Verkauf nicht mehr wert ist (unter einem Zwanzigstel einer Stufe), geht alles raus.
    /// Sonst halbiert ein Verkaufsanteil von 50 Prozent den Bestand endlos weiter, und jeder dieser
    /// Mini-Verkäufe kostet die volle feste Gebühr.
    /// </summary>
    public static double Anteil(double menge, double anteilPct, double kurs, double jeStufe)
    {
        var anteil = Math.Clamp(anteilPct, 1, 100);
        return menge * (1 - anteil / 100) * kurs < Math.Max(1, jeStufe / 20) ? 100 : anteil;
    }
}
