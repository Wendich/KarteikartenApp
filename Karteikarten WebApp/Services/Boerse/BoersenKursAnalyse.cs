namespace Karteikarten_WebApp.Services.Boerse;

// Kurs-Analyse: Was sagt der Kursverlauf eines Wertpapiers über die Einstellungen, mit denen man es
// bearbeiten sollte? Gegenstück in der Oberfläche: der Kasten „Was die Kurse sagen“ im Reiter
// „Schnell-Training“ (wwwroot/boerse/spiel/training.js).
//
// ───── Was hier gemessen wird – und warum gerade das ─────
// Aus der Vergangenheit lässt sich die *Rendite* nicht ableiten; wer das versucht, rechnet sich nur
// die Vergangenheit schön. Es gibt aber Eigenschaften eines Kurses, die deutlich beständiger sind
// als seine Rendite:
//
//   • Schwankungsbreite. Ein Papier, das vier Prozent am Tag schwankt, tut das nächsten Monat sehr
//     wahrscheinlich wieder (an der Börse „Volatilitätsclusterung“: Ruhe folgt auf Ruhe, Unruhe auf
//     Unruhe). Daraus lässt sich die Verlustgrenze ableiten – die einzige Zahl, die man wirklich
//     falsch setzen kann: zu eng, und sie reißt bei jeder gewöhnlichen Gegenbewegung.
//   • Tiefe der gewöhnlichen Gegenbewegung. Nicht geschätzt, sondern ausgezählt: Wie weit ist der
//     Kurs nach einem beliebigen Einstieg in den nächsten Takten höchstens zurückgefallen? Die
//     Verlustgrenze gehört hinter das, was in neun von zehn Fällen passiert.
//   • Gebührenlast. Wie viele Takte „gewöhnlicher Bewegung“ kostet ein Hin und Zurück? Ist die Zahl
//     groß, kann in diesem Takt niemand gewinnen – auch kein Lerner.
//   • Wie weit die Vergangenheit überhaupt noch zur Gegenwart passt (Schwankung heute gegen früher).
//     Das ergibt ein Lernfenster, das zum Papier passt, statt eines festen Werts für alle.
//
// Rendite und Aufwärtsanteil werden zwar mitgerechnet, aber **nur angezeigt**: Sie gehen in keine
// einzige abgeleitete Zahl ein.
//
// ───── Ehrlich bleiben ─────
// Gerechnet wird ausschließlich auf dem Lernteil (den ersten zwei Dritteln). Würde die Analyse den
// Prüfteil mitsehen, wäre dessen Zahl nichts mehr wert – sie ist aber die einzige ehrliche im ganzen
// Reiter.
public static class BoersenKursAnalyse
{
    /// <summary>Das Ergebnis der Analyse. Die Feldnamen gehen genau so an die Oberfläche.</summary>
    public sealed class Ergebnis
    {
        // ── Gemessen ──
        /// <summary>Wie viele Takte angeschaut wurden.</summary>
        public int Takte { get; init; }
        /// <summary>Mittlere Bewegung je Takt in Prozent (Median des Betrags – Ausreißer zählen nicht doppelt).</summary>
        public double SchwankungTakt { get; init; }
        /// <summary>Dieselbe Schwankung auf ein Jahr hochgerechnet, in Prozent.</summary>
        public double SchwankungJahr { get; init; }
        /// <summary>Wie viele Takte vorausgeschaut wurde, um die Gegenbewegung zu messen.</summary>
        public int DipTakte { get; init; }
        /// <summary>Gegenbewegung nach dem Einstieg, in Prozent: So tief wird es in 3 von 4 Fällen höchstens.</summary>
        public double Dip75 { get; init; }
        /// <summary>Dasselbe für 9 von 10 Fällen – daraus wird die Verlustgrenze.</summary>
        public double Dip90 { get; init; }
        /// <summary>Die tiefste gemessene Gegenbewegung, in Prozent.</summary>
        public double DipMax { get; init; }
        /// <summary>Wie viele Rückschläge von der Größe der Verlustgrenze im Abschnitt vorkamen.</summary>
        public int PauseEpisoden { get; init; }
        /// <summary>In wie viel Prozent davon es nach dem Reißen der Grenze überhaupt weiter abwärts ging.</summary>
        public double PauseWeiterAnteil { get; init; }
        /// <summary>Wie viele Takte es nach dem Reißen der Grenze im schlimmsten Fall noch weiter fiel.</summary>
        public int PauseMaxTakte { get; init; }
        /// <summary>Gebühr eines Kaufs in Prozent des Einsatzes.</summary>
        public double GebuehrAnteil { get; init; }
        /// <summary>Wie viele Takte gewöhnlicher Bewegung ein Hin und Zurück an Gebühren kostet.</summary>
        public double KostenInTakten { get; init; }
        /// <summary>
        /// Varianzverhältnis über 5 Takte: über 1 heißt „Bewegungen setzen sich fort“ (Trend),
        /// unter 1 „es kehrt zum Mittel zurück“. Um 1 herum ist es Zufall.
        /// </summary>
        public double Trendmass { get; init; }
        /// <summary>Wie weit zurück die Schwankung noch zur heutigen passt, in Takten.</summary>
        public int RegimeTakte { get; init; }
        /// <summary>Anteil der Takte mit Plus, in Prozent (reine Anzeige).</summary>
        public double AufwaertsAnteil { get; init; }
        /// <summary>Was der Kurs im angeschauten Abschnitt getan hat, auf ein Jahr gerechnet (reine Anzeige).</summary>
        public double Jahresertrag { get; init; }

