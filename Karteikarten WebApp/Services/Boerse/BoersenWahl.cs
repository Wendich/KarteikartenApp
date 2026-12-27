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
    /// <param name="kandidaten">
    /// Wie viele Einstellungen um diesen Platz gespielt haben. <b>Das ist der entscheidende
    /// Zusatz vom 25.12.2026.</b> Eine feste Marge von zwei Prozent war richtig, solange rund
    /// dreißig Einstellungen antraten. Inzwischen sind es über tausend – und je mehr antreten,
    /// desto weiter liegt der Sieger allein durch Glück vorn.
    ///
    /// <para>Die Statistik sagt, wie weit: Das Beste aus <i>N</i> rein zufälligen Versuchen liegt
    /// im Schnitt um √(2·ln N) Streuungen über dem Mittel. Bei 30 Kandidaten ist das Faktor 2,6,
    /// bei 1000 Faktor 3,7, bei 5000 Faktor 4,1. Genau um diesen Faktor wächst die Marge mit.</para>
    ///
    /// <para>Daher kommt die Beobachtung, die zunächst widersinnig wirkt: <b>Mehr Durchprobieren
    /// macht den Lernteil besser und den Prüfteil schlechter.</b> Jede neue Suchrichtung ist eine
    /// weitere Gelegenheit, Rauschen zu treffen. Mehr Rechenzeit hilft nur dann, wenn sie ins
    /// <i>Prüfen</i> jeder Einstellung geht statt in <i>noch mehr</i> Einstellungen.</para>
    /// </param>
    public static double Marge(double bester, int kandidaten = 30)
    {
        var faktor = Math.Sqrt(2 * Math.Log(Math.Max(Math.E, kandidaten)));
        // Geeicht auf die alte Lage: 30 Kandidaten sollen weiter 2 Prozent ergeben.
        var geeicht = faktor / Math.Sqrt(2 * Math.Log(30));
        return Math.Max(0.5, Math.Abs(bester) * 0.02 * geeicht);
    }

    /// <summary>
    /// <b>Regel 4 – auf Abschnitten prüfen statt auf dem Ganzen.</b> Das Gegenstück zur Marge:
    /// Statt mehr Einstellungen durchzuprobieren, wird jede einzelne härter geprüft. Der Lernteil
    /// wird in drei aufeinanderfolgende Drittel geteilt, und gewertet wird der <b>mittlere</b>
    /// der drei Werte.
    ///
    /// <para>Warum der mittlere und nicht der schlechteste: Der schlechteste wählt zuverlässig die
    /// Einstellung aus, die am wenigsten handelt – in einem schlechten Abschnitt ist Nichtstun
    /// immer am besten. Der mittlere verlangt, dass eine Einstellung in <i>mindestens zwei von
    /// drei</i> Abschnitten taugt, und das ist genau die Eigenschaft, die man auf dem Prüfteil
    /// wiedersehen will.</para>
    ///
    /// <para>Warum nicht einfach der Durchschnitt: Ein einziger glücklicher Abschnitt mit +300
    /// Prozent zieht jeden Durchschnitt nach oben. Genau diese Einstellung soll hier verlieren.</para>
    /// </summary>
    public static double Mittlerer(double a, double b, double c)
    {
        var x = new[] { a, b, c };
        Array.Sort(x);
        return x[1];
    }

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
        // Die Marge wächst mit der Zahl der Kandidaten – wer mehr würfelt, würfelt höher.
        var schwelle = bester - Marge(bester, kandidaten.Count);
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
    /// <b>Regel 3 – die Gegenprobe auf Dritteln.</b> Gemessen wird nicht nur über den ganzen
    /// Lernteil, sondern auch über jedes seiner drei Drittel einzeln; von den dreien zählt der
    /// <b>mittlere</b>, und gewertet wird die <b>schlechtere</b> aus ihm und dem Ganzen. Eine
    /// Einstellung muss also in mindestens zwei von drei Dritteln taugen.
    ///
    /// <para>Früher war es die zweite Hälfte allein. Drei Drittel kosten rund ein Drittel mehr
    /// Rechenzeit und sind deutlich schwerer zu überlisten: Eine einzelne gute Stelle kann den
    /// mittleren Wert nicht mehr heben, egal wo sie liegt.</para>
    ///
    /// <para>Eine Einstellung, die über das Ganze glänzt, aber in der zweiten Hälfte nicht, hat
    /// einen einzelnen glücklichen Abschnitt erwischt und ihn über den Rest gemittelt. Genau die
    /// fällt im Prüfteil durch. Der Prüfteil selbst darf dafür nicht herhalten – er wäre damit
    /// kein unabhängiger Abschnitt mehr, sondern ein zweiter Lernteil, und seine Zahl wertlos.
    /// Die zweite Hälfte des Lernteils ist der nächstbeste Ersatz: Sie liegt näher an der
    /// Gegenwart und ist dieselbe Art von Probe.</para>
    /// </summary>
    public static double Streng(double ganz, double zweiteHaelfte) => Math.Min(ganz, zweiteHaelfte);

    /// <summary>
    /// Die strengere Form: das Ganze gegen den <b>mittleren</b> der drei Drittel-Abschnitte.
    /// Eine Einstellung muss in mindestens zwei von drei Abschnitten taugen, nicht nur im Mittel.
    /// </summary>
    public static double Streng(double ganz, double d1, double d2, double d3) =>
        Math.Min(ganz, Mittlerer(d1, d2, d3));

    /// <summary>
    /// Verschiedene Ausgangspunkte fürs Nachschärfen: der bisherige Sieger und dazu reihum die Besten aus
    /// verschiedenen Voreinstellungen (jedes Gedächtnis, jede Stufenzahl, jede Verteilung …). Wer nur um den
    /// Sieger sucht, findet nie den Gipfel nebenan, der im groben Raster knapp daneben lag.
    /// </summary>
    /// <param name="gruppen">Je Voreinstellung eine Funktion, die eine Zeile beim Namen ihrer Gruppe nennt.</param>
    public static List<(T Zeile, string Name)> Startpunkte<T>(IReadOnlyList<T> alle, T sieger, int anzahl,
        Func<T, double> wert, Func<T, string>[] gruppen) where T : notnull
    {
        var aus = new List<(T Zeile, string Name)> { (sieger, "bisheriger Sieger") };
        var reihen = gruppen.Select(gr => new Queue<(T Zeile, string Name)>(alle.GroupBy(gr)
            .Select(x => (Zeile: x.MaxBy(wert)!, Name: x.Key)).OrderByDescending(x => wert(x.Zeile)))).ToArray();
        while (aus.Count < anzahl && reihen.Any(x => x.Count > 0))
            foreach (var reihe in reihen)
                while (aus.Count < anzahl && reihe.TryDequeue(out var x))
                    if (!aus.Any(y => y.Zeile.Equals(x.Zeile))) { aus.Add(x); break; }
        return aus;
    }

    /// <summary>
    /// Ausgangspunkte aus <paramref name="zuerst"/>, und wenn das weniger als <paramref name="anzahl"/> sind, die
    /// fehlenden aus <paramref name="rest"/>. Ohne das blieb nach der ersten Einstellung, die das Halten schlug,
    /// oft nur ein einziger Ausgangspunkt übrig.
    /// </summary>
    public static List<(T Zeile, string Name)> Auffuellen<T>(int anzahl, Func<T[], int, List<(T Zeile, string Name)>> starts,
        T[] zuerst, T[] rest) where T : notnull
    {
        List<(T Zeile, string Name)> aus = zuerst.Length > 0 ? starts(zuerst, anzahl) : [];
        if (aus.Count < anzahl && rest.Length > 0)
            aus.AddRange(starts(rest, anzahl).Where(x => !aus.Any(y => y.Zeile.Equals(x.Zeile))).Take(anzahl - aus.Count).ToArray());
        return aus;
    }
}
