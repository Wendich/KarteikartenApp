namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Wie aus vielen durchgespielten Einstellungen <b>eine</b> gewählt wird.
///
/// <para>Die naive Antwort – „die mit dem höchsten Ertrag“ – ist der Grund, warum der Lernteil
/// prächtig aussieht und der Prüfteil anschließend nicht. Wer hunderte Einstellungen auf
/// denselben Kursen misst, findet immer eine beste, auch wenn keine etwas kann: Die Unterschiede
/// zwischen den vorderen Plätzen sind dann kein Können, sondern Zufall. Nimmt man trotzdem den
/// ersten Platz, übernimmt man genau diesen Zufall in die Zukunft.</para>
///
/// <para>Deshalb zwei Regeln, die hier zusammenstehen, weil beide Trainings sie brauchen:</para>
/// </summary>
internal static class BoersenWahl
{
    /// <summary>
    /// <b>Regel 1 – Rauschmarge.</b> Wie weit vorn ein Ergebnis liegen muss, damit der Vorsprung
    /// überhaupt etwas bedeutet: zwei Prozent des besten Ergebnisses, mindestens ein halber
    /// Prozentpunkt.
    ///
    /// <para>Ein Beispiel aus einem echten Lauf: Eine Notbremse bei 6,7 Prozent stand mit +375,9
    /// Prozent vorn, eine bei 40 Prozent mit +373,9 – zwei Punkte von 376 Auseinander. Gewählt
    /// wurde die enge. Im Prüfteil griff sie fünfmal und kostete 39 Prozent. Die zwei Punkte
    /// Vorsprung waren nie ein Argument, sie waren Rauschen.</para>
    /// </summary>
    public static double Marge(double bester) => Math.Max(0.5, Math.Abs(bester) * 0.02);

    /// <summary>
    /// <b>Regel 2 – im Zweifel das Zahmere.</b> Liegen mehrere Einstellungen innerhalb der Marge,
    /// gewinnt nicht die mit der größten Zahl, sondern die, die am wenigsten von dem abweicht, was
    /// der Mensch eingestellt hat und was ohne Suche gälte.
    ///
    /// <para>Das ist keine Bescheidenheit, sondern die einzige Information, die noch übrig ist:
    /// Wenn zwei Einstellungen gleich gut gemessen haben, ist die eingestellte die mit der
    /// besseren Begründung – sie wurde nicht aus hunderten Kandidaten gefischt. Und unter den
    /// Notbremsen ist die weitere die zahmere: Eine enge greift öfter, und jedes Greifen kostet
    /// echtes Geld, auch wenn der Kurs danach zurückkommt.</para>
    /// </summary>
    /// <param name="bezugGeaendert">Bremse am Höchstkurs statt am Einstand (die neue Form).</param>
    /// <param name="prozent">Die gefundene Bremsweite.</param>
    /// <param name="prozentVorgabe">Die vom Menschen eingestellte Bremsweite.</param>
    /// <param name="profilGeaendert">Ein anderes Stufenprofil als gleich große Stufen.</param>
    /// <param name="faktor">Die gefundene Einsatzhöhe, 1 = wie eingestellt.</param>
    /// <param name="anteil">Der gefundene Verkaufsanteil.</param>
    /// <param name="anteilVorgabe">Der eingestellte Verkaufsanteil.</param>
    public static double Abweichung(bool bezugGeaendert, double prozent, double prozentVorgabe,
        bool profilGeaendert, double faktor, double anteil, double anteilVorgabe)
    {
        var w = 0.0;
        if (bezugGeaendert) w += 1;
        if (profilGeaendert) w += 1;
        // Enger als eingestellt zählt doppelt, weiter nur einfach: Eine engere Bremse ist die
        // riskantere Abweichung, weil sie öfter greift.
        var bremse = prozentVorgabe > 0 ? (prozent - prozentVorgabe) / prozentVorgabe : 0;
        w += bremse < 0 ? -bremse * 2 : bremse;
        w += Math.Abs(faktor - 1);
        w += Math.Abs(anteil - anteilVorgabe) / 100.0;
        return w;
    }