        // ── Abgeleitet ──
        /// <summary>Vorschlag für die Verlustgrenze in Prozent.</summary>
        public double Verlust { get; init; }
        /// <summary>
        /// Vorschlag für die Pause nach einem Ausstieg, in Takten: So lange fiel der Kurs nach einem
        /// Rückschlag dieser Größe im Mittel noch weiter. 0 heißt „kein Vorschlag“ – entweder gab es
        /// zu wenige solche Rückschläge, oder es ging danach gleich wieder aufwärts.
        /// </summary>
        public int PauseTakte { get; init; }
        /// <summary>Vorschlag für das Lernfenster in Takten.</summary>
        public int Lernfenster { get; init; }
        /// <summary>Vorschlag für die Durchgänge.</summary>
        public int Episoden { get; init; }
        /// <summary>Mindest-Einsatz je Stufe, damit die Gebühr unter einem halben Prozent bleibt.</summary>
        public double EinsatzMindestens { get; init; }
        /// <summary>Rat zum Takt, wenn die Gebühr in diesem Takt zu schwer wiegt – sonst null.</summary>
        public string? TaktRat { get; init; }
        /// <summary>Die Begründungen in ganzen Sätzen, eine je Zeile.</summary>
        public string[] Begruendung { get; init; } = [];
    }

