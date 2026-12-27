using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Korb-Training: mehrere Wertpapiere gleichzeitig, ein gemeinsames Geld – und die Frage, nach
// welcher Regel zwischen ihnen umgeschichtet wird. Gegenstück in der Oberfläche: Reiter
// „Kauftraining“ (wwwroot/boerse/spiel/training.js), sobald dort mehr als ein Papier steht.
//
// ───── Was hier anders ist als beim Training mit einem Papier ─────
// Bei einem Papier gibt es nur eine Frage: kaufen oder nicht. Bei mehreren kommt die zweite dazu:
// *wohin* das Geld geht, wenn mehrere gleichzeitig kaufen wollen – und ob Geld, das beim Verkauf
// eines Papiers frei wird, bei diesem liegen bleibt oder einem anderen zugutekommt. Genau das ist
// die Umschichtung, und genau sie wird hier ausprobiert: Jedes Papier behält seinen eigenen
// Q-Lerner (der entscheidet *wann*), die Strategie entscheidet nur *wie viel wohin*.
//
// ───── Reihenfolge ─────
//   1. Kurse aller Papiere holen und auf eine gemeinsame Zeitachse bringen (BoersenZeitachse –
//      nur Takte, zu denen es für jedes Papier einen Kurs gibt).
//   2. Je Papier den Kurs ausmessen (BoersenKursAnalyse) und auf dem Lernteil die beste
//      Q-Einstellung suchen – wie im Einzel-Training, nur mit dem Teilbudget.
//   3. Je Papier die gelernten Tabellen einmal entlang der Zeitachse mitschieben und als
//      Schnappschüsse aufheben. Sie hängen nur an den Kursen, nicht an der Strategie – deshalb
//      lernt keine Strategie noch einmal, was eine andere schon gelernt hat.
//   4. Die Umschichtungs-Strategien auf dem Lernteil durchspielen, die beste nehmen.
//   5. Diese eine Strategie einmal über den Prüfteil, den die Auswahl nie gesehen hat.
//
// Aufgeteilt ist das in drei Schritte wie beim einzelnen Papier: KorbLadenAsync (1 und das
// Ausmessen), KorbWaehlen (2 bis 4) und KorbAuswerten (5). Von Hand läuft das Wählen einmal, in der
// Automatik für jede Stellung des Rasters – mit denselben gelernten Tabellen.
//
// ───── Ehrlich bleiben ─────
// Verglichen wird immer mit „alles gleich verteilt kaufen und liegen lassen“ – dem Korb selbst.
// Wer den nicht schlägt, hat nur Gebühren erzeugt. Und wie überall gilt: Nur die Zahl aus dem
// Prüfteil zählt.
public sealed partial class BoersenSpiel
{
    // ───────────────────────────── Schritt 1: laden ─────────────────────────────

    /// <summary>Ein Papier des Korbs, wie es feststeht, bevor eine Stellschraube ins Spiel kommt.</summary>
    private sealed record KorbRoh(string Symbol, string Name, string Typ, List<Kerze> Kerzen, BoersenGrundlage Grund,
        BoersenKursAnalyse.Ergebnis Analyse);

    /// <summary>
    /// Alles, was für einen Korb feststeht, bevor eine Stellschraube ins Spiel kommt. Die Tabellen
    /// werden beim ersten Gebrauch gelernt und dann aufgehoben – je Papier und Gedächtnis einmal.
    /// </summary>
    private sealed class KorbGrundlage
    {
        public required BoersenStand S { get; init; }
        public required double Start { get; init; }
        public required double Gesamt { get; init; }
        public required BoersenTakt.Info Takt { get; init; }
        public required KorbRoh[] Papiere { get; init; }
        /// <summary>Zeitpunkte der gemeinsamen Takte (die des ersten Papiers).</summary>
        public required double[] Achse { get; init; }
        public required int Beginn { get; init; }
        public required int Grenze { get; init; }
        public required List<string> Hinweise { get; init; }

        private readonly ConcurrentDictionary<string, BoersenKaufSatzSpeicher> _saetze = new();
        /// <summary>Wann ein Kaufsatz bei diesem Papier zutrifft; gemessen nur vor dem Prüfteil.</summary>
        public BoersenKaufSatzSpeicher Saetze(BoersenKorbLauf.KorbPapier p) => _saetze.GetOrAdd(p.Symbol, _ => new(p.Kerzen, Grenze));

        /// <summary>
        /// Auf wie viele Stufen der Einsatz verteilt wird – die Zahl aus dem Formular, nicht mehr
        /// die feste Vier. Hier stand bis zum 25.12.2026 <c>TrainingStufen</c>, während die
        /// Kursanalyse im selben Lauf schon mit der eingegebenen Zahl rechnete: Wer 2 eintrug,
        /// bekam eine Gebührenschätzung für halbe Stufen und ein Spiel mit Vierteln.
        /// </summary>
        public int Stufen { get; init; } = TrainingStufen;

        /// <summary>Was ein Papier bekäme, wenn das Geld gleich verteilt wird.</summary>
        /// <summary>Anteil des Startguthabens (0 bis 0,9), der gleich verteilt gekauft und liegen gelassen wird.</summary>
        public double Grundstock { get; init; }
        /// <summary>Womit der Lerner handelt. Gesucht wird nur damit; Start und Grundstock zählen erst im Ergebnis.</summary>
        public double LernerStart => Start * (1 - Grundstock);
        public double TeilStart => LernerStart / Papiere.Length;
        /// <summary>Was wirklich gerechnet wurde, Schritt für Schritt (nur im vollen Training).</summary>
        public List<(string Was, int Varianten, int Laeufe)> Rechnung { get; } = [];
        public double TeilEinsatz => Math.Max(1, Math.Round(Gesamt / Papiere.Length / Stufen, 2));

        // Ein Takt für das Neulernen, vom Beginn bis zum Ende der Achse: So sind die Tabellen, mit
        // denen das Gedächtnis ausgesucht wird, genau die, mit denen danach auch gehandelt wird.
        private int NeuAlle(BoersenQLernen q) => BoersenQAgent.NeuAlle(q.NeuAlle, Achse.Length - Beginn, Takt.MaxLernen);

        private readonly ConcurrentDictionary<(int, int, int, int, long, long), Lazy<(int Ab, BoersenQModell Modell)[]>> _lernteil = new();

        /// <summary>Von wo aus nachgeschärft wurde und was es im Lernteil brachte (strenge Zahl, in Prozent).</summary>
        public List<(string Name, double Vorher, double Nachher, int Versuche)> Startpunkte { get; } = [];
        public string? Nutzer { get; set; }
        /// <summary>Wird nach jeder Einstellung des großen Rasters gerufen, mit dessen Größe.</summary>
        public Action<int>? Melden { get; set; }
        /// <summary>Ob das Halten im Lernteil geschlagen wurde, nach wie vielen Runden, und wie viele es insgesamt waren.</summary>
        public (bool Erreicht, int Ab, int Runden) Plus { get; set; }
        public (string Seed, string Gebiet) Seed { get; set; }
        public System.Diagnostics.Stopwatch Uhr { get; } = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>Merkt sich, welche Tabellen es gibt; <see cref="Aufraeumen"/> wirft alle späteren weg. Das
        /// Nachschärfen lernt Tausende, die danach niemand mehr braucht – behalten wären es viele Gigabyte.</summary>
        public HashSet<(int, int, int, int, long, long)> Tabellenstand() => [.. _lernteil.Keys];
        public void Aufraeumen(HashSet<(int, int, int, int, long, long)> behalten)
        {
            foreach (var k in _lernteil.Keys) if (!behalten.Contains(k)) _lernteil.TryRemove(k, out _);
        }
        private readonly ConcurrentDictionary<(int, long), BoersenGrundlage> _raster = new();

        /// <summary>Das Lageraster eines Papiers zu einer Rasterweite; 1 ist das vorgerechnete.</summary>
        public BoersenGrundlage Raster(int p, double weite) =>
            Math.Abs(weite - 1) < 0.001 ? Papiere[p].Grund
                : _raster.GetOrAdd((p, (long)Math.Round(weite * 1000)),
                    _ => BoersenQAgent.Grundlagen(Papiere[p].Kerzen, weite, messBis: Grenze));

        /// <summary>
        /// Die Tabellen auf dem Lernteil – gelernt mit dem Gebührenanteil, der zu
        /// <paramref name="teilEinsatz"/> gehört. Die Höhe steht im Schlüssel, seit das Training
        /// sie durchprobiert: An ihr hängt die Gebühr, und danach richtet der Lerner sein ganzes
        /// Verhalten. Dieselbe Begründung wie im Einzel-Training.
        /// </summary>
        public (int Ab, BoersenQModell Modell)[] Tabellen(int p, BoersenQLernen q, double? teilEinsatz = null,
            double weite = 1)
        {
            var te = teilEinsatz ?? TeilEinsatz;
            // Der Weitblick gehört aus demselben Grund in den Schlüssel: Eine Tabelle, die mit
            // anderer Abzinsung gelernt wurde, ist eine andere Tabelle.
            return _lernteil.GetOrAdd((p, q.Lernfenster, q.Episoden, q.Weitblick, (long)Math.Round(te * 100),
                (long)Math.Round(weite * 1000)), _ => new(() =>
                BoersenQAgent.Mitschieben(Papiere[p].Kerzen, Raster(p, weite), Beginn, Grenze, q,
                    GebuehrAnteil(S, te), NeuAlle(q)))).Value;
        }

        /// <summary>Dieselben Tabellen, über den Prüfteil weitergeschoben.</summary>
        public (int Ab, BoersenQModell Modell)[] TabellenBisEnde(int p, BoersenQLernen q, double? teilEinsatz = null,
            double weite = 1)
        {
            var te = teilEinsatz ?? TeilEinsatz;
            return BoersenQAgent.Mitschieben(Papiere[p].Kerzen, Raster(p, weite), Grenze, Achse.Length, q,
                GebuehrAnteil(S, te), NeuAlle(q), Tabellen(p, q, te, weite));
        }
    }