    /// <summary>
    /// Beide Regeln auf einmal: aus den Kandidaten den wählen, der innerhalb der Marge des besten
    /// liegt und dabei am wenigsten abweicht.
    /// </summary>
    /// <param name="kandidaten">Die Kandidaten, irgendeine Reihenfolge.</param>
    /// <param name="ertrag">Die Zahl, nach der gemessen wird (Prozent).</param>
    /// <param name="abweichung">Wie weit dieser Kandidat von der Vorgabe abweicht.</param>
    public static T Waehlen<T>(IReadOnlyList<T> kandidaten, Func<T, double> ertrag, Func<T, double> abweichung)
    {
        var bester = kandidaten.Max(ertrag);
        var schwelle = bester - Marge(bester);
        return kandidaten.Where(x => ertrag(x) >= schwelle)
            // Bei gleicher Abweichung entscheidet doch wieder der Ertrag – sonst hinge die Wahl
            // an der Reihenfolge, in der die Kandidaten zufällig entstanden sind.
            .OrderBy(abweichung).ThenByDescending(ertrag).First();
    }

    /// <summary>
    /// <b>Regel 4 – kein Reißwolf.</b> Wenn die Notbremse mehr als die Hälfte aller Verkäufe
    /// ausgelöst hat, ist sie nicht mehr die Sicherung, sondern die Strategie – und zwar eine
    /// schlechte: Jedes Auslösen verkauft zum schlechten Kurs und zahlt zweimal Gebühr.
    ///
    /// <para>Aus einem echten Lauf: 105 Auslösungen bei 187 Verkäufen im Lernteil, 51 bei 82 im
    /// Prüfteil. Die Bremse stand bei 1,1 Prozent, die Papiere schwankten 26 bis 105 Prozent im
    /// Jahr. Auf dem Lernteil sah das trotzdem nach +148 Prozent aus, im Prüfteil nach −50. Solche
    /// Einstellungen werden weiter angezeigt, aber sie können nicht mehr gewinnen – es sei denn,
    /// es gibt keine andere, dann zählt wieder das Ergebnis allein.</para>
    /// </summary>
    public static bool Reisswolf(int notbremsen, int verkaeufe) =>
        verkaeufe >= 4 && notbremsen * 2 > verkaeufe;

    /// <summary>
    /// <see cref="Waehlen{T}"/>, aber Reißwolf-Einstellungen kommen nur zum Zug, wenn es keine
    /// anderen gibt.
    /// </summary>
    public static T WaehlenOhneReisswolf<T>(IReadOnlyList<T> kandidaten, Func<T, double> ertrag,
        Func<T, double> abweichung, Func<T, bool> reisswolf)
    {
        var sauber = kandidaten.Where(x => !reisswolf(x)).ToArray();
        return Waehlen(sauber.Length > 0 ? sauber : kandidaten, ertrag, abweichung);
    }

    /// <summary>
    /// <b>Regel 3 – die Gegenprobe in der eigenen Hälfte.</b> Gemessen wird nicht nur über den
    /// ganzen Lernteil, sondern auch über seine zweite Hälfte allein, und gewertet wird die
    /// <b>schlechtere</b> der beiden Zahlen.
    ///
    /// <para>Eine Einstellung, die über das Ganze glänzt, aber in der zweiten Hälfte nicht, hat
    /// einen einzelnen glücklichen Abschnitt erwischt und ihn über den Rest gemittelt. Genau die
    /// fällt im Prüfteil durch. Der Prüfteil selbst darf dafür nicht herhalten – er wäre damit
    /// kein unabhängiger Abschnitt mehr, sondern ein zweiter Lernteil, und seine Zahl wertlos.
    /// Die zweite Hälfte des Lernteils ist der nächstbeste Ersatz: Sie liegt näher an der
    /// Gegenwart und ist dieselbe Art von Probe.</para>
    /// </summary>
    public static double Streng(double ganz, double zweiteHaelfte) => Math.Min(ganz, zweiteHaelfte);
}