    /// <summary>
    /// Rechnet die Analyse über <paramref name="von"/> bis <paramref name="bis"/> (Kerzenindizes).
    /// <paramref name="gebuehrAnteil"/> ist die Gebühr eines Kaufs als Anteil des Einsatzes (0,004 =
    /// 0,4 Prozent), <paramref name="einsatz"/> der Einsatz je Stufe in der Spielwährung.
    /// </summary>
    public static Ergebnis Rechnen(IReadOnlyList<Kerze> kerzen, int von, int bis, BoersenTakt.Info takt,
        double gebuehrAnteil, double einsatz, double gebuehrFest, double gebuehrProzent)
    {
        von = Math.Max(1, von);
        bis = Math.Min(bis, kerzen.Count);
        var n = bis - von;
        if (n < 30) return new Ergebnis { Takte = Math.Max(0, n), Begruendung = ["Zu wenige Kurse für eine Analyse."] };

        // ── Bewegung je Takt ──
        var r = new List<double>(n);
        var auf = 0;
        for (var i = von; i < bis; i++)
        {
            var a = kerzen[i - 1].Close;
            var b = kerzen[i].Close;
            if (a <= 0 || b <= 0) continue;
            var x = b / a - 1;
            r.Add(x);
            if (x > 0) auf++;
        }
        if (r.Count < 30) return new Ergebnis { Takte = r.Count, Begruendung = ["Zu wenige brauchbare Kurse für eine Analyse."] };

        var medianBetrag = Median([.. r.Select(Math.Abs)]) * 100;
        var sigma = StdAbw(r);
        var takteJahr = 31_557_600.0 / Math.Max(1, takt.KalenderSek);
        var schwankungJahr = sigma * Math.Sqrt(takteJahr) * 100;

        // ── Gegenbewegung nach dem Einstieg ──
        // Für jeden Takt: Wie tief fällt der Kurs in den nächsten „dipTakte“ Takten unter diesen
        // Einstiegskurs? Das ist genau das, was eine Verlustgrenze abfangen oder aushalten muss.
        var dipTakte = (int)Math.Clamp(Math.Round(10 * BoersenTakt.TagSek / Math.Max(1, takt.KalenderSek)), 5, 240);
        var dips = new List<double>(n);
        for (var i = von; i + 1 < bis; i++)
        {
            var ein = kerzen[i].Close;
            if (ein <= 0) continue;
            var tief = double.MaxValue;
            for (var j = i + 1; j < Math.Min(i + 1 + dipTakte, bis); j++)
                if (kerzen[j].Low > 0) tief = Math.Min(tief, kerzen[j].Low);
            if (tief < double.MaxValue) dips.Add(Math.Max(0, (1 - tief / ein) * 100));
        }
        var dip75 = dips.Count > 0 ? Quantil(dips, 0.75) : 0;
        var dip90 = dips.Count > 0 ? Quantil(dips, 0.90) : 0;
        var dipMax = dips.Count > 0 ? dips.Max() : 0;

        // ── Wie lange es nach einem Rückschlag noch weiter abwärts geht ──
        // Die Frage hinter der Pause: Wenn die Notbremse gegriffen hat – war das der Tiefpunkt oder
        // der Anfang? Gemessen an Rückschlag-Episoden. Bezugspunkt ist das laufende Zwischenhoch,
        // also der höchste Kurs seit dem Ende der letzten Episode – genau der Punkt, an dem man
        // gekauft hätte. Fällt der Kurs mehr als die Verlustgrenze darunter, beginnt eine Episode;
        // sie endet, wenn er sich um die halbe Grenze vom Tief erholt hat (oder nach einer Weile).
        // Festgehalten wird, wie viele Takte vom Reißen der Grenze bis zum Tief vergingen. Der
        // Median daraus ist der Pausenvorschlag.
        //
        // Das Zwischenhoch darf nicht auf ein kurzes Fenster beschränkt werden: Ein langsamer
        // Abstieg von einem Prozent je Takt reißt in zehn Takten keine Schwelle, läuft aber ein
        // halbes Jahr. Gemessen am laufenden Hoch wird er als das erkannt, was er ist.
        //
        // Warum nicht „bis der Kurs wieder über dem Verkaufskurs steht“: Das kann Jahre dauern oder
        // nie eintreten; als Wartezeit wäre es unbrauchbar. „Bis es aufhört zu fallen“ ist das, was
        // man wissen will, und es ist nach oben begrenzt.
        var pauseGrenze = Math.Clamp(dip90, 3, 60);       // dieselbe Schwelle, die unten zur Verlustgrenze wird
        var pauseLaengen = new List<double>();
        var pauseMax = 0;
        {
            var drin = false;
            int startIdx = 0, tiefIdx = 0;
            double tief = double.MaxValue, hoch = 0;
            // Nach dieser Zeit gilt eine Episode auch ohne Erholung als ausgewertet – sonst
            // verschluckt ein einziger Dauerfall alle übrigen Rückschläge des Abschnitts.
            var deckel = 4 * dipTakte;
            for (var i = von; i < bis; i++)
            {
                var kurs = kerzen[i].Close;
                if (kurs <= 0) continue;
                if (!drin)
                {
                    if (kurs > hoch) { hoch = kurs; continue; }
                    if (hoch > 0 && kurs <= hoch * (1 - pauseGrenze / 100))
                    {
                        drin = true; startIdx = i; tiefIdx = i; tief = kurs;
                    }
                    continue;
                }
                if (kurs < tief) { tief = kurs; tiefIdx = i; }
                // Erholt oder lange genug beobachtet – Episode abschließen.
                if (kurs >= tief * (1 + pauseGrenze / 200) || i - startIdx >= deckel)
                {
                    pauseLaengen.Add(tiefIdx - startIdx);
                    pauseMax = Math.Max(pauseMax, tiefIdx - startIdx);
                    drin = false; tief = double.MaxValue; hoch = kurs;
                }
            }
            if (drin)
            {
                pauseLaengen.Add(tiefIdx - startIdx);
                pauseMax = Math.Max(pauseMax, tiefIdx - startIdx);
            }
        }
        // Unter drei Episoden ist ein Median geraten, nicht gemessen – dann lieber kein Vorschlag.
        var pauseTakte = pauseLaengen.Count >= 3
            ? (int)Math.Clamp(Math.Round(Median([.. pauseLaengen])), 0, 2 * dipTakte)
            : 0;
        var pauseWeiter = pauseLaengen.Count > 0
            ? 100.0 * pauseLaengen.Count(x => x > 0) / pauseLaengen.Count
            : 0;

        // ── Gebührenlast ──
        // Ein Hin und Zurück kostet zweimal Gebühr. Gemessen in „Takten gewöhnlicher Bewegung“:
        // Wie weit muss der Kurs laufen, bis die Gebühr wieder drin ist?
        var kostenInTakten = medianBetrag > 1e-9 ? gebuehrAnteil * 2 * 100 / medianBetrag : 0;
        // Welcher Einsatz je Stufe nötig wäre, damit die Gebühr unter 0,5 Prozent bleibt.
        var einsatzMin = gebuehrProzent >= 0.5 ? 0 : Math.Ceiling(gebuehrFest / (0.005 - gebuehrProzent / 100) / 10) * 10;

        // ── Trend oder Rückkehr zum Mittel ──
        var trend = Varianzverhaeltnis(r, 5);

        // ── Wie weit die Vergangenheit noch zur Gegenwart passt ──
        var block = Math.Clamp(r.Count / 6, 30, 250);
        var jetztSigma = StdAbw(r.Skip(Math.Max(0, r.Count - block)).ToList());
        var regime = block;
        for (var ende = r.Count - block; ende - block >= 0; ende -= block)
        {
            var s2 = StdAbw(r.Skip(ende - block).Take(block).ToList());
            if (jetztSigma <= 0 || s2 <= 0) break;
            var v = s2 / jetztSigma;
            if (v is < 0.5 or > 2.0) break;       // andere Marktphase – davor lohnt das Lernen nicht
            regime += block;
        }

        // ── Daraus die Vorschläge ──
        // Verlustgrenze: hinter die gewöhnliche Gegenbewegung, aber nicht ins Nirgendwo.
        var verlust = Runden(Math.Clamp(dip90, 3, 60), dip90 < 12 ? 0.5 : 1);
        // Lernfenster: so weit zurück, wie die Schwankung noch zur heutigen passt – begrenzt auf den
        // Bereich, in dem das Schnell-Training ohnehin Kurse vorhält.
        var (unten, oben) = takt.Tagesliste ? (80, 500) : (400, 3000);
        var lernfenster = (int)Math.Round(Math.Clamp(regime, unten, oben) / (takt.Tagesliste ? 10.0 : 100.0))
            * (takt.Tagesliste ? 10 : 100);
        // Durchgänge: Richtwert rund 20 000 gelernte Takte – kurze Fenster brauchen mehr Durchläufe,
        // lange weniger. (Erfahrungswert aus den Messungen, keine Formel aus der Lehre.)
        var episoden = (int)Math.Clamp(Math.Round(20_000.0 / Math.Max(1, lernfenster) / 5) * 5, 25, 150);

        string? taktRat = null;
        if (kostenInTakten > 1.5)
            taktRat = $"In diesem Takt kostet ein Hin und Zurück {Zahl(kostenInTakten, 1)} Takte gewöhnlicher "
                + "Bewegung – die Gebühr frisst hier mehr, als der Lerner gewinnen kann. Nimm einen gröberen Takt "
                + "(1 Tag oder gröber) oder einen größeren Einsatz je Stufe.";
        else if (kostenInTakten > 0.8)
            taktRat = $"Ein Hin und Zurück kostet {Zahl(kostenInTakten, 1)} Takte gewöhnlicher Bewegung. Das geht "
                + "gerade noch, lässt aber wenig Luft – ein gröberer Takt wäre ruhiger.";

        var begruendung = new List<string>
        {
            $"Das Papier bewegt sich im Mittel {Zahl(medianBetrag, 2)} Prozent je Takt, auf ein Jahr gerechnet "
                + $"{Zahl(schwankungJahr, 0)} Prozent Schwankung. "
                + (schwankungJahr < 20 ? "Das ist ruhig – wie ein breiter Index."
                    : schwankungJahr < 45 ? "Das ist ein normales Aktienpapier."
                    : schwankungJahr < 90 ? "Das schwankt kräftig."
                    : "Das ist sehr unruhig – typisch für Kryptowährungen und Einzelwetten."),
            $"Nach einem beliebigen Einstieg fiel der Kurs in den nächsten {dipTakte} Takten in drei von vier "
                + $"Fällen höchstens {Zahl(dip75, 1)} Prozent zurück, in neun von zehn Fällen höchstens "
                + $"{Zahl(dip90, 1)} Prozent; am schlimmsten waren es {Zahl(dipMax, 0)} Prozent. "
                + $"Deshalb der Vorschlag {Zahl(verlust, 1)} Prozent für die Verlustgrenze: Sie sitzt hinter dem, "
                + "was gewöhnlich passiert, und greift bei den übrigen Fällen.",
            // Je nachdem, ob wirklich ein Phasenwechsel gefunden wurde oder nur eine Grenze gegriffen
            // hat, ist die Begründung eine andere – sonst behauptet der Text einen Wechsel, den es
            // gar nicht gab.
            regime > oben
                ? $"Die Schwankung passt über den ganzen angeschauten Abschnitt ({regime} Takte) zur heutigen – "
                    + $"ein Phasenwechsel ist nicht zu sehen. Mehr als {oben} Takte lernt das Schnell-Training "
                    + $"nicht, deshalb das Lernfenster {lernfenster} mit {episoden} Durchgängen."
                : regime < unten
                    ? $"Schon {regime} Takte zurück schwankte das Papier ganz anders als heute – für den Lerner "
                        + $"ist das zu wenig Vergangenheit. Deshalb das Mindestmaß: Lernfenster {lernfenster} "
                        + $"Takte, {episoden} Durchgänge. Erwarte hier nicht zu viel."
                    : $"Die Schwankung passt rund {regime} Takte zurück noch zur heutigen; davor war eine andere "
                        + $"Marktphase. Daraus das Lernfenster von {lernfenster} Takten und {episoden} "
                        + "Durchgängen – länger zurück lernt er vor allem Kurse, die es so nicht mehr gibt.",
            $"Die Gebühr kostet {Zahl(gebuehrAnteil * 100, 2)} Prozent je Kauf"
                + (einsatz > 0 ? $" ({Zahl(gebuehrAnteil * einsatz, 2)} je Stufe à {Zahl(einsatz, 0)})" : "")
                + (kostenInTakten < 0.1
                    ? ". Ein Hin und Zurück fällt damit kaum ins Gewicht."
                    : $", ein Hin und Zurück also {Zahl(kostenInTakten, 2)} Takte gewöhnlicher Bewegung.")
                + (einsatzMin > 0 && einsatz < einsatzMin
                    ? $" Unter {Zahl(einsatzMin, 0)} je Stufe wird die Gebühr spürbar – so viel sollte eine Stufe "
                        + "mindestens groß sein."
                    : ""),
            pauseLaengen.Count < 3
                ? $"Rückschläge von {Zahl(pauseGrenze, 1)} Prozent kamen im angeschauten Abschnitt nur "
                    + $"{pauseLaengen.Count}-mal vor – zu selten, um daraus eine Pause abzuleiten. Lass sie aus "
                    + "oder nimm einen längeren Zeitraum."
                : pauseTakte == 0
                    ? $"Nach den {pauseLaengen.Count} Rückschlägen von {Zahl(pauseGrenze, 1)} Prozent ging es "
                        + "meist sofort wieder aufwärts – eine Pause nach dem Ausstieg würde hier nur den "
                        + "Wiedereinstieg verzögern."
                    : $"Nach den {pauseLaengen.Count} Rückschlägen von {Zahl(pauseGrenze, 1)} Prozent fiel der "
                        + $"Kurs im Mittel noch {pauseTakte} Takte weiter (in {Zahl(pauseWeiter, 0)} Prozent der "
                        + $"Fälle ging es überhaupt weiter abwärts, im schlimmsten noch {pauseMax} Takte). Deshalb "
                        + $"der Vorschlag, nach einem Ausstieg {pauseTakte} Takte zu pausieren: So lange ist "
                        + "Wiedereinsteigen erfahrungsgemäß das schlechtere Geschäft – und jeder vermiedene "
                        + "Fehlkauf spart zweimal Gebühr.",
            trend > 1.15
                ? $"Bewegungen setzten sich eher fort als sich umzukehren (Trendmaß {Zahl(trend, 2)}). Ein kurzes "
                    + "Gedächtnis darf hier schneller zugreifen."
                : trend < 0.85
                    ? $"Auf Bewegungen folgte eher die Gegenbewegung (Trendmaß {Zahl(trend, 2)}). Nachkaufen in "
                        + "Stufen passt zu so einem Kurs besser als Hinterherlaufen."
                    : $"Weder Trend noch Rückkehr zum Mittel sind erkennbar (Trendmaß {Zahl(trend, 2)}) – das ist "
                        + "der Normalfall und heißt: Der Lerner muss seinen Vorteil woanders suchen.",
        };
        if (taktRat is not null) begruendung.Add(taktRat);

        return new Ergebnis
        {
            Takte = r.Count,
            SchwankungTakt = Rund(medianBetrag, 3), SchwankungJahr = Rund(schwankungJahr, 1),
            DipTakte = dipTakte, Dip75 = Rund(dip75, 2), Dip90 = Rund(dip90, 2), DipMax = Rund(dipMax, 1),
            PauseEpisoden = pauseLaengen.Count, PauseWeiterAnteil = Rund(pauseWeiter, 0), PauseMaxTakte = pauseMax,
            GebuehrAnteil = Rund(gebuehrAnteil * 100, 3), KostenInTakten = Rund(kostenInTakten, 2),
            Trendmass = Rund(trend, 3), RegimeTakte = regime,
            AufwaertsAnteil = Rund(100.0 * auf / r.Count, 1),
            Jahresertrag = Rund(Jahr(kerzen, von, bis, takteJahr), 1),
            Verlust = verlust, PauseTakte = pauseTakte, Lernfenster = lernfenster, Episoden = episoden,
            EinsatzMindestens = einsatzMin,
            TaktRat = taktRat,
            Begruendung = [.. begruendung],
        };
    }