    /// <summary>
    /// Holt die Kurse aller Papiere, gleicht sie aneinander an und misst jedes aus. Prüft dabei,
    /// was der Nutzer vorgibt: Papiere, Startguthaben, Einsatz, Zeitraum und Takt.
    /// </summary>
    private async Task<KorbGrundlage> KorbLadenAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);

        var symbole = (d["symbole"] as JsonArray ?? [])
            .Select(x => x?.GetValue<string>() ?? "")
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(BoersenKurse.SymbolPruefen)
            .Distinct()
            .ToArray();
        if (symbole.Length < 2) throw new BoersenFehler("Für einen Korb braucht es mindestens zwei Wertpapiere");
        if (symbole.Length > BoersenKorbLauf.MaxKorb)
            throw new BoersenFehler($"Höchstens {BoersenKorbLauf.MaxKorb} Wertpapiere in einem Korb");

        var start = Pflicht(d["start"], "Startguthaben");
        if (start is < 100 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
        var gesamt = Pflicht(d["einsatz"], "Einsatz");
        if (gesamt > start) throw new BoersenFehler("Der Einsatz darf das Startguthaben nicht übersteigen");
        var grundstock = GrundstockLesen(d);
        gesamt *= 1 - grundstock;
        if (gesamt < 4 * symbole.Length)
            throw new BoersenFehler($"Für den Lerner müssen mindestens {4 * symbole.Length} übrig bleiben");
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        var liste = TrainingListe(takt);

        // ── Kurse holen, noch ungebündelt ──
        var roh = new (List<Kerze> Kerzen, BoersenMeta Meta)[symbole.Length];
        var hinweise = new List<string>();
        double vonTs = 0;
        for (var p = 0; p < symbole.Length; p++)
        {
            var kurse = await TrainingRohAsync(s, symbole[p], jahre, takt, liste.Max(k => k.Lernfenster));
            roh[p] = (kurse.Kerzen, kurse.Meta);
            vonTs = Math.Max(vonTs, kurse.VonTs);
            if (kurse.Hinweis is not null && !hinweise.Contains(kurse.Hinweis)) hinweise.Add(kurse.Hinweis);
        }

        // ── Gemeinsame Zeitachse: erst angleichen, dann auf den Takt bündeln ──
        var (angeglichen, eigene, entfallen) = BoersenZeitachse.Angleichen(
            [.. roh.Select(x => ((IReadOnlyList<Kerze>)x.Kerzen, x.Meta.Zeitzone))], takt.Intervall);
        var gemeinsam = angeglichen[0].Count;
        var reihen = angeglichen.Select(x => BoersenTakt.Buendeln(x, takt.Buendel)).ToArray();
        var achse = reihen[0].Select(k => k.Ts).ToArray();

        // 61 Takte Vorlauf plus 60 zum Handeln – darunter gibt es nichts zu rechnen.
        var beginn = Array.FindIndex(achse, ts => ts >= vonTs);
        if (beginn < 0) beginn = 0;
        if (beginn < BoersenQAgent.Vorlauf) beginn = BoersenQAgent.Vorlauf;
        var handelbar = achse.Length - beginn;
        if (handelbar < 60) throw KorbZuKurz(symbole, roh, eigene, gemeinsam, achse.Length, takt);

        if (entfallen > gemeinsam / 10)
            hinweise.Add("Die Papiere haben unterschiedliche Handelszeiten (etwa Kryptowährung neben Aktie "
                + $"oder Europa neben Amerika). Gerechnet wird mit den {gemeinsam} Kerzen, die alle gemeinsam "
                + $"haben – {entfallen} fielen weg.");
        if (achse[beginn] > vonTs + 45 * 86400)
        {
            var juengstes = Enumerable.Range(0, roh.Length).MaxBy(p => roh[p].Kerzen[0].Ts);
            hinweise.Add($"Gerechnet wird erst ab {Tag(achse[beginn])}, weil {roh[juengstes].Meta.Name} "
                + "nicht weiter zurückreicht und der Lerner davor noch Vorlauf braucht.");
        }

        // ── Je Papier ausmessen – nur auf dem Lernteil ──
        var grenze = beginn + handelbar * 2 / 3;
        // Dieselbe Klammer wie in StellungLesen; hier nur gebraucht, um den Betrag je Stufe
        // auszurechnen, mit dem die Kursanalyse die Gebühr abschätzt.
        var stufenZahl = (int)Math.Clamp(
            Zahl(d["stufen"], "Stufenzahl", pflicht: false) ?? TrainingStufen, 1, 8);
        var teilEinsatz = Math.Max(1, Math.Round(gesamt / symbole.Length / stufenZahl, 2));
        var papiere = symbole.Select((sym, p) => new KorbRoh(sym, roh[p].Meta.Name, roh[p].Meta.Type ?? "",
            reihen[p], BoersenQAgent.Grundlagen(reihen[p], messBis: grenze),
            BoersenKursAnalyse.Rechnen(reihen[p], beginn, grenze, takt, Gebuehr(s, teilEinsatz) / teilEinsatz,
                teilEinsatz, s.Settings.FeeFixed, s.Settings.FeePct))).ToArray();

        return new KorbGrundlage
        {
            S = s, Start = start, Gesamt = gesamt, Takt = takt, Papiere = papiere,
            Achse = achse, Beginn = beginn, Grenze = grenze, Hinweise = hinweise,
            Stufen = stufenZahl, Grundstock = grundstock,
        };
    }

    /// <summary>„Grundstock halten“ in Prozent. Fehlt das Feld (alte Anfragen, Warteschlange), gibt es keinen.</summary>
    private static double GrundstockLesen(JsonObject d)
    {
        var x = Zahl(d["grundstock"], "Grundstock", pflicht: false, positiv: false) ?? 0;
        if (x is < 0 or > 90) throw new BoersenFehler("Der Grundstock muss zwischen 0 und 90 Prozent liegen");
        return x / 100;
    }

    private static string Tag(double ts) =>
        DateTimeOffset.FromUnixTimeSeconds((long)ts).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Zu wenige gemeinsame Takte: sagen, <b>woran</b> es liegt und was wirklich hilft. Es gibt drei
    /// ganz verschiedene Gründe, und der falsche Rat („längerer Zeitraum“) führt nur im Kreis.
    /// </summary>
    private static BoersenFehler KorbZuKurz(string[] symbole, (List<Kerze> Kerzen, BoersenMeta Meta)[] roh,
        int[] eigene, int gemeinsam, int takte, BoersenTakt.Info takt)
    {
        var knapp = Array.IndexOf(eigene, eigene.Min());
        var name = $"{roh[knapp].Meta.Name} ({symbole[knapp]})";
        var kopf = $"Im Takt „{takt.Name}“ haben diese Wertpapiere nur {takte} gemeinsame Takte, gebraucht "
            + $"werden gut {BoersenQAgent.Vorlauf + 60}. ";
        // Feine Kerzen, und selbst das knappste Papier hätte deutlich mehr: Dann haben die Börsen
        // zu verschiedenen Uhrzeiten offen (Tokio und Frankfurt überschneiden sich gar nicht).
        if (takt.Intervall is "5m" or "15m" or "60m" && gemeinsam < eigene[knapp] / 2)
            return new(kopf + "Ihre Börsen haben zu verschiedenen Uhrzeiten offen. Nimm den Takt „1 Tag“ – "
                + "dort zählt der Kalendertag, und die Papiere passen zusammen.");
        if (takt.Buendel > 1 || takt.Intervall is "1wk" or "1mo")
            return new(kopf + $"Der Takt ist dafür zu grob: Die kürzeste Reihe, {name}, beginnt am "
                + $"{Tag(roh[knapp].Kerzen[0].Ts)}. Nimm einen feineren Takt, etwa „1 Tag“.");
        return new(kopf + $"{name} gibt es beim Kursdienst erst seit {Tag(roh[knapp].Kerzen[0].Ts)}. "
            + "Ein längerer Zeitraum hilft da nicht – nimm dieses Papier heraus oder einen feineren Takt.");
    }

    // ───────────────────────────── Schritt 2: wählen ─────────────────────────────

    /// <summary>Was für eine Stellung herauskam: je Papier das Gedächtnis, dazu die beste Umschichtung.</summary>
    /// <param name="NichtVergleichbar">
    /// Umschichtungen, die zu selten im Markt lagen, um mit den übrigen verglichen zu werden – sie
    /// sind aus der Wahl heraus, stehen aber weiter in der Tabelle.
    /// </param>
    private sealed record KorbWahl(BoersenKorbLauf.KorbPapier[] Papiere, BoersenKorbLauf.KorbStrategie[] Strategien,
        BoersenKorbLauf.KorbLauf[] Laeufe, int Beste, int[] NichtVergleichbar,
        KorbFein Fein, (KorbFein F, BoersenKorbLauf.KorbLauf L, double Streng)[] Suche);

    /// <summary>
    /// Notbremse, Verkaufsanteil, Stufenprofil und Einsatzhöhe für den Korb – auf der gewählten
    /// Umschichtung, über dem Lernteil. Dasselbe wie im Einzel-Training, nur dass hier **eine**
    /// Wahl für den ganzen Korb gilt: Die Papiere teilen sich eine Kasse und eine Umschichtung,
    /// eine Bremse je Papier wäre eine andere Strategie und nicht mehr dieselbe Zahl.
    ///
    /// <para>Zum Schluss die Feinsuche um den besten Wert (±15 % und ±30 % auf Höhe und
    /// Bremsweite) – ein grobes Raster trifft nur die Gegend des Optimums.</para>
    /// </summary>
    /// <summary>
    /// Welche Kauffreuden das Korb-Training durchprobiert. 0 ist der wichtigste Wert: Er sagt,
    /// was der Lerner von sich aus täte. Alles darüber ist eine Übersteuerung, die jeder Handel
    /// mit Gebühr bezahlt – sie muss sich also gegen die 0 beweisen.
    /// </summary>
    /// <summary>
    /// Die Kauffreude-Leiter – gemeinsam für Korb und einzelnes Papier (beide Dateien sind
    /// dieselbe partielle Klasse) und dieselbe, die im Formular zur Auswahl steht. Wer eine davon
    /// ändert, muss die anderen mitziehen, sonst lässt sich ein gefundener Wert nicht
    /// zurückschreiben.
    /// </summary>
    private static double[] KaufFreuden => BoersenTief.Wahl<double[]>([0, 4, 8, 12, 15, 22, 30, 40, 50, 65, 80, 100],
        [0, 2, 4, 6, 8, 10, 12, 15, 18, 22, 26, 30, 35, 40, 45, 50, 60, 70, 80, 100]);

    // Fünfmal so viele Werte im Kauftraining, zwanzigmal so viele im Tiefentraining (Wunsch vom 27.12.2026). Unten dichter: Dort
    // ändert ein kleiner Schritt am meisten. Die groben Raster behalten die kurze Leiter, sonst wüchse jede Kreuzung mit.
    private static readonly double[] FreudenFeinKauf = Leiter(60), FreudenFeinTief = Leiter(400);
    private static double[] Leiter(int n) => [.. Enumerable.Range(0, n).Select(i => Math.Round(100 * Math.Pow(i / (n - 1.0), 1.3), 2))];
    private static double[] KaufFreudenFein => BoersenTief.Wahl(FreudenFeinKauf, FreudenFeinTief);
    /// <summary>An so vielen verschiedenen Einstellungen läuft die feine Leiter ganz durch.</summary>
    private static int FreudenStellen => BoersenTief.Wahl(5, 10);

    /// <summary>
    /// Welche Mindesthaltedauern durchprobiert werden – in Takten, aber gedacht in Zeit:
    /// nichts, etwa ein Tag, etwa drei Tage, etwa zwei Wochen. Eine feste Zahl wie „10 Takte“
    /// wäre im Stundentakt eineinhalb Tage und im Wochentakt zehn Wochen.
    /// </summary>
    private static int[] HaltePlan(BoersenTakt.Info takt, int lernteil)
    {
        var jeTag = Math.Max(1, (int)Math.Round(BoersenTakt.TagSek / Math.Max(1, takt.KalenderSek)));
        return [0, .. new[] { 1, 3, 14, 30, 63, 126 }.Select(t => jeTag * t).Where(x => x > 0 && x <= Math.Min(2000, lernteil / 2)).Distinct()];
    }

    private static (KorbFein Beste, (KorbFein, BoersenKorbLauf.KorbLauf, double)[] Alle) KorbFeinSuche(
        KorbGrundlage g, TrainingStellung e, BoersenKorbLauf.KorbPapier[] papiere,
        BoersenKorbLauf.KorbStrategie strategie)
    {
        var uhr = System.Diagnostics.Stopwatch.StartNew();
        // ── Gemessen am ZAPPELIGSTEN Papier, nicht am ruhigsten ──
        // Hier stand bis eben das Gegenteil, mit einer Begründung, die sich selbst widerspricht:
        // Am ruhigsten Papier gemessen kommen die ENGSTEN Weiten heraus – und die gelten dann für
        // alle, auch für das Papier, das fünfmal so stark schwankt. Genau so entstand eine Bremse
        // von 1,1 Prozent für einen Korb mit einem Papier, das 105 Prozent im Jahr schwankt: Sie
        // riss 105-mal im Lernteil und 51-mal im Prüfteil.
        //
        // Weil eine Bremse für den ganzen Korb gilt, muss sie das Zappeln des unruhigsten Papiers
        // aushalten. Alles andere ist ein Reißwolf für genau dieses Papier.
        var leitAnalyse = papiere.OrderByDescending(x => x.Analyse.SchwankungTakt).First().Analyse;
        var varianten = BremsVarianten(e.Verlust, leitAnalyse);
        var anteile = BremsAnteile(e.VerkaufAnteil);
        // Dieselben Ziele wie beim einzelnen Papier, gemessen am unruhigsten – plus „keine“.
        var sl = leitAnalyse.SchwankungTakt > 0 ? leitAnalyse.SchwankungTakt : 1;
        var mitnahmen = new List<(double Pct, double Anteil)> { (0, 100) };
        foreach (var mal in new[] { 2.5, 4.0, 6.0, 9.0, 13.0, 19.0 })
            foreach (var an in new[] { 33.0, 50.0, 100.0 })
                mitnahmen.Add((Math.Round(Math.Clamp(sl * mal, 1, 200), 1), an));

        List<KorbFein> Plan(IEnumerable<(string Bezug, double Pct, string Woher)> br,
            IEnumerable<double> faktoren, IEnumerable<BoersenStufen.Profil> profile, bool fein,
            IEnumerable<double>? weiten = null) =>
            [.. from b in br from f in faktoren from pr in profile
                from a in anteile from w in weiten ?? [1.0]
                // Die Gewinnmitnahme kostet nichts an Lernzeit: Sie ändert die Gebühr nicht und
                // damit auch die Tabellen nicht – es ist nur ein weiterer Durchlauf.
                from mn in mitnahmen
                select new KorbFein(b.Bezug, b.Pct, b.Woher, a, pr.Id, pr.Name, f, fein, w,
                    e.Stufen, mn.Pct, mn.Anteil, e.KaufFreude)];

        var grob = Plan(varianten.Select(v => (v.Bezug, v.Prozent, v.Woher)),
            HoehenFaktoren, e.Profile, false,
            // Die eingestellte Rasterweite ist auch hier der Ausgangspunkt, wie beim einzelnen Papier.
            RasterWeiten.Select(w => Math.Round(Math.Clamp(w * (e.RasterWeite > 0 ? e.RasterWeite : 1), 0.1, 6), 3)));

        // Die Drittel des Lernteils – Grundlage der Gegenprobe (BoersenWahl.Streng).
        // Drei Abschnitte statt einer zweiten Hälfte: Eine Einstellung muss in mindestens zwei
        // von dreien taugen. Das kostet drei Läufe je Kandidat statt einem, und genau dorthin
        // gehört die Rechenzeit – mehr Kandidaten machen den Prüfteil schlechter, mehr Prüfung
        // je Kandidat macht ihn besser.
        var spanne = g.Grenze - g.Beginn;
        var ergebnisse = new List<(KorbFein, BoersenKorbLauf.KorbLauf)>();
        var zweite = new Dictionary<KorbFein, double>();
        var dritte = new Dictionary<KorbFein, double[]>();
        // Vorsprung vor dem Halten, streng: der kleinere aus ganzem Lernteil und mittlerem Drittel.
        var vorsprung = new Dictionary<KorbFein, double>();

        // Gerechnet wird **nach Höhe gruppiert**: Die Tabellen hängen an der Höhe (an ihr hängt
        // die Gebühr), und KorbPapier trägt sie in einem Feld. Die Papiere je Höhe einmal
        // umzustellen und dann alle Varianten dieser Höhe nebenläufig zu rechnen ist sicher –
        // sie innerhalb eines Parallel.For umzustellen wäre ein Wettlauf, bei dem ein Lauf mit
        // den Tabellen einer fremden Höhe rechnet und niemand es der Zahl ansieht.
        // Pause: null = wie eingestellt, 0 = keine, -1 = aus den Kursen jedes Papiers.
        var pausenVorher = papiere.Select(x => x.Pause).ToArray();
        int PauseFuer(int p, int? pause) => pause is null ? pausenVorher[p] : pause < 0 ? papiere[p].Analyse.PauseTakte : 0;
        // Eine Rasterzeile der Korb-Automatik (Voll = false): Pause und Stufenzahl stehen dort schon im Raster.
        var voll = e.Voll;

        void Laufen(List<KorbFein> plan, Action<int>? melden = null)
        {
            // An Höhe, Rasterweite und Stufenzahl hängen die gelernten Tabellen. Jede Gruppe bekommt eigene
            // Papiere, damit alle gleichzeitig laufen: Beim Nachschärfen hat fast jede Einstellung ihre eigene Weite.
            var gruppen = plan.GroupBy(f => (Math.Round(f.Faktor, 4), Math.Round(f.RasterWeite, 4), f.Stufen, f.Pause, f.Gedaechtnis)).ToArray();
            var eigene = gruppen.Select(_ => new BoersenKorbLauf.KorbPapier[papiere.Length]).ToArray();
            Parallel.For(0, gruppen.Length * papiere.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, n =>
            {
                var (gr, p) = (n / papiere.Length, n % papiere.Length);
                var (hoehe, rw, st, pause, ged) = gruppen[gr].Key;
                var teil = Math.Max(1, Math.Round(g.Gesamt * hoehe / papiere.Length / st, 2));
                eigene[gr][p] = papiere[p].Mit(g.Raster(p, rw), g.Tabellen(p, KorbFein.GedaechtnisVon(ged, p, papiere[p].Q), teil, rw), PauseFuer(p, pause));
            });
            var liste = gruppen.SelectMany((gr, n) => gr.Select(f => (F: f, Papiere: eigene[n]))).ToArray();
            var aus = new (KorbFein, BoersenKorbLauf.KorbLauf)[liste.Length];
            var drittel = new double[liste.Length][];
            var vorne = new double[liste.Length];
            Parallel.For(0, liste.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            {
                var (f, meine) = liste[i];
                aus[i] = (f, KorbSpielen(g, e, meine, strategie, g.Beginn, g.Grenze, kurve: false, f));
                // Dieselbe Einstellung noch einmal über jedes Drittel des Lernteils einzeln.
                // Wer über das Ganze glänzt, aber nur in einem Abschnitt, hat ein glückliches
                // Stück erwischt und über den Rest gemittelt – genau die Einstellung, die im
                // Prüfteil durchfällt. Gewertet wird der mittlere der drei Werte.
                var (d, vor) = (new double[3], new double[3]);
                for (var t = 0; t < 3; t++)
                {
                    var von = g.Beginn + spanne * t / 3;
                    var bis = t == 2 ? g.Grenze : g.Beginn + spanne * (t + 1) / 3;
                    var l = KorbSpielen(g, e, meine, strategie, von, bis, kurve: false, f);
                    d[t] = g.LernerStart > 0 ? (l.Endwert / g.LernerStart - 1) * 100 : 0;
                    vor[t] = g.LernerStart > 0 ? (l.Endwert - l.Halten) / g.LernerStart * 100 : 0;
                }
                vorne[i] = BoersenWahl.Streng(g.LernerStart > 0 ? (aus[i].Item2.Endwert - aus[i].Item2.Halten) / g.LernerStart * 100 : 0, vor[0], vor[1], vor[2]);
                drittel[i] = d;
                melden?.Invoke(liste.Length);
            });
            ergebnisse.AddRange(aus);
            for (var i = 0; i < liste.Length; i++)
            {
                zweite[liste[i].F] = BoersenWahl.Mittlerer(drittel[i][0], drittel[i][1], drittel[i][2]);
                dritte[liste[i].F] = drittel[i];
                vorsprung[liste[i].F] = vorne[i];
            }
        }

        // Das Startguthaben ist immer das eingestellte, bei jeder Einsatzhöhe. Vorher rechnete
        // KorbSpielen bei kleinerem Einsatz auch mit weniger Startguthaben, der Bericht aber mit dem vollen:
        // Bei halber Höhe sah das wie 50 % Verlust aus.
        static double Ertr(KorbGrundlage g, KorbFein f, BoersenKorbLauf.KorbLauf l)
        {
            return g.LernerStart > 0 ? (l.Endwert / g.LernerStart - 1) * 100 : 0;
        }
        // Gewertet wird die schlechtere aus ganzem Lernteil und mittlerem Drittel.
        double Streng((KorbFein F, BoersenKorbLauf.KorbLauf L) x) =>
            BoersenWahl.Streng(Ertr(g, x.F, x.L), zweite.TryGetValue(x.F, out var h) ? h : Ertr(g, x.F, x.L));
        double Abw(KorbFein f) => BoersenWahl.Abweichung(f.BremsBezug == "hoch", f.Verlust, e.Verlust,
            f.Profil != "gleich", f.Faktor, f.VerkaufAnteil, e.VerkaufAnteil)
            + Math.Abs(f.RasterWeite - (e.RasterWeite > 0 ? e.RasterWeite : 1))
            // Und die Stufenzahl: Bei gleichem Ergebnis gewinnt die eingetragene.
            + Math.Abs(f.Stufen - e.Stufen) / 8.0
            // Bei Gleichstand gewinnt, was länger im Markt bleibt.
            - Math.Max(0, f.KaufFreude) / 100.0
            - f.MindestHalten / 100.0
            // Die Sturmwarnung sagt voraus, dass auf Unruhe Verlust folgt. Das stimmt oft, aber
            // nicht immer – in einer Erholung kostet sie den ganzen Aufschwung.
            + (f.SturmFaktor > 0 ? 0.3 : 0)
            + (f.KaufSatz.Length > 0 ? 0.3 : 0);

        static double KorbQuote((KorbFein F, BoersenKorbLauf.KorbLauf L) x) => TrainingStellung.Quote(x.L.Kaeufe + x.L.Verkaeufe, x.L.Takte);
        static bool Reiss((KorbFein F, BoersenKorbLauf.KorbLauf L) x) =>
            BoersenWahl.Reisswolf(x.L.Notbremsen, x.L.Verkaeufe);

        (KorbFein, BoersenKorbLauf.KorbLauf) Sieger(IReadOnlyList<(KorbFein, BoersenKorbLauf.KorbLauf)> aus) =>
            BoersenWahl.WaehlenOhneReisswolf(aus, Streng, x => Abw(x.Item1), Reiss);
        // Schlägt das Halten im ganzen Lernteil und in mindestens zwei seiner drei Drittel.
        bool Plus((KorbFein F, BoersenKorbLauf.KorbLauf L) x) => vorsprung[x.F] > 0 && !Reiss(x);

        // Zuerst die Haltedauer, mit den Vorgaben; das große Raster sucht damit weiter (siehe HaltenZuerst beim einzelnen Papier).
        Laufen([.. HaltePlan(g.Takt, g.Grenze - g.Beginn).Select(h => new KorbFein("einstand", e.Verlust, "Vorgabe", e.VerkaufAnteil, e.Grundprofil, "Vorgabe", 1, false,
            e.RasterWeite > 0 ? e.RasterWeite : 1, e.Stufen, 0, 100, e.KaufFreude) { MindestHalten = h })]);
        var zuerst = ergebnisse.Count;
        var halten = Sieger(e.Nah(ergebnisse, KorbQuote)).Item1.MindestHalten;
        Laufen([.. grob.Select(f => f with { MindestHalten = halten })], g.Melden);

        var spitze = Sieger(e.Nah(ergebnisse, KorbQuote)).Item1;

        // Feinsuche: Bremsweite enger um den Scheitelpunkt.
        var feinPlan = new List<KorbFein>();
        foreach (var bf in new[] { 0.7, 0.85, 1.15, 1.3 })
            feinPlan.Add(spitze with
            {
                Verlust = Math.Round(Math.Clamp(spitze.Verlust * bf, 1, 90), 1),
                Woher = "Feinsuche um den besten Wert",
                AusFeinsuche = true,
            });
        // Und die Lageeinteilung enger um die beste Weite. Teuerster Teil: Jede Weite braucht für
        // jedes Papier ein eigenes Raster und eigene Tabellen.
        foreach (var rf in new[] { 0.8, 1.25 })
            feinPlan.Add(spitze with { RasterWeite = Math.Round(spitze.RasterWeite * rf, 3), AusFeinsuche = true });
        // Die Stufenzahl: am Scheitelpunkt und nicht im groben Raster, sonst vervierfachte sie die
        // ganze Suche. Der Gesamteinsatz bleibt gleich, nur seine Aufteilung ändert sich.
        var ohneZahl = feinPlan.Count;
        foreach (var (st, pr, bf) in voll ? e.StufenKreuz(spitze.Stufen) : [])
            feinPlan.Add(spitze with
            {
                Stufen = st, Profil = pr.Id, ProfilName = pr.Name, AusFeinsuche = true,
                Verlust = bf == 1 ? spitze.Verlust : Math.Round(Math.Clamp(spitze.Verlust * bf, 1, 90), 1),
                Woher = bf == 1 ? spitze.Woher : "Suche nach der Stufenzahl",
            });
        // ── Die Kauffreude ──
        // Sie kostet nichts an Lernzeit: Sie ändert die Gebühr nicht und damit die gelernten
        // Tabellen nicht, sie verschiebt nur, wie knapp „kaufen“ hinter dem Sieger liegen darf.
        // Die Automatik probiert sie zwar im Raster, aber das abschließende Training übernahm
        // bisher einfach ihren Fund – jetzt sucht es selbst, mit allen Gedächtnissen und der
        // gefundenen Bremse.
        var mitZahl = feinPlan.Count;
        foreach (var (st, pr) in voll ? e.KursKreuz() : [])
            feinPlan.Add(spitze with { Stufen = st, Profil = pr.Id, ProfilName = pr.Name, AusFeinsuche = true });
        var mitKurs = feinPlan.Count;
        foreach (var (anteil, staerke) in voll ? e.VerkaufKreuz() : [])
            feinPlan.Add(spitze with { VerkaufAnteil = anteil, Profil = BoersenStufen.MitVerkauf(spitze.Profil, staerke).Id, AusFeinsuche = true });
        var mitVerkauf = feinPlan.Count;
        foreach (var kf in e.Freuden(KaufFreuden).Where(x => Math.Abs(x - spitze.KaufFreude) > 0.5))
            feinPlan.Add(spitze with { KaufFreude = kf, AusFeinsuche = true });
        // ── Die Mindesthaltedauer ──
        // Die direkteste Bremse gegen Gebühren, und im Korb wiegt sie schwerer als beim einzelnen
        // Papier: Jede Umschichtung handelt zweimal und kostet damit zweimal.
        foreach (var hl in HaltePlan(g.Takt, g.Grenze - g.Beginn).Where(x => x != spitze.MindestHalten))
            feinPlan.Add(spitze with { MindestHalten = hl, AusFeinsuche = true });
        // ── Die Sturmwarnung ──
        // Sie kostet kein Neulernen: Der Lerner lernt weiter AUCH aus den Krisen, er handelt in
        // ihnen nur nicht. Krisen aus den Kursen zu schneiden wäre das Gegenteil – dann wüsste er
        // gar nicht, was eine Krise ist, und der Prüfteil prüfte nichts mehr.
        foreach (var sw in SturmVarianten.Where(x => x.Faktor > 0))
            feinPlan.Add(spitze with
            {
                SturmFaktor = sw.Faktor, SturmRaus = sw.Raus, SturmName = sw.Name, AusFeinsuche = true,
            });
        // Mit gewünschter Handelsquote Haltedauer und Kauffreude auch zusammen: Einzeln reicht oft keine von beiden.
        if (e.QuoteAktiv)
            feinPlan.AddRange(from hl in HaltePlan(g.Takt, g.Grenze - g.Beginn) where hl > 0 from kf in e.Freuden(KaufFreuden)
                              where Math.Abs(kf - spitze.KaufFreude) > 0.5
                              select spitze with { MindestHalten = hl, KaufFreude = kf, AusFeinsuche = true });
        Laufen(feinPlan);

        // ── Haltedauer, Sturmwarnung, Pause und Kauffreude zusammen, um den jetzigen Sieger ──
        // Bis hier änderte jeder Versuch nur eine davon, also konnten nie zwei gemeinsam gewinnen.
        var kreuz = new List<KorbFein>();
        var satzZahl = 0;
        var saetze = voll && e.KaufSaetze ? BoersenKaufSatz.Alle : [];
        if (voll)
        {
            var mitte = Sieger(e.Nah(ergebnisse, KorbQuote)).Item1;
            int?[] pausen = pausenVorher.Any(x => x > 0) ? [null, 0] : papiere.Any(x => x.Analyse.PauseTakte > 0) ? [null, -1] : [null];
            kreuz.AddRange(from hl in HaltePlan(g.Takt, g.Grenze - g.Beginn) from sw in SturmVarianten from pa in pausen
                           from kf in BoersenTief.An || e.QuoteAktiv ? e.Freuden(KaufFreuden) : [mitte.KaufFreude]
                           select mitte with { MindestHalten = hl, SturmFaktor = sw.Faktor, SturmRaus = sw.Raus,
                               SturmName = sw.Name, Pause = pa, KaufFreude = kf, AusFeinsuche = true });
            kreuz.RemoveAll(zweite.ContainsKey);
            Laufen(kreuz);
            // Die feine Kauffreude an den besten Einstellungen, die sich in etwas anderem als der Kauffreude unterscheiden
            if (!e.FreudeFest)
            {
                var freudenPlan = (from z in ergebnisse.OrderBy(x => e.Fern(KorbQuote(x))).ThenByDescending(x => Streng(x)).Select(x => x.Item1).DistinctBy(x => x with { KaufFreude = 0, AusFeinsuche = false }).Take(FreudenStellen)
                                   from kf in KaufFreudenFein select z with { KaufFreude = kf, AusFeinsuche = true }).ToList();
                freudenPlan.RemoveAll(zweite.ContainsKey);
                Laufen(freudenPlan);
                kreuz.AddRange(freudenPlan);
            }
            // Kaufsätze neben dem Lerner, an mehreren verschiedenen Einstellungen
            if (saetze.Length > 0)
            {
                var satzPlan = (from z in ergebnisse.OrderBy(x => e.Fern(KorbQuote(x))).ThenByDescending(x => Streng(x)).Select(x => x.Item1).DistinctBy(x => x with { KaufFreude = 0, AusFeinsuche = false }).Take(FreudenStellen)
                                from sa in saetze from kf in e.FreudeFest ? [z.KaufFreude] : new[] { z.KaufFreude, 0, 15, 50 }.Distinct()
                                select z with { KaufSatz = sa, KaufFreude = kf, AusFeinsuche = true }).ToList();
                satzPlan.RemoveAll(zweite.ContainsKey);
                Laufen(satzPlan);
                satzZahl = satzPlan.Count;
            }
        }
        var scharf = 0;

        // ── Nachschärfen, wie beim einzelnen Papier (NachRunden) ──
        // Es legt das Gitter über den GANZEN Bereich dichter, statt sich um den bisherigen Sieger
        // zusammenzuziehen (benchmarks/05-nachschaerfen.py): Das enge Fenster glaubt seinem ersten
        // Treffer und kommt nie wieder davon los.
        if (voll)
        {
            // Von zehn Ausgangspunkten aus, wie beim einzelnen Papier (NachStarts).
            static KorbFein Schluessel(KorbFein f) => f with { Woher = "", AusFeinsuche = false, SturmName = "" };
            var bekannt = ergebnisse.Select(x => Schluessel(x.Item1)).ToHashSet();
            var passend = e.Nah(ergebnisse, KorbQuote);
            var sauber = passend.Where(x => !Reiss(x)).ToArray();
            List<((KorbFein, BoersenKorbLauf.KorbLauf) Zeile, string Name)> Starts((KorbFein, BoersenKorbLauf.KorbLauf)[] aus, int anzahl) => BoersenWahl.Startpunkte(aus,
                BoersenWahl.WaehlenOhneReisswolf(aus, Streng, x => Abw(x.Item1), Reiss), anzahl, Streng,
                [x => x.Item1.Stufen == 1 ? "1 Stufe" : $"{x.Item1.Stufen} Stufen", x => "Verteilung: " + x.Item1.ProfilName,
                    x => $"Kauffreude {Fmt(x.Item1.KaufFreude, 0)}", x => $"Rasterweite {Fmt(x.Item1.RasterWeite, 2)}",
                    x => x.Item1.BremsBezug == "hoch" ? "Notbremse am Höchstkurs" : "Notbremse am Einstand",
                    x => x.Item1.GewinnPct > 0 ? "mit Gewinnmitnahme" : "ohne Gewinnmitnahme"]);
            // Wie beim einzelnen Papier: die Hälfte überall, die andere im Gebiet des Seeds.
            var gut = sauber.Length > 0 ? sauber : [.. passend];
            var gebiet = SeedGebiet.Zu(e.Seed, gut.Select(x => x.Item1.Verlust), e.Zahlen(StufenZahlen).Length > 1);
            bool Drin(KorbFein f) => gebiet.Drin(f.Verlust, f.RasterWeite, f.Stufen);
            var zeit = new Nachschaerfrunden(g.Nutzer, e.Runden, e.Nach);
            if (gut.Any(Plus)) zeit.PlusErreicht();
            List<((KorbFein, BoersenKorbLauf.KorbLauf) Zeile, string Name)> starts = [];
            List<(KorbFein, BoersenKorbLauf.KorbLauf)>[] gruppen = [];
            int[] versuche = [];
            var frei = 0;
            Beginnen([.. gut.Where(x => zeit.ImPlus ? Plus(x) : true)], gut);

            // Wie beim einzelnen Papier: am Anfang und noch einmal, sobald das Halten geschlagen ist.
            void Beginnen((KorbFein, BoersenKorbLauf.KorbLauf)[] aus, (KorbFein, BoersenKorbLauf.KorbLauf)[] rest)
            {
                Startpunkte();
                var drin = BoersenWahl.Auffuellen(NachStarts / 2, Starts, aus.Where(x => Drin(x.Item1)).ToArray(), rest.Where(x => Drin(x.Item1)).ToArray());
                starts = BoersenWahl.Auffuellen(NachStarts - drin.Count, Starts, aus, rest);
                frei = starts.Count;
                starts.AddRange(drin.Select(x => (x.Zeile, "Gebiet des Seeds: " + x.Name)));
                gruppen = [.. starts.Select(x => new List<(KorbFein, BoersenKorbLauf.KorbLauf)> { x.Zeile })];
                versuche = new int[starts.Count];
            }
            void Startpunkte()
            {
                for (var k = 0; k < starts.Count; k++)
                    if (versuche[k] > 0) g.Startpunkte.Add((starts[k].Name, Streng(starts[k].Zeile), Streng(Bester(gruppen[k])), versuche[k]));
            }
            (KorbFein, BoersenKorbLauf.KorbLauf) Bester(List<(KorbFein, BoersenKorbLauf.KorbLauf)> gruppe) => Sieger(e.Nah(gruppe, KorbQuote) is var nah
                && zeit.ImPlus && nah.Where(x => Plus(x)).ToArray() is { Length: > 0 } plus ? plus : nah);

            var freuden = e.Freuden(KaufFreudenFein);
            var zahlen = e.Zahlen(StufenZahlen);
            double[] verkaeufe = [0, .. e.Verkaufsstaerken];
            double[] kurse = [e.Kurs ?? 0, .. e.Kursstaerken];
            var halteplan = HaltePlan(g.Takt, g.Grenze - g.Beginn).ToArray();
            int?[] pausen = papiere.Any(x => x.Analyse.PauseTakte > 0) ? [null, 0, -1] : [null];
            var stand = g.Tabellenstand();
            var wuerfel = new Random(e.Seed);
            double[] verkaufAnteile = e.VerkaufSuchen ? [.. e.VerkaufKreuz().Select(x => x.Anteil).Distinct()] : anteile;
            T Eins<T>(IReadOnlyList<T> liste) => liste[wuerfel.Next(liste.Count)];

            var fenster = papiere.Select(x => GedaechtnisSpanne(x.Analyse, g.Takt, e.Charakter)).ToArray();
            int[] schrauben = [.. Enumerable.Range(0, 13), .. BoersenVersuch.Gedaechtnis > 0 ? new[] { 13 } : [], .. saetze.Length > 0 ? new[] { 14 } : []];
            string[] satzWahl = ["", "", .. saetze];
            KorbFein Mischen(KorbFein f)
            {
                foreach (var was in schrauben.OrderBy(_ => wuerfel.Next()).Take(wuerfel.Next(2, 5)).ToArray())
                    f = was switch
                    {
                        0 => f with { Verlust = Math.Round(Math.Clamp(f.Verlust * (0.4 + 1.6 * wuerfel.NextDouble()), 1, 90), 1) },
                        1 => f with { BremsBezug = f.BremsBezug == "hoch" ? "einstand" : "hoch" },
                        2 => f with { RasterWeite = Math.Round(Math.Clamp(f.RasterWeite * Eins([0.8, 0.9, 1.1, 1.25]), 0.2, 4), 2) },
                        3 => Eins(mitnahmen) is var mn ? f with { GewinnPct = mn.Pct, GewinnAnteil = mn.Anteil } : f,
                        4 => f with { KaufFreude = Eins(freuden) },
                        5 => f with { Pause = Eins(pausen) },
                        6 => f with { MindestHalten = Eins(halteplan) },
                        7 => Eins(SturmVarianten) is var sw ? f with { SturmFaktor = sw.Faktor, SturmRaus = sw.Raus, SturmName = sw.Name } : f,
                        8 => BoersenStufen.MitVerkauf(BoersenStufen.MitKurs(Eins(e.Profile).Id, BoersenStufen.ProfilOder(f.Profil).Kurs).Id, BoersenStufen.ProfilOder(f.Profil).Verk) is var pr ? f with { Profil = pr.Id, ProfilName = pr.Name } : f,
                        9 => f with { Stufen = Eins(zahlen) },
                        11 => BoersenStufen.MitKurs(f.Profil, Eins(kurse)) is var pk ? f with { Profil = pk.Id, ProfilName = pk.Name } : f,
                        12 => f with { Profil = BoersenStufen.MitVerkauf(f.Profil, Eins(verkaeufe)).Id },
                        // Immer nur bei einem Papier: Jedes hat sein eigenes Gedächtnis.
                        13 => wuerfel.Next(papiere.Length) is var nr
                            ? f.MitGedaechtnis(nr, GedaechtnisMischen(KorbFein.GedaechtnisVon(f.Gedaechtnis, nr, papiere[nr].Q), fenster[nr], wuerfel)) : f,
                        14 => f with { KaufSatz = Eins(satzWahl) },
                        _ => f with { VerkaufAnteil = Eins(verkaufAnteile) },
                    };
                return f;
            }

            while (zeit.Weiter())
            {
                var (runde, punkte) = (zeit.Runde, zeit.Punkte);
                var plan = new List<KorbFein>();
                var woher = new Dictionary<KorbFein, int>();
                var beste = new KorbFein[starts.Count];
                Parallel.For(0, starts.Count, k => beste[k] = Bester(gruppen[k]).Item1);
                for (var k = 0; k < starts.Count; k++)
                {
                    var sp = beste[k];
                    var ziel = plan.Count + 3 * punkte;
                    void Dazu(KorbFein f)
                    {
                        f = f with { Woher = $"Nachschärfen, Runde {runde}", AusFeinsuche = true };
                        if (plan.Count < ziel && (k < frei || Drin(f)) && bekannt.Add(Schluessel(f))) { plan.Add(f); woher[f] = k; }
                    }
                    for (var i = 0; i < punkte; i++)
                    {
                        var f = 0.4 + 1.6 * zeit.Stelle(i, wuerfel);
                        Dazu(sp with { RasterWeite = Math.Round(Math.Clamp(sp.RasterWeite * f, 0.2, 4), 2) });
                        if (sp.Verlust > 0) Dazu(sp with { Verlust = Math.Round(Math.Clamp(sp.Verlust * f, 1, 90), 1) });
                        if (sp.GewinnPct > 0) Dazu(sp with { GewinnPct = Math.Round(Math.Clamp(sp.GewinnPct * f, 1, 200), 1) });
                    }
                    for (var versuch = 0; plan.Count < ziel && versuch < punkte * 40; versuch++) Dazu(Mischen(sp));
                }
                var ab = ergebnisse.Count;
                Laufen(plan);
                foreach (var x in ergebnisse.Skip(ab)) { gruppen[woher[x.Item1]].Add(x); versuche[woher[x.Item1]]++; }
                scharf += ergebnisse.Count - ab;
                Ausduennen(ergebnisse, 400_000, Reiss, x => e.Fern(KorbQuote(x)), Streng);
                foreach (var gr in gruppen) Ausduennen(gr, 40_000, Reiss, x => e.Fern(KorbQuote(x)), Streng);
                // Nicht nach jeder Runde: Was die nächste wieder braucht, soll sie nicht neu lernen.
                if (runde % 4 == 0) g.Aufraeumen(stand);
                if (!zeit.ImPlus && e.Nah(ergebnisse, KorbQuote).Where(x => Plus(x)).ToArray() is { Length: > 0 } da)
                {
                    zeit.PlusErreicht();
                    Beginnen(da, [.. e.Nah(ergebnisse, KorbQuote).Where(x => !Reiss(x))]);
                }
            }
            g.Aufraeumen(stand);
            g.Seed = ($"{e.Seed}-{zeit.Runde}", gebiet.Name);
            Startpunkte();
            g.Plus = (zeit.ImPlus, Math.Max(0, zeit.PlusAb), zeit.Runde);
        }

        if (voll)
        {
            void Zaehlen(string was, int n) { if (n > 0) g.Rechnung.Add((was, n, n * 4)); }
            Zaehlen("Haltedauer, mit den Vorgaben", zuerst);
            Zaehlen("Grobraster: Notbremse × Verkaufsanteil × Stufenverteilung × Rasterweite × Gewinnmitnahme", grob.Count);
            Zaehlen("Feinsuche: Notbremse und Rasterweite", ohneZahl);
            Zaehlen("Stufenzahl × Stufenverteilung × Notbremse", mitZahl - ohneZahl);
            Zaehlen("Betrag nach Kurs × Stufenzahl × Verteilung", mitKurs - mitZahl);
            Zaehlen("Verkaufsanteil × Abhängigkeit vom Kurs", mitVerkauf - mitKurs);
            Zaehlen("Kauffreude, Haltedauer und Sturmwarnung einzeln", feinPlan.Count - mitVerkauf);
            Zaehlen(BoersenTief.An || e.QuoteAktiv ? "Haltedauer × Sturmwarnung × Pause × Kauffreude" : "Haltedauer × Sturmwarnung × Pause", kreuz.Count);
            Zaehlen($"{saetze.Length} Kaufsätze × Kauffreude an {FreudenStellen} verschiedenen Einstellungen", satzZahl);
            Zaehlen($"Nachschärfen von {g.Startpunkte.Count} Ausgangspunkten", scharf);
        }

        var antretend = e.Nah(ergebnisse, KorbQuote);
        var gewinner = Sieger(voll && antretend.Where(x => Plus(x)).ToArray() is { Length: > 0 } imPlus ? imPlus : antretend);
        // Nur im Abschlusstraining: Die Rasterzeilen der Automatik laufen nebeneinander und teilen sich g.
        if (voll) g.Plus = g.Plus with { Erreicht = Plus(gewinner) };
        // Angezeigt wird nach der strengen Zahl sortiert, damit die Liste die Wahl erklärt und
        // nicht ihr widerspricht; der Gewinner steht oben, auch wenn eine Zeile mit größerer Zahl
        // innerhalb der Rauschmarge liegt.
        var sortiert = ergebnisse.Where(x => !x.Item1.Equals(gewinner.Item1))
            .OrderByDescending(Streng).Prepend(gewinner)
            .Select(x => (x.Item1, x.Item2, Streng(x))).ToArray();
        // Die Papiere stehen jetzt auf den Tabellen der zuletzt gerechneten Höhe – für die
        // Gewinnerhöhe zurückstellen, sonst liefe der Prüfteil mit fremden Tabellen.
        var besteHoehe = Math.Max(1, Math.Round(g.Gesamt * sortiert[0].Item1.Faktor / papiere.Length / sortiert[0].Item1.Stufen, 2));
        var besteWeite = sortiert[0].Item1.RasterWeite;
        for (var p = 0; p < papiere.Length; p++)
        {
            var q = KorbFein.GedaechtnisVon(sortiert[0].Item1.Gedaechtnis, p, papiere[p].Q);
            if (!GleichesGedaechtnis(q, papiere[p].Q))
                (papiere[p].Q, papiere[p].EinstellungName, papiere[p].Abgeleitet) = (q, GedaechtnisName(q), false);
            papiere[p].Modelle = g.Tabellen(p, papiere[p].Q, besteHoehe, besteWeite);
            papiere[p].Grund = g.Raster(p, besteWeite);
            papiere[p].Pause = PauseFuer(p, sortiert[0].Item1.Pause);
        }
        return (sortiert[0].Item1, sortiert);
    }

    /// <summary>
    /// Sucht auf dem Lernteil je Papier das beste Gedächtnis (mit dem Teilbudget, wie im
    /// Einzel-Training) und danach unter allen Umschichtungen die beste.
    /// </summary>
    /// <param name="feinSuche">
    /// Ob Notbremse, Stufenprofil und Einsatzhöhe mitgesucht werden. Die <b>Automatik</b> schaltet
    /// das ab: Sie ruft diese Wahl selbst schon in einem Raster über Verlustgrenze, Verkaufsanteil,
    /// Pause und Kauffreude auf – käme die Feinsuche in jeder Rasterzeile dazu, wäre es ein Raster
    /// im Raster und der Knopfdruck liefe minutenlang. Dort entscheidet weiter das äußere Raster.
    /// </param>
    private KorbWahl KorbWaehlen(KorbGrundlage g, TrainingStellung e, bool knapp = false, bool feinSuche = true)
    {
        var papiere = new BoersenKorbLauf.KorbPapier[g.Papiere.Length];
        // Der Betrag je Stufe gehört zur Stufenzahl dieser Rechnung; die Automatik probiert andere als g.Stufen.
        var jeStufe = Math.Max(1, Math.Round(g.Gesamt / g.Papiere.Length / e.Stufen, 2));
        for (var p = 0; p < papiere.Length; p++)
        {
            var roh = g.Papiere[p];
            var pause = e.PauseEin < 0 ? roh.Analyse.PauseTakte : e.PauseEin;
            (string Name, BoersenQLernen Q, bool Abgeleitet, double Endwert)? beste = null;
            // Jedes Gedächtnis einmal je Weitblick: der aus dem Takt abgeleitete gegen die alte
            // feste Zahl 20 (= die frühere Abzinsung 0,95). Der Lernteil entscheidet.
            foreach (var (k, w) in from k in TrainingKandidaten(roh.Analyse, g.Takt, e.Charakter, knapp)
                                   from w in TrainingWeitblicke(g.Takt) select (k, w))
            {
                var q = new BoersenQLernen
                {
                    Lernfenster = k.Lernfenster, Episoden = k.Episoden, NeuAlle = 20, Weitblick = w,
                };
                var endwert = TrainingSpielen(g.S, roh.Kerzen, g.Beginn, g.Grenze, q, g.TeilStart, jeStufe,
                    e.Stufen, e.Verlust, roh.Typ, g.Takt.MaxLernen, e.VerkaufAnteil, roh.Grund, pause,
                    kaufFreude: e.KaufFreude, modelle: g.Tabellen(p, q, jeStufe), stufenProfil: e.Grundprofil).Endwert;
                var name = TrainingWeitblicke(g.Takt).Length > 1 ? $"{k.Name}, Weitblick {w}" : k.Name;
                if (beste is null || endwert > beste.Value.Endwert) beste = (name, q, k.Abgeleitet, endwert);
            }
            var b = beste!.Value;
            papiere[p] = new BoersenKorbLauf.KorbPapier
            {
                Symbol = roh.Symbol, Name = roh.Name, Typ = roh.Typ, Kerzen = roh.Kerzen, Grund = roh.Grund,
                Analyse = roh.Analyse, Pause = pause, Q = b.Q, EinstellungName = b.Name, Abgeleitet = b.Abgeleitet,
                LernErtrag = g.TeilStart > 0 ? (b.Endwert / g.TeilStart - 1) * 100 : 0,
                Modelle = g.Tabellen(p, b.Q, jeStufe),
            };
        }

        var strategien = BoersenKorbLauf.Strategien(papiere.Length);
        var laeufe = strategien.Select(x => KorbSpielen(g, e, papiere, x, g.Beginn, g.Grenze, kurve: false)).ToArray();
        // ── Welche Umschichtung gewinnt? ──
        //
        // Nicht einfach die mit dem höchsten Endwert. Die Umschichtungen unterscheiden sich darin,
        // wie oft sie überhaupt im Markt liegen können: „Gemeinsame Kasse“ und „Jedem sein Topf“
        // halten alle Papiere gleichzeitig und kommen auf 85 bis 90 Prozent der Takte, „Nur der
        // Stärkste“ hält immer nur ein einziges und steigt auch nur ein, wenn ausgerechnet dessen
        // Lerner gerade kaufen will – gemessen kommt sie damit auf ein Fünftel der Zeit.
        //
        // Deren Zahlen gegeneinanderzuhalten ist kein Vergleich. Ein Fünftel der Zeit im Markt
        // heißt: Der ganze Ertrag stammt aus einer Handvoll Takte, in denen das ganze Geld in
        // einem einzigen Papier stand. So eine Zahl schwankt um ein Vielfaches stärker als die
        // einer Regel, die durchgehend über fünf Papiere streut – und wer aus mehreren Zahlen die
        // höchste nimmt, erwischt dann verlässlich die mit dem meisten Zufall darin, nicht die
        // beste. Genau das ist am 25.12.2026 gemeldet worden: „Nur der Stärkste“ gewann mit
        // +120 Prozent bei 20 Prozent Zeit im Markt gegen +97 Prozent bei 89 Prozent – und verlor
        // im Prüfteil 10,9 Prozent, während bloßes Halten 3,6 Prozent gebracht hätte.
        //
        // Deshalb wird gewählt, und erst danach verglichen: Eine Umschichtung tritt nur an, wenn
        // sie mindestens halb so oft im Markt lag wie die fleißigste. Die Schwelle ist bewusst
        // relativ – liegen alle niedrig, weil die Lerner schlicht kaum kaufen wollten, bleibt das
        // Feld vollständig und die Warnung weiter unten sagt, was davon zu halten ist. Die
        // Ausgeschlossenen verschwinden nicht, sie stehen weiter in der Tabelle und sind dort als
        // nicht vergleichbar gekennzeichnet.
        var meist = laeufe.Max(x => x.ImMarkt);
        var schwelle = meist / 2;
        var vergleichbar = Enumerable.Range(0, laeufe.Length).Where(i => !strategien[i].NurStaerkster && laeufe[i].ImMarkt >= schwelle).ToArray();
        // „Nur der Stärkste“ wird gezeigt, gewinnt aber nicht: Alles in einem Papier streut am meisten und hat deshalb
        // im Lernteil fast immer die größte Zahl (24 von 24 Körben), im Prüfteil aber die schlechteste (26.12.2026).
        if (vergleichbar.Length == 0) vergleichbar = [.. Enumerable.Range(0, laeufe.Length).Where(i => !strategien[i].NurStaerkster)];
        var besteStrat = vergleichbar[0];
        foreach (var i in vergleichbar) if (laeufe[i].Endwert > laeufe[besteStrat].Endwert) besteStrat = i;
        var raus = Enumerable.Range(0, laeufe.Length).Where(i => !vergleichbar.Contains(i)).ToArray();

        // Erst jetzt, auf der gewählten Umschichtung: Notbremse, Verkaufsanteil, Stufenprofil und
        // Einsatzhöhe. Nicht vorher – sonst wären es vier Suchen übereinander auf demselben
        // Lernteil, und am Ende passte alles nur noch zur Vergangenheit.
        if (!feinSuche)
        {
            // Ohne Feinsuche gilt, was eingestellt ist – als Eintrag, der genauso aussieht wie ein
            // gefundener, damit die Auswertung keinen Sonderfall kennen muss.
            var vorgabe = new KorbFein("einstand", e.Verlust, "deine Vorgabe", e.VerkaufAnteil,
                e.Grundprofil, e.Profile[0].Name, 1, false, Stufen: e.Stufen);
            return new KorbWahl(papiere, strategien, laeufe, besteStrat, raus, vorgabe,
                [(vorgabe, laeufe[besteStrat], 0)]);
        }
        var (fein, suche) = KorbFeinSuche(g, e, papiere, strategien[besteStrat]);
        // Der gewählte Lauf ersetzt den mit der Vorgabe: Sonst stünde oben eine Zahl, die diese
        // Einstellung nie erzielt hat.
        laeufe[besteStrat] = suche.First(x => x.Item1.Equals(fein)).Item2;

        // ── Die Umschichtung noch einmal, jetzt mit der gefundenen Einstellung ──
        // Sie wurde oben mit der Vorgabe gewählt, bevor irgendetwas gesucht war. Gewechselt wird nur bei einem
        // Vorsprung über der Rauschmarge.
        var spanne = g.Grenze - g.Beginn;
        double Ertrag(int i, int von, int bis) => g.LernerStart > 0
            ? (KorbSpielen(g, e, papiere, strategien[i], von, bis, kurve: false, fein).Endwert / g.LernerStart - 1) * 100 : 0;
        laeufe = [.. strategien.Select(x => KorbSpielen(g, e, papiere, x, g.Beginn, g.Grenze, kurve: false, fein))];
        var streng = Enumerable.Range(0, laeufe.Length).Select(i => BoersenWahl.Streng(
            g.LernerStart > 0 ? (laeufe[i].Endwert / g.LernerStart - 1) * 100 : 0, Ertrag(i, g.Beginn, g.Beginn + spanne / 3),
            Ertrag(i, g.Beginn + spanne / 3, g.Beginn + spanne * 2 / 3), Ertrag(i, g.Beginn + spanne * 2 / 3, g.Grenze))).ToArray();
        double Fern(int i) => e.Fern(TrainingStellung.Quote(laeufe[i].Kaeufe + laeufe[i].Verkaeufe, laeufe[i].Takte));
        var imMarkt = laeufe.Max(x => x.ImMarkt) / 2;
        var bisher = besteStrat;
        foreach (var i in Enumerable.Range(0, laeufe.Length))
            if (i != besteStrat && !strategien[i].NurStaerkster && laeufe[i].ImMarkt >= imMarkt && Fern(i) <= Fern(bisher)
                && !BoersenWahl.Reisswolf(laeufe[i].Notbremsen, laeufe[i].Verkaeufe)
                && streng[i] > streng[bisher] + BoersenWahl.Marge(streng[bisher], laeufe.Length)
                && streng[i] > streng[besteStrat]) besteStrat = i;
        raus = [.. Enumerable.Range(0, laeufe.Length).Where(i => i != besteStrat && (strategien[i].NurStaerkster || laeufe[i].ImMarkt < imMarkt))];
        if (besteStrat != bisher)
            suche = [(fein, laeufe[besteStrat], streng[besteStrat]), .. suche.Where(x => !x.Item1.Equals(fein))];
        if (e.Voll) g.Rechnung.Add(("Umschichtungen mit der gefundenen Einstellung", laeufe.Length, laeufe.Length * 4));
        return new KorbWahl(papiere, strategien, laeufe, besteStrat, raus, fein, suche);
    }

    private static BoersenKorbLauf.KorbLauf KorbSpielen(KorbGrundlage g, TrainingStellung e,
        BoersenKorbLauf.KorbPapier[] papiere, BoersenKorbLauf.KorbStrategie strategie, int von, int bis, bool kurve,
        KorbFein? fein = null, bool mitGrundstock = false, BoersenHandelsBuch? buch = null) =>
        BoersenKorbLauf.Spielen(b => Gebuehr(g.S, b), papiere, von, bis, strategie,
            g.LernerStart, g.Gesamt * (fein?.Faktor ?? 1),
            fein?.Stufen ?? e.Stufen, fein?.Verlust ?? e.Verlust, fein?.VerkaufAnteil ?? e.VerkaufAnteil, kurve,
            // −1 heißt: die eingestellte. Nur so kann 0 („aus“) ein eigener, suchbarer Wert sein –
            // und genau 0 ist der wichtigste Vergleichswert der Kauffreude.
            fein is { KaufFreude: >= 0 } kf ? kf.KaufFreude : e.KaufFreude,
            fein?.BremsBezug ?? "einstand", fein?.Profil ?? e.Grundprofil,
            fein?.GewinnPct ?? 0, fein?.GewinnAnteil ?? 100, fein?.MindestHalten ?? 0,
            fein?.SturmFaktor ?? 0, fein?.SturmRaus ?? false,
            mitGrundstock ? g.Start - g.LernerStart : 0,
            fein is { KaufSatz.Length: > 0 } ks ? [.. papiere.Select(p => g.Saetze(p).Fuer(ks.KaufSatz)!)] : null, BoersenKaufSatz.Nur(fein?.KaufSatz ?? ""), buch);

    /// <summary>
    /// Was über die Wahl der Gedächtnisse und der Umschichtung hinaus gesucht wird: Notbremse,
    /// Verkaufsanteil, Stufenprofil und Einsatzhöhe. Alles zusammen, weil es sich gegenseitig
    /// bedingt – eine engere Bremse passt nur zu bestimmten Stufen.
    /// </summary>
    private readonly record struct KorbFein(
        string BremsBezug, double Verlust, string Woher, double VerkaufAnteil,
        string Profil, string ProfilName, double Faktor, bool AusFeinsuche, double RasterWeite = 1,
        int Stufen = TrainingStufen, double GewinnPct = 0, double GewinnAnteil = 100,
        double KaufFreude = -1, int MindestHalten = 0,
        double SturmFaktor = 0, bool SturmRaus = false, string SturmName = "keine",
        int? Pause = null,
        // Nachgeschärfte Gedächtnisse einzelner Papiere, „Nummer:Lernfenster/Durchgänge/Weitblick“ mit ; dazwischen; leer = keine
        string Gedaechtnis = "",
        // Kaufsatz neben dem Lerner (BoersenKaufSatz), für alle Papiere derselbe, die Prozentzahl je Papier; leer = keiner
        string KaufSatz = "")
    {
        /// <summary>Das Gedächtnis des Papiers <paramref name="p"/>: das nachgeschärfte, sonst <paramref name="sonst"/>.</summary>
        public static BoersenQLernen GedaechtnisVon(string text, int p, BoersenQLernen sonst)
        {
            foreach (var teil in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (teil.Split(':', '/') is [var nr, var lf, var ep, var w] && int.Parse(nr) == p)
                    return new() { Lernfenster = int.Parse(lf), Episoden = int.Parse(ep), Weitblick = int.Parse(w), NeuAlle = sonst.NeuAlle, Fein = sonst.Fein };
            return sonst;
        }
        public KorbFein MitGedaechtnis(int p, BoersenQLernen q) => this with
        {
            Gedaechtnis = string.Join(';', Gedaechtnis.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(x => !x.StartsWith($"{p}:"))
                .Append($"{p}:{q.Lernfenster}/{q.Episoden}/{q.Weitblick}").Order(StringComparer.Ordinal)),
        };
        public string BremsName => $"{Fmt(Verlust)} % unter dem "
            + (BremsBezug == "hoch" ? "Höchstkurs seit dem Einstieg" : "Einstand");
    }

    /// <summary>
    /// Alle Tabellen aller Papiere auf einmal lernen. Zusammen statt Papier für Papier – das füllt
    /// die Kerne besser –, und gedeckelt wie bei den Mischern.
    /// </summary>
    private static void KorbLernen(KorbGrundlage g, string charakter, bool knapp = false)
    {
        // Je Papier, je Gedächtnis, je Weitblick – der abgeleitete tritt gegen die alte feste
        // Zahl an. Das verdoppelt diesen Schritt; er ist der teuerste des ganzen Korb-Trainings.
        var aufgaben = g.Papiere.SelectMany((x, p) =>
            from k in TrainingKandidaten(x.Analyse, g.Takt, charakter, knapp)
            from w in TrainingWeitblicke(g.Takt)
            select (P: p, Q: new BoersenQLernen
            {
                Lernfenster = k.Lernfenster, Episoden = k.Episoden, NeuAlle = 20, Weitblick = w,
            })).ToArray();
        Parallel.For(0, aufgaben.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            g.Tabellen(aufgaben[i].P, aufgaben[i].Q));
    }

    // ───────────────────────────── Die Schnittstelle ─────────────────────────────

    /// <summary>
    /// Korb-Training: mehrere Wertpapiere, ein gemeinsames Geld, und die Frage nach der richtigen
    /// Umschichtung. Verändert nichts am Depot.
    /// </summary>
    public async Task<object> KorbTrainingAsync(string nutzer, JsonObject d)
    {
        BoersenGrundwissen.Lesen(d);
        EigeneStufen(d);
        var stellung = StellungLesen(d);
        BoersenFortschritt.Starten(nutzer, 3, "Korb", "Kurse holen", schaerft: true);
        var g = await KorbLadenAsync(nutzer, d);
        g.Nutzer = nutzer;
        BoersenFortschritt.Schritt(nutzer, "Gedächtnisse lernen");
        KorbLernen(g, stellung.Charakter);
        BoersenFortschritt.Schritt(nutzer, "Einstellungen durchprobieren");
        return KorbAuswerten(g, stellung, KorbWaehlen(g, stellung));
    }

    // ───────────────────────────── Schritt 3: auswerten ─────────────────────────────

    /// <summary>Die gewählte Umschichtung einmal über den Prüfteil, und alles aufschreiben.</summary>
    private object KorbAuswerten(KorbGrundlage g, TrainingStellung e, KorbWahl wahl)
    {
        var (s, takt, achse, beginn, grenze, start, gesamt, teilEinsatz, hinweise) =
            (g.S, g.Takt, g.Achse, g.Beginn, g.Grenze, g.Start, g.Gesamt, g.TeilEinsatz, g.Hinweise);
        var gedZahl = g.Papiere.Sum(x => TrainingKandidaten(x.Analyse, g.Takt, e.Charakter).Count) * TrainingWeitblicke(g.Takt).Length;
        var (papiere, strategien, laeufe, besteStrat) = (wahl.Papiere, wahl.Strategien, wahl.Laeufe, wahl.Beste);
        // Was die Feinsuche gefunden hat, gilt ab hier – auch für den Prüfteil.
        var fein = wahl.Fein;
        var pauseEin = fein.Pause ?? e.PauseEin;
        // Auch die Kauffreude kommt jetzt aus der Suche, nicht mehr aus der Eingabe allein.
        var kaufFreude = fein.KaufFreude >= 0 ? fein.KaufFreude : e.KaufFreude;
        var verlust = fein.Verlust;
        var verkaufAnteil = fein.VerkaufAnteil;
        // Der Einsatz folgt dem Faktor in beide Richtungen – das ist ja die gesuchte Größe.
        // Das Startguthaben bleibt das eingestellte.
        gesamt = Math.Round(gesamt * fein.Faktor, 2);
        var stufenZahl = fein.Stufen;
        teilEinsatz = Math.Max(1, Math.Round(gesamt / papiere.Length / stufenZahl, 2));
        var nichtVergleichbar = wahl.NichtVergleichbar;
        var stufen = fein.Stufen;
        var symbole = papiere.Select(x => x.Symbol).ToArray();

        // Gesucht wurde nur mit dem Geld des Lerners. Das Ergebnis zählt den Grundstock mit.
        var lernerStart = g.LernerStart;
        var buch = new BoersenHandelsBuch();
        var lern = KorbSpielen(g, e, papiere, strategien[besteStrat], beginn, grenze, kurve: false, fein, mitGrundstock: true, buch);

        // Erst jetzt wird über den Prüfteil weitergelernt – nur für die gewählten Gedächtnisse.
        Parallel.For(0, papiere.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, p =>
            papiere[p].Modelle = g.TabellenBisEnde(p, papiere[p].Q, teilEinsatz, fein.RasterWeite));
        var pruef = KorbSpielen(g, e, papiere, strategien[besteStrat], grenze, achse.Length, kurve: true, fein, mitGrundstock: true, buch);

        static double Proz(double wert, double basis) => basis > 0 ? (wert / basis - 1) * 100 : 0;
        var lernErtrag = Proz(lern.Endwert, start);
        var pruefErtrag = Proz(pruef.Endwert, start);
        var pruefHalten = Proz(pruef.Halten, start);
        // Die Warnungen urteilen über den Lerner, nicht über den Grundstock, der daneben liegt.
        var lernNur = Proz(lern.Endwert - lern.Grundstock, lernerStart);
        var pruefNur = Proz(pruef.Endwert - pruef.Grundstock, lernerStart);

        // Grundstock und Lerner getrennt, damit man sieht, wer das Ergebnis getragen hat.
        object TeileZeigen(BoersenKorbLauf.KorbLauf l) => new
        {
            kernEnde = Math.Round(l.Grundstock, 2), kernErtrag = Proz(l.Grundstock, start - lernerStart),
            lernerEnde = Math.Round(l.Endwert - l.Grundstock, 2), lernerErtrag = Proz(l.Endwert - l.Grundstock, lernerStart),
            lernerRueckschlag = l.RueckschlagLerner,
        };

        string? warnung = null;

        // Der Sonderfall, der am meisten verwirrt: Im Lernteil wurde überhaupt nicht gehandelt.
        // Dann steht bei allen vier Umschichtungen dasselbe Ergebnis – das unangetastete
        // Startguthaben –, und „gewählt“ ist die erste nur, weil bei Gleichstand die erste gewinnt.
        // Ohne diesen Satz liest man die 0,0 Prozent als Ergebnis und den Sieger als Urteil.
        var lernHandel = laeufe.Sum(x => x.Kaeufe + x.Verkaeufe);
        if (lernHandel == 0)
        {
            var kostenTakte = papiere.Max(x => x.Analyse.KostenInTakten);
            var mindest = papiere.Max(x => x.Analyse.EinsatzMindestens);
            var hinUndZurueck = teilEinsatz > 0 ? Gebuehr(s, teilEinsatz) / teilEinsatz * 2 * 100 : 0;
            warnung = "Im Lernteil wurde kein einziges Mal gehandelt. Keiner der Lerner wollte in "
                + "diesem Abschnitt kaufen, deshalb steht bei allen vier Umschichtungen dasselbe: das "
                + "unangetastete Startguthaben. Die 0,0 Prozent sind kein Ergebnis, und die gewählte "
                + "Umschichtung ist nicht die beste, sondern nur die erste – bei Gleichstand gewinnt die "
                + "erste. Über das Umschichten sagt dieser Lauf nichts.";
            if (kostenTakte >= 1.5)
                warnung += $" Woran es liegt: Ein Hin und Zurück kostet bei {Fmt(teilEinsatz)} "
                    + $"{s.Settings.Currency} je Stufe rund {Fmt(hinUndZurueck)} Prozent – so weit läuft der "
                    + $"Kurs im Takt „{takt.Name}“ erst in etwa {Fmt(kostenTakte, 1)} gewöhnlichen Takten. "
                    + "Der Lerner lernt daraus das einzig Richtige: Finger weg. ";
            else
                warnung += " ";
            warnung += "Was hilft: ein gröberer Takt (im Tagestakt bewegt sich der Kurs je Takt viel "
                + "weiter, die Gebühr wiegt dann leichter)"
                + (mindest > 0 ? $", mehr Geld je Stufe (ab etwa {Fmt(mindest, 0)} {s.Settings.Currency} "
                    + "je Stufe bleibt die Gebühr unter einem halben Prozent)" : "")
                + " oder lebhaftere Wertpapiere. ";
        }

        // Wurde eine Umschichtung aus der Wahl genommen, muss das dastehen – sonst sähe es aus, als
        // hätte sie schlicht verloren, obwohl sie in der Tabelle mit der höchsten Zahl steht.
        if (nichtVergleichbar.Any(i => strategien[i].NurStaerkster))
            hinweise.Add("„Nur der Stärkste“ steht zum Vergleich in der Tabelle, kann aber nicht gewinnen: Das ganze Geld in "
                + "einem Papier schwankt am stärksten und liegt im Lernteil deshalb fast immer vorn. Im Prüfteil fällt diese Umschichtung dann oft durch.");
        nichtVergleichbar = [.. nichtVergleichbar.Where(i => !strategien[i].NurStaerkster)];
        if (lernHandel > 0 && nichtVergleichbar.Length > 0)
        {
            var namen = string.Join(", ", nichtVergleichbar.Select(i => $"„{strategien[i].Name}“"));
            var beste = nichtVergleichbar.OrderByDescending(i => laeufe[i].Endwert).First();
            hinweise.Add($"Nicht in die Wahl gekommen: {namen}. Diese Umschichtung lag nur "
                + $"{Fmt(laeufe[beste].ImMarkt, 0)} Prozent der Takte überhaupt im Markt, die fleißigste "
                + $"dagegen {Fmt(laeufe.Max(x => x.ImMarkt), 0)} Prozent. Ihr Ertrag stammt damit aus einer "
                + "Handvoll Takte, in denen das ganze Geld in einem einzigen Papier stand – so eine Zahl "
                + "schwankt um ein Vielfaches stärker als die einer Regel, die durchgehend streut, und wer "
                + "aus mehreren Zahlen die höchste nimmt, erwischt dann die mit dem meisten Zufall darin. "
                + "Sie steht weiter in der Tabelle, aber sie entscheidet nichts.");
        }

        if (lernHandel > 0 && laeufe[besteStrat].ImMarkt < 25)
            warnung = $"Diese Regel lag im Lernteil nur {Fmt(laeufe[besteStrat].ImMarkt, 0)} Prozent der Zeit "
                + "überhaupt im Markt – den Rest der Zeit lag das Geld in bar. In einem fallenden Abschnitt gewinnt "
                + "Nichtstun fast immer, über die Regel selbst sagt das dann wenig. Schau in der Tabelle unten auf "
                + "die Spalte „im Markt“: Liegen alle Regeln niedrig, wollten die Lerner schlicht kaum kaufen – "
                + "dann hilft kein Umschichten, sondern ein gröberer Takt oder ein anderes Wertpapier. ";
        // Der häufigste Grund, warum der Prüfteil einbricht, und der am wenigsten offensichtliche:
        // Die Lerner wollten dort schlicht kaum noch kaufen. Dann vergleicht man zwei verschiedene
        // Dinge – einen Abschnitt, in dem fast immer etwas im Depot lag, mit einem, in dem fast
        // immer Geld herumlag. Die Prozentzahl des Prüfteils misst dann nicht die Regel, sondern
        // die paar Male, in denen sie doch einstieg und die Notbremse zuschlug.
        if (laeufe[besteStrat].ImMarkt > 40 && pruef.ImMarkt < laeufe[besteStrat].ImMarkt / 3)
            warnung += $"Entscheidend ist hier „im Markt“: Im Lernteil lag in {Fmt(laeufe[besteStrat].ImMarkt)} % "
                + $"der Takte etwas im Depot, im Prüfteil nur in {Fmt(pruef.ImMarkt)} %. Die Lerner wollten "
                + "dort also kaum noch kaufen, und die Prüfzahl misst fast nur noch die wenigen Einstiege, "
                + "bei denen die Notbremse zuschlug. Das ist kein Urteil über die Umschichtung, sondern ein "
                + "Zeichen dafür, dass der Kursverlauf im Prüfteil ein anderer war als der, an dem gelernt "
                + "wurde. Ein gröberer Takt oder ein längerer Zeitraum hilft hier mehr als jede Stellschraube. ";
        if (lernHandel == 0) { /* steht oben schon, nicht noch einmal deuten */ }
        else if (pruefNur < 0 && lernNur > 0)
            warnung += "Im geprüften Teil hat diese Umschichtung Geld verloren, obwohl sie im Lernteil vorn lag. "
                + "Das ist das übliche Zeichen dafür, dass sie zur Vergangenheit passt und nicht zur Zukunft.";
        else if (lernNur - pruefNur > 30)
            warnung += "Der geprüfte Teil fällt deutlich schwächer aus als der Lernteil – mit Vorsicht genießen.";
        else if (pruefNur < pruefHalten)
            warnung += "Im geprüften Teil wäre es besser gewesen, den Korb einfach gleich verteilt zu kaufen und "
                + "liegen zu lassen. Das Umschichten hat hier nur Gebühren gekostet.";
        // Nur sagen, wenn wirklich etwas zu vergleichen war – bei null Handel wäre es schlicht falsch.
        if (lernHandel > 0 && strategien[besteStrat].Id == "getrennt")
            warnung = (warnung is null ? "" : warnung + " ")
                + "Gewonnen hat ausgerechnet „Jedem sein Topf“ – also gar keine Umschichtung. Bei diesen Papieren "
                + "und in diesem Zeitraum hat das Verschieben von Geld nichts gebracht.";

        var hinweis = hinweise.Count > 0 ? string.Join(" ", hinweise) : null;
        if (takt.Fein)
            hinweis = (hinweis is null ? "" : hinweis + " ")
                + $"Im Takt „{takt.Name}“ kostet jeder Handel Gebühr, und beim Umschichten wird doppelt gehandelt "
                + "– Kauf und Verkauf. In feinen Takten frisst das fast jeden Vorteil auf.";

        return new
        {
            symbole,
            takt = takt.Schluessel, taktName = takt.Name, taktTag = takt.Schluessel == "1d", taktFein = takt.Fein,
            waehrung = s.Settings.Currency, wissen = BoersenGrundwissen.An,
            von = achse[beginn], grenze = achse[Math.Min(grenze, achse.Length - 1)], bis = achse[^1],
            takteLernen = grenze - beginn, taktePruefen = achse.Length - grenze,
            grundstock = g.Grundstock <= 0 ? null : new
            {
                prozent = Math.Round(g.Grundstock * 100, 1),
                geld = Math.Round(start - lernerStart, 2),
                lerner = Math.Round(lernerStart, 2),
                gebuehren = pruef.GrundstockGebuehren,
                lern = TeileZeigen(lern), pruefung = TeileZeigen(pruef),
            },
            start, einsatz = gesamt, stufen, verlust, verkaufAnteil, kaufFreude, hinweis, freudeFest = e.FreudeFest, stufenZahlFest = e.ZahlFest,
            verkaufStaerke = BoersenStufen.ProfilOder(fein.Profil).Verk,
            verkaufVergleich = VerkaufVergleich(wahl.Suche.Select(x => (x.F.VerkaufAnteil, x.F.Profil, x.L.Endwert)), lernerStart),
            kursStaerke = BoersenStufen.ProfilOder(fein.Profil).Kurs, kursFest = e.Kurs is not null,
            kursVergleich = KursVergleich(wahl.Suche.Select(x => (x.F.Profil, x.L.Endwert)), lernerStart),
            stufenVergleich = StufenVergleich(wahl.Suche.Select(x => (x.F.Stufen, x.L.Endwert)), lernerStart),
            quoteZiel = QuoteZiel(e, TrainingStellung.Quote(laeufe[besteStrat].Kaeufe + laeufe[besteStrat].Verkaeufe, laeufe[besteStrat].Takte)),
            satz = fein.BremsBezug == "hoch"
                ? $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem höchsten Kurs seit dem Einstieg liegt"
                : $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem Einstand liegt",
            // ── Was die Feinsuche gefunden hat ──
            bremse = new
            {
                bezug = fein.BremsBezug,
                nachgezogen = fein.BremsBezug == "hoch",
                prozent = verlust,
                name = fein.BremsName,
                woher = fein.Woher,
                vorgabe = e.Verlust,
                geaendert = fein.BremsBezug == "hoch" || Math.Abs(verlust - e.Verlust) > 0.05
                    || Math.Abs(verkaufAnteil - e.VerkaufAnteil) > 0.5,
            },
            stufenProfil = fein.Profil,
            stufenProfilName = fein.ProfilName,
            stufenZahl = stufen,
            // ── Wie streng ausgewählt wurde ──
            auswahl = new
            {
                kandidaten = wahl.Suche.Length,
                schritte = Rechenschritte([("Gedächtnisse × Weitblick, je Papier", gedZahl, gedZahl),
                    ("Umschichtungen mit der Vorgabe", laeufe.Length, laeufe.Length), .. g.Rechnung]),
                seed = g.Seed.Seed, seedGebiet = g.Seed.Gebiet,
                plus = new { erreicht = g.Plus.Erreicht, ab = g.Plus.Ab, runden = g.Plus.Runden },
                startpunkte = StartpunkteZeigen(g.Startpunkte),
                bilder = BoersenQAgent.LagenZahl(BoersenTief.An) / 8,
                marge = Math.Round(BoersenWahl.Marge(
                    wahl.Suche.Length > 0 ? wahl.Suche.Max(x => x.Streng) : 0, wahl.Suche.Length), 2),
                margeAlt = Math.Round(BoersenWahl.Marge(
                    wahl.Suche.Length > 0 ? wahl.Suche.Max(x => x.Streng) : 0, 30), 2),
                ganz = Math.Round(Proz(laeufe[besteStrat].Endwert, lernerStart), 1),
                gewertet = Math.Round(
                    wahl.Suche.FirstOrDefault(x => x.F.Equals(fein)).Streng, 1),
            },
            // ── Der Weitblick ──
            // Beim Korb kann jedes Papier einen eigenen haben; hier steht, was gesucht wurde.
            weitblick = new
            {
                ausTakt = BoersenQAgent.WeitblickAus(g.Takt.KalenderSek),
                fest = BoersenQAgent.WeitblickFest,
                gesucht = TrainingWeitblicke(g.Takt).Length > 1,
                tage = g.Takt.KalenderSek > 0
                    ? Math.Round(BoersenQAgent.WeitblickAus(g.Takt.KalenderSek) * g.Takt.KalenderSek
                        / BoersenTakt.TagSek, 1) : 0,
                festTage = g.Takt.KalenderSek > 0
                    ? Math.Round(BoersenQAgent.WeitblickFest * g.Takt.KalenderSek / BoersenTakt.TagSek, 1) : 0,
                jePapier = true,
                geklammert = BoersenQAgent.WeitblickAus(g.Takt.KalenderSek) is 8 or 80,
            },
            // ── Die Sturmwarnung ──
            sturm = new
            {
                faktor = fein.SturmFaktor,
                raus = fein.SturmRaus,
                name = fein.SturmName,
                lernTakte = laeufe[besteStrat].Stuerme,
                lernAnteil = laeufe[besteStrat].Takte > 0 && g.Papiere.Length > 0
                    ? Math.Round(100.0 * laeufe[besteStrat].Stuerme
                        / (laeufe[besteStrat].Takte * g.Papiere.Length), 1) : 0,
                lernKaeufe = laeufe[besteStrat].SturmKaeufe,
                lernAusstiege = laeufe[besteStrat].SturmAusstiege,
                pruefTakte = pruef.Stuerme,
                pruefAnteil = pruef.Takte > 0 && g.Papiere.Length > 0
                    ? Math.Round(100.0 * pruef.Stuerme / (pruef.Takte * g.Papiere.Length), 1) : 0,
                pruefKaeufe = pruef.SturmKaeufe,
                pruefAusstiege = pruef.SturmAusstiege,
                // Beim Korb hat jedes Papier seine eigene Grenze – hier die des unruhigsten.
                // Beim Korb hat jedes Papier seine eigene Grenze; gezeigt wird die des
                // unruhigsten, weil die am weitesten von der Erwartung abweicht.
                grenze = fein.SturmFaktor > 0
                    ? Math.Round(g.Papiere.Max(x => x.Analyse.SchwankungTakt) * fein.SturmFaktor, 2) : 0,
                ueblich = Math.Round(g.Papiere.Max(x => x.Analyse.SchwankungTakt), 2),
                jePapier = true,
            },
            kaufSatz = fein.KaufSatz.Length == 0 ? null : new
            {
                satz = BoersenKaufSatz.Text(fein.KaufSatz, papiere[0].Kerzen, grenze), nur = BoersenKaufSatz.Nur(fein.KaufSatz),
                jePapier = papiere.Select(p => new { symbol = p.Symbol, satz = BoersenKaufSatz.Text(fein.KaufSatz, p.Kerzen, grenze) }),
            },
            // ── Die Mindesthaltedauer ──
            halten = new
            {
                takte = fein.MindestHalten,
                tage = fein.MindestHalten > 0 && g.Takt.KalenderSek > 0
                    ? Math.Round(fein.MindestHalten * g.Takt.KalenderSek / BoersenTakt.TagSek, 1) : 0,
            },
            // ── Die Gewinnmitnahme ──
            mitnahme = new
            {
                prozent = fein.GewinnPct,
                anteil = fein.GewinnAnteil,
                name = fein.GewinnPct <= 0 ? "keine"
                    : $"bei {Fmt(fein.GewinnPct)} % Gewinn {Fmt(fein.GewinnAnteil)} % verkaufen",
                woher = "aus der Bewegung des unruhigsten Papiers",
                lern = laeufe[besteStrat].Mitnahmen,
                pruef = pruef.Mitnahmen,
                satz = fein.GewinnPct > 0
                    ? (fein.GewinnAnteil < 100 ? $"Verkaufen von {Fmt(fein.GewinnAnteil)} Prozent des Bestands, wenn "
                                               : "Verkaufen, wenn ")
                        + $"der Kurs {Fmt(fein.GewinnPct)} Prozent über dem Einstand liegt"
                    : "",
            },
            stufenBetraege = Enumerable.Range(0, stufen)
                .Select(i => Math.Round(BoersenStufen.Einsatz(fein.Profil, i, (e.StufenFest ? lernerStart / papiere.Length / stufen : teilEinsatz)
                    // „Nur der Stärkste“ steckt das ganze Geld in ein Papier, seine Stufen sind also n-mal so groß.
                    * (strategien[besteStrat].NurStaerkster ? papiere.Length : 1), stufen), 2)),
            stufenErklaerung = BoersenStufen.ProfilOder(fein.Profil).Erklaerung,
            // ── Das Lageraster ──
            // Beim Korb hat jedes Papier sein eigenes, aber alle mit derselben Weite. Angezeigt
            // wird das des Papiers, das am unruhigsten läuft – dort fällt am meisten auf, wenn
            // die Einteilung nicht passt.
            raster = papiere.Select(x => x.Grund)
                .OrderByDescending(x => x.Schwankung).Select(x => new
                {
                    weite = fein.RasterWeite,
                    fest = x.Fest,
                    schwankung = Math.Round(x.Schwankung, 3),
                    trend1 = Math.Round(x.TrendGrenzen[0], 2),
                    trend2 = Math.Round(x.TrendGrenzen[1], 2),
                    vola1 = Math.Round(x.VolaGrenzen[0], 2),
                    vola2 = Math.Round(x.VolaGrenzen[1], 2),
                    gewinn = Math.Round(x.GewinnGrenze, 2),
                    lagen = papiere.Max(y => y.Modelle.Length > 0 ? y.Modelle[^1].Modell.Lagen : 0),
                    moeglich = BoersenQAgent.LagenMoeglich(x.Grenzen.Fein),
                }).First(),
            rasterWeite = fein.RasterWeite,
            einsatzVorgabe = Math.Round(g.Gesamt, 2),
            einsatzGeaendert = Math.Abs(fein.Faktor - 1) > 0.005,
            // Die Suche zum Nachlesen, das Beste zuerst.
            stufenSuche = wahl.Suche.Take(20).Select(x => new
            {
                profil = x.F.Profil,
                profilName = x.F.ProfilName,
                gedaechtnis = $"Korb · {x.F.BremsName}",
                einsatz = Math.Round(g.Gesamt * x.F.Faktor / papiere.Length / x.F.Stufen, 2),
                faktor = Math.Round(x.F.Faktor, 3),
                bremse = x.F.BremsName,
                verkaufAnteil = x.F.VerkaufAnteil,
                ertrag = Proz(x.L.Endwert, lernerStart),
                // Die Zahl, nach der wirklich gewählt wurde: die schlechtere von ganzem Lernteil
                // und zweiter Hälfte allein.
                streng = x.Streng,
                // Die Notbremse hat mehr als die Hälfte aller Verkäufe ausgelöst – dann ist sie
                // die Strategie und nicht die Sicherung. Solche Zeilen können nicht gewinnen.
                reisswolf = BoersenWahl.Reisswolf(x.L.Notbremsen, x.L.Verkaeufe),
                rasterWeite = x.F.RasterWeite,
                stufenZahl = x.F.Stufen,
                mitnahme = x.F.GewinnPct <= 0 ? "keine"
                    : $"bei {Fmt(x.F.GewinnPct)} % Gewinn {Fmt(x.F.GewinnAnteil)} % verkaufen",
                kaufFreude = x.F.KaufFreude,
                halten = x.F.MindestHalten,
                sturm = x.F.SturmName,
                rueckschlag = x.L.Rueckschlag,
                kaeufe = x.L.Kaeufe,
                notbremsen = x.L.Notbremsen,
                fein = x.F.AusFeinsuche,
                gewaehlt = x.F.Equals(fein),
            }),
            pause = pauseEin,
            pausiert = pruef.Pausiert,
            papiere = papiere.Select((x, i) => new
            {
                symbol = x.Symbol, name = x.Name, typ = x.Typ,
                einstellung = new
                {
                    name = x.EinstellungName, lernfenster = x.Q.Lernfenster, episoden = x.Q.Episoden,
                    neuAlle = x.Q.NeuAlle, abgeleitet = x.Abgeleitet, pause = x.Pause, kaufSatz = BoersenKaufSatz.Fest(fein.KaufSatz, x.Kerzen, grenze),
                    // Jedes Papier darf seinen eigenen Weitblick haben – sie sind verschieden
                    // unruhig, und was für das eine zu weit vorausgeplant ist, ist für das
                    // andere zu kurz gedacht.
                    weitblick = x.Q.Weitblick > 0 ? x.Q.Weitblick : BoersenQAgent.WeitblickFest,
                },
                lernErtrag = x.LernErtrag,
                analyse = x.Analyse,
                // Was dieses Papier im Prüfteil beigetragen hat
                beitrag = pruef.Beitrag[i],
                beitragProzent = Proz(start + pruef.Beitrag[i], start),
                haltAnteil = pruef.HaltAnteil[i],
            }).ToList(),
            strategien = strategien.Select((x, i) => new
            {
                id = x.Id, name = x.Name, erklaerung = x.Erklaerung,
                ertrag = Proz(laeufe[i].Endwert, lernerStart),
                rueckschlag = laeufe[i].Rueckschlag,
                handel = laeufe[i].Kaeufe + laeufe[i].Verkaeufe,
                umschichtungen = laeufe[i].Umschichtungen,
                umgeschichtet = laeufe[i].Umgeschichtet,
                abgeschmolzen = laeufe[i].Abgeschmolzen,
                imMarkt = laeufe[i].ImMarkt,
                gewaehlt = i == besteStrat,
                ausserKonkurrenz = wahl.NichtVergleichbar.Contains(i),
            }).OrderByDescending(x => x.ertrag).ToList(),
            gewaehlt = new
            {
                id = strategien[besteStrat].Id, name = strategien[besteStrat].Name,
                erklaerung = strategien[besteStrat].Erklaerung,
            },
            lern = new
            {
                endwert = lern.Endwert, ertrag = lernErtrag,
                halten = lern.Halten, haltenErtrag = Proz(lern.Halten, start),
                rueckschlag = lern.Rueckschlag, kaeufe = lern.Kaeufe,
                verkaeufe = lern.Verkaeufe, notbremsen = lern.Notbremsen,
                umschichtungen = lern.Umschichtungen,
                umgeschichtet = lern.Umgeschichtet,
                abgeschmolzen = lern.Abgeschmolzen,
                imMarkt = lern.ImMarkt,
                // ── Was der Handel selbst gekostet hat ──
                gebuehren = lern.Gebuehren,
                gebuehrenAnteil = start > 0 ? Math.Round(lern.Gebuehren / start * 100, 2) : 0,
                takte = lern.Takte,
                // Die Handelsquote: Ausführungen je 100 Takte. Die Zahl, mit der sich zwei
                // Einstellungen überhaupt vergleichen lassen – 698 Handel sagen allein nichts,
                // 698 auf 2622 Takte schon.
                quote = lern.Takte > 0
                    ? Math.Round(100.0 * (lern.Kaeufe + lern.Verkaeufe)
                        / lern.Takte, 1) : 0,
            },
            pruefung = new
            {
                endwert = pruef.Endwert, ertrag = pruefErtrag,
                halten = pruef.Halten, haltenErtrag = pruefHalten,
                rueckschlag = pruef.Rueckschlag, kaeufe = pruef.Kaeufe,
                verkaeufe = pruef.Verkaeufe, notbremsen = pruef.Notbremsen,
                umschichtungen = pruef.Umschichtungen,
                umgeschichtet = pruef.Umgeschichtet,
                abgeschmolzen = pruef.Abgeschmolzen,
                imMarkt = pruef.ImMarkt,
                gebuehren = pruef.Gebuehren,
                gebuehrenAnteil = start > 0 ? Math.Round(pruef.Gebuehren / start * 100, 2) : 0,
                takte = pruef.Takte,
                quote = pruef.Takte > 0
                    ? Math.Round(100.0 * (pruef.Kaeufe + pruef.Verkaeufe) / pruef.Takte, 1) : 0,
            },
            punkte = pruef.Punkte,
            diagramm = buch.Zeigen([.. papiere.Select(x => (x.Symbol, x.Name, (IReadOnlyList<Kerze>)x.Kerzen))], beginn, grenze),
            warnung,
        };
    }
}