    // ───────────────────────────── Rechenhilfen ─────────────────────────────

    private static double Rund(double x, int n) => Math.Round(x, n, MidpointRounding.AwayFromZero);

    /// <summary>Auf halbe oder ganze Prozent runden, damit im Feld eine Zahl zum Merken steht.</summary>
    private static double Runden(double x, double schritt) => Math.Round(x / schritt) * schritt;

    private static string Zahl(double x, int n) =>
        x.ToString("N" + n, System.Globalization.CultureInfo.GetCultureInfo("de-DE"));

    private static double Median(List<double> werte)
    {
        if (werte.Count == 0) return 0;
        werte.Sort();
        var m = werte.Count / 2;
        return werte.Count % 2 == 1 ? werte[m] : (werte[m - 1] + werte[m]) / 2;
    }

    /// <summary>Das Quantil einer Liste (0,9 = „in neun von zehn Fällen höchstens so viel“).</summary>
    private static double Quantil(List<double> werte, double p)
    {
        if (werte.Count == 0) return 0;
        var sortiert = new List<double>(werte);
        sortiert.Sort();
        var i = (int)Math.Clamp(Math.Round(p * (sortiert.Count - 1)), 0, sortiert.Count - 1);
        return sortiert[i];
    }

    private static double StdAbw(IReadOnlyList<double> werte)
    {
        if (werte.Count < 2) return 0;
        double summe = 0;
        foreach (var x in werte) summe += x;
        var mittel = summe / werte.Count;
        double q = 0;
        foreach (var x in werte) q += (x - mittel) * (x - mittel);
        return Math.Sqrt(q / (werte.Count - 1));
    }

    /// <summary>
    /// Varianzverhältnis: Streuung über <paramref name="k"/> Takte geteilt durch das <paramref name="k"/>-fache
    /// der Streuung über einen Takt. Bei reinem Zufall kommt 1 heraus; über 1 heißt Trend, unter 1 Rückkehr
    /// zum Mittel. Ein gängiges, sparsames Maß – es braucht keine Annahme über die Verteilung.
    /// </summary>
    private static double Varianzverhaeltnis(IReadOnlyList<double> r, int k)
    {
        if (r.Count < k * 4) return 1;
        var eins = StdAbw(r);
        if (eins <= 0) return 1;
        var lang = new List<double>(r.Count / k);
        for (var i = 0; i + k <= r.Count; i += k)
        {
            double s = 0;
            for (var j = i; j < i + k; j++) s += r[j];
            lang.Add(s);
        }
        var vielfach = StdAbw(lang);
        return vielfach * vielfach / (k * eins * eins);
    }

    /// <summary>Was der Kurs im angeschauten Abschnitt getan hat, auf ein Jahr gerechnet.</summary>
    private static double Jahr(IReadOnlyList<Kerze> kerzen, int von, int bis, double takteJahr)
    {
        var a = kerzen[von].Close;
        var b = kerzen[bis - 1].Close;
        if (a <= 0 || b <= 0) return 0;
        var jahre = (bis - von) / Math.Max(1, takteJahr);
        if (jahre <= 0.05) return (b / a - 1) * 100;
        return (Math.Pow(b / a, 1 / jahre) - 1) * 100;
    }
}
