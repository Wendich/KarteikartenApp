namespace Karteikarten_WebApp.Services.Boerse;

// Der Korblauf: mehrere Wertpapiere, ein gemeinsames Geld, eine Umschichtungs-Regel – und sonst
// nichts. Bewusst ohne Spielstand, Datenbank und Kursdienst, damit sich diese Rechnung für sich
// allein nachrechnen lässt; die Gebühr kommt als kleine Funktion herein. Wer sie aufruft und die
// Kurse besorgt, steht in BoersenSpielKorb.cs.

public static class BoersenKorbLauf
{
    /// <summary>Höchstens so viele Wertpapiere in einem Korb.</summary>
    public const int MaxKorb = 6;

    /// <summary>Beträge unter dieser Grenze gelten als null (Rundungsreste beim Rechnen mit Stücken).</summary>
    private const double Eps = 1e-9;

    /// <summary>
    /// So weit darf ein Papier über seinen Höchstanteil hinauswachsen, bevor abgeschmolzen wird.
    /// Ohne diese Toleranz würde in fast jedem Takt ein Krümel verkauft, und die feste Gebühr
    /// fräße mehr, als das Zurechtrücken einbringt.
    /// </summary>
    private const double UeberTol = 0.15;

    /// <summary>Eine Umschichtungs-Strategie – was sie tut, steht in <see cref="Erklaerung"/>.</summary>
    public readonly record struct KorbStrategie(
        string Id, string Name, string Erklaerung,
        bool EigeneToepfe,      // true: Jedes Papier hat sein eigenes Geld (keine Umschichtung)
        double HoechstAnteil,   // Höchster Anteil des Gesamtgeldes, den ein Papier halten darf
        bool NachRuhe,          // Stufengröße umgekehrt zur Schwankung gewichten
        bool NurStaerkster);    // Nur das Papier mit dem stärksten Lauf darf gehalten werden

    public static KorbStrategie[] Strategien(int n) =>
    [
        new("getrennt", "Jedem sein Topf",
            "Das Geld wird gleichmäßig aufgeteilt, und jedes Papier wirtschaftet nur mit seinem Teil. "
            + "Verkauft eines, bleibt das Geld bei ihm liegen. Keine Umschichtung – der Vergleichsmaßstab.",
            EigeneToepfe: true, HoechstAnteil: 1.0 / n, NachRuhe: false, NurStaerkster: false),
        new("kasse", "Gemeinsame Kasse",
            "Eine Kasse für alle. Wer kaufen will, bekommt eine Stufe daraus – wird bei einem Papier Geld frei, "
            + "steht es sofort den anderen zur Verfügung. Ein Papier darf höchstens den doppelten gleichen Anteil "
            + "halten, damit nicht alles in einem landet.",
            EigeneToepfe: false, HoechstAnteil: 2.0 / n, NachRuhe: false, NurStaerkster: false),
        new("ruhe", "Gemeinsame Kasse, nach Ruhe gewichtet",
            "Wie die gemeinsame Kasse, aber die Stufen sind unterschiedlich groß: Je ruhiger ein Papier läuft, "
            + "desto größer seine Stufe. Ein Papier, das dreimal so stark schwankt, bekommt ein Drittel – so wiegen "
            + "alle etwa gleich schwer im Ergebnis.",
            EigeneToepfe: false, HoechstAnteil: 2.0 / n, NachRuhe: true, NurStaerkster: false),
        new("rotation", "Nur der Stärkste",
            "Gekauft wird nur das Papier mit dem stärksten Lauf der letzten 20 Takte, und auch das erst, wenn sein "
            + "Lerner kaufen will. Gehalten wird es dann, solange er es nicht verkaufen will – oder bis ein anderes "
            + "Papier deutlich vorbeizieht und dessen Lerner zugleich kaufen will; dann wird umgeschichtet. Zieht "
            + "ein anderes zwar vorbei, will sein Lerner aber nicht kaufen, bleibt das bisherige liegen – sonst "
            + "stünde die Regel in bar, ohne dass das jemand entschieden hätte. Die radikalste Umschichtung: Das "
            + "ganze Geld steht in einem einzigen Papier.",
            EigeneToepfe: false, HoechstAnteil: 1.0, NachRuhe: false, NurStaerkster: true),
    ];

    /// <summary>Ein Papier im Korb, fertig vorbereitet.</summary>
    public sealed class KorbPapier
    {
        public required string Symbol { get; init; }
        public required string Name { get; init; }
        public required string Typ { get; init; }
        /// <summary>Die Kerzen auf der gemeinsamen Zeitachse.</summary>
        public required List<Kerze> Kerzen { get; init; }
        /// <summary>
    /// Das Lageraster dieses Papiers. Nicht <c>init</c>, weil die Feinsuche die Rasterweite
    /// durchprobiert und die Papiere dafür je Weite einmal umstellt – zusammen mit
    /// <see cref="Modelle"/>, das zum selben Raster gehören muss.
    /// </summary>
    public required BoersenGrundlage Grund { get; set; }
        public BoersenKursAnalyse.Ergebnis Analyse { get; set; } = new();
        public BoersenQLernen Q { get; set; } = new();
        /// <summary>Pause nach einem Ausstieg, in Takten – je Papier, weil jedes anders fällt.</summary>
        public int Pause { get; set; }
        public string EinstellungName { get; set; } = "";
        public bool Abgeleitet { get; set; }
        public double LernErtrag { get; set; }
        /// <summary>Die mitgeschobenen Tabellen: ab welchem Takt welche gilt.</summary>
        public (int Ab, BoersenQModell Modell)[] Modelle { get; set; } = [];
        /// <summary>Dasselbe Papier mit anderem Raster und anderen Tabellen – so laufen mehrere Weiten gleichzeitig.</summary>
        public KorbPapier Mit(BoersenGrundlage grund, (int Ab, BoersenQModell Modell)[] modelle, int pause)
        {
            var k = (KorbPapier)MemberwiseClone();
            (k.Grund, k.Modelle, k.Pause) = (grund, modelle, pause);
            return k;
        }
    }

    /// <summary>Was ein Korblauf ergeben hat.</summary>
    public readonly record struct KorbLauf(
        double Endwert, double Halten, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen,
        int Umschichtungen, double[] Beitrag, double[] HaltAnteil, double ImMarkt, List<double[]> Punkte,
        int Pausiert = 0, double Umgeschichtet = 0, int Abgeschmolzen = 0,
        /// <summary>Wie oft die Gewinnmitnahme gegriffen hat – die Gegenrichtung zur Notbremse.</summary>
        int Mitnahmen = 0,
        /// <summary>Was alle Gebühren zusammen gekostet haben, in der Spielwährung.</summary>
        double Gebuehren = 0,
        /// <summary>Wie viele Takte der Abschnitt hatte – für „Handel je 100 Takte“.</summary>
        int Takte = 0,
        /// <summary>Wie viele Papier-Takte als Sturm galten.</summary>
        int Stuerme = 0,
        /// <summary>Wie viele Käufe die Sturmwarnung verhindert hat.</summary>
        int SturmKaeufe = 0,
        /// <summary>Wie oft die Sturmwarnung zum Ausstieg geführt hat.</summary>
        int SturmAusstiege = 0,
        /// <summary>Endwert des Grundstocks (in <c>Endwert</c> enthalten) und seine einmaligen Kaufgebühren.</summary>
        double Grundstock = 0, double GrundstockGebuehren = 0,
        /// <summary>Größter Rückschlag des Lerner-Geldes allein, ohne Grundstock.</summary>
        double RueckschlagLerner = 0);

    // ───────────────────────────── Der Lauf ─────────────────────────────

    /// <summary>
    /// Spielt einen Abschnitt mit mehreren Papieren und einer Umschichtungs-Strategie durch.
    /// Die Q-Tabellen sind vorgelernt (<see cref="KorbPapier.Modelle"/>), hier wird nur noch
    /// entschieden und gehandelt.
    /// </summary>
    /// <remarks>
    /// Die Pause (<see cref="KorbPapier.Pause"/>) hält ein Papier nach einem <b>vollständigen
    /// Ausstieg</b> so viele Takte lang vom Wiederkauf ab. Ausstieg heißt: Die Notbremse hat
    /// geräumt oder der Lerner wollte ganz raus – <b>nicht</b> das Umschichten der Rotation. Dort
    /// geht das Geld ja sofort in ein anderes Papier; eine Pause würde die Rotation nur lahmlegen
    /// und das Depot läge in bar.
    /// </remarks>
    internal static KorbLauf Spielen(Func<double, double> gebuehr, KorbPapier[] papiere, int von, int bis,
        KorbStrategie strat, double start, double gesamt, int stufen, double verlustPct, double verkaufAnteil,
        bool kurve, double kaufFreude = 0, string bremsBezug = "einstand", string stufenProfil = "gleich",
        double gewinnPct = 0, double gewinnAnteil = 100, int mindestHalten = 0,
        double sturmFaktor = 0, bool sturmRaus = false, double grundstock = 0,
        // Der Kaufsatz neben dem Lerner, je Papier und Takt (BoersenKaufSatz)
        bool[][]? satzTrifft = null, bool satzNur = false, BoersenHandelsBuch? buch = null)
    {
        var n = papiere.Length;
        var frei = start;                       // Geld in der gemeinsamen Kasse
        var eigen = new double[n];              // bei „Jedem sein Topf“: Geld, das diesem Papier gehört
        var menge = new double[n];
        var kosten = new double[n];
        var stufe = new int[n];
        var beitrag = new double[n];            // realisierter Gewinn/Verlust je Papier
        var haltTakte = new int[n];
        // In wie vielen Takten überhaupt etwas im Depot lag. Ohne diese Zahl ist ein Ergebnis nicht
        // zu lesen: Eine Regel, die fast immer in bar liegt, kann weder gewinnen noch verlieren –
        // ihr Vorsprung in einem fallenden Markt sagt dann nichts über die Regel aus.
        var imMarktTakte = 0;
        // Der höchste Kurs seit dem Einstieg, je Papier – Bezug einer nachgezogenen Notbremse.
        // 0 heißt: hält gerade nichts. Siehe BoersenSpielTraining, dort steht dieselbe Regel für
        // das einzelne Papier; beide müssen gleich rechnen, sonst misst der Korb etwas anderes.
        var nachgezogen = bremsBezug == "hoch";
        var hoechst = new double[n];
        // Wann zuletzt in dieses Papier gekauft wurde – für die Mindesthaltedauer, je Papier
        // getrennt: Ein Korb kauft nicht alle gleichzeitig.
        var letzterKauf = new int[n];
        Array.Fill(letzterKauf, int.MinValue / 2);
        // Sturmwarnung je Papier: „hohe Schwankung“ heißt bei jedem etwas anderes, also wird sie
        // an der eigenen üblichen Bewegung gemessen – nicht an einer gemeinsamen Prozentzahl.
        var imSturm = new bool[n];
        int stuerme = 0, sturmKaeufe = 0, sturmAusstiege = 0;
        // Nur für die Rotation: Hat der Lerner eines Papiers verkauft, bleibt es gesperrt, bis er
        // wieder von sich aus kaufen will. Ohne das wird sein „verkaufen“ im nächsten Takt, in dem
        // er nur noch „halten“ sagt, sofort wieder als Kaufsignal gelesen – gemessen waren das über
        // 500 Handel in 800 Takten, praktisch alles Gebühr.
        var gesperrt = new bool[n];
        // Die Pause: bis zu diesem Takt wird das Papier nach einem Ausstieg nicht wieder gekauft.
        var pauseBis = new int[n];
        for (var p = 0; p < n; p++) pauseBis[p] = int.MinValue;
        var pausiert = 0;
        int kaeufe = 0, verkaeufe = 0, notbremsen = 0, umschichtungen = 0, abgeschmolzen = 0, mitnahmen = 0;
        // Was alle Gebühren zusammen gekostet haben – beim Korb die wichtigste Nebenzahl, weil
        // jedes Umschichten zweimal handelt und damit zweimal kostet.
        var gebuehren = 0.0;
        // Woher das Geld in der gemeinsamen Kasse stammt: herkunft[p] ist der Teil, der beim
        // Verkauf von Papier p frei geworden ist. Nur damit lässt sich sagen, ob ein Kauf mit
        // *fremdem* Geld bezahlt wurde – und genau das ist eine Umschichtung. Bei der gemeinsamen
        // Kasse geschieht sie nicht beim Verkauf, sondern erst beim nächsten Kauf; ohne diese
        // Zurechnung stand in der Oberfläche bei jeder Regel außer der Rotation „kein Geld
        // verschoben“, obwohl ständig welches verschoben wurde.
        var herkunft = new double[n];
        double umgeschichtet = 0;

        if (strat.EigeneToepfe)
        {
            for (var p = 0; p < n; p++) eigen[p] = start / n;
            frei = 0;
        }

        // Stufengröße je Papier. „Nach Ruhe gewichtet“: umgekehrt zur gemessenen Schwankung, so
        // normiert, dass im Mittel wieder die gewöhnliche Stufe herauskommt.
        var stufenGroesse = new double[n];
        var grundStufe = strat.NurStaerkster ? gesamt / stufen : gesamt / (n * stufen);
        if (strat.NachRuhe)
        {
            var gewicht = new double[n];
            double summe = 0;
            for (var p = 0; p < n; p++)
            {
                var sch = Math.Max(0.05, papiere[p].Analyse.SchwankungTakt);
                gewicht[p] = 1 / sch;
                summe += gewicht[p];
            }
            for (var p = 0; p < n; p++) stufenGroesse[p] = gesamt / stufen * (gewicht[p] / summe);
        }
        else for (var p = 0; p < n; p++) stufenGroesse[p] = grundStufe;

        var punkte = kurve ? new List<double[]>() : [];
        double spitze = start + grundstock, rueckschlag = 0, spitzeLerner = start, rueckLerner = 0;
        // „Nur halten“ zum Vergleich: am ersten Takt gleichmäßig alles kaufen und liegen lassen.
        var halteStueck = new double[n];
        for (var p = 0; p < n; p++)
        {
            var teil = (start + grundstock) / n;
            var kurs0 = papiere[p].Kerzen[von].Close;
            if (kurs0 > 0) halteStueck[p] = (teil - gebuehr(teil)) / kurs0;
        }

        // Der Grundstock: am ersten Takt gleich verteilt gekauft und nie wieder angefasst. Er läuft neben dem
        // Lerner her – der sieht ihn nicht, darf ihn nicht verkaufen und rechnet nur mit seinem eigenen Geld.
        var kernStueck = new double[n];
        double kernGebuehren = 0, kernBar = 0;
        if (grundstock > 0)
            for (var p = 0; p < n; p++)
            {
                var teil = grundstock / n;
                var kurs0 = papiere[p].Kerzen[von].Close;
                var g = gebuehr(teil);
                if (kurs0 <= 0 || teil <= g) { kernBar += teil; continue; }
                kernStueck[p] = (teil - g) / kurs0;
                kernGebuehren += g;
            }
        double Kern(int i)
        {
            var w = kernBar;
            for (var p = 0; p < n; p++) w += kernStueck[p] * papiere[p].Kerzen[i].Close;
            return w;
        }

        double Wert(int i)
        {
            var w = frei;
            for (var p = 0; p < n; p++) w += eigen[p] + menge[p] * papiere[p].Kerzen[i].Close;
            return w;
        }

        // Verkauft von Papier p den Anteil „anteil“ (in Prozent des Bestands).
        void Verkaufen(int p, int i, double anteil, string warum, bool pausieren = true)
        {
            var kurs = papiere[p].Kerzen[i].Close;
            if (menge[p] <= Eps || kurs <= 0) return;
            var stueck = menge[p] * BoersenStufen.Anteil(menge[p], anteil, kurs, stufenGroesse[p]) / 100;
            var brutto = stueck * kurs;
            var gebuehrV = gebuehr(brutto);
            buch?.Verkauf(p, i, kurs, brutto, stueck / menge[p] * 100, warum);
            gebuehren += gebuehrV;
            var netto = brutto - gebuehrV;
            var teilKosten = kosten[p] * (stueck / menge[p]);
            var vorherKosten = kosten[p];
            beitrag[p] += netto - teilKosten;
            menge[p] -= stueck;
            kosten[p] -= teilKosten;
            if (strat.EigeneToepfe) eigen[p] += netto; else { frei += netto; herkunft[p] += netto; }
            if (menge[p] <= Eps)
            {
                menge[p] = 0; kosten[p] = 0; stufe[p] = 0;
                // Das Hoch beginnt mit der nächsten Runde neu; sonst hinge die nachgezogene
                // Bremse beim nächsten Einstieg noch am Hoch der vorigen und löste sofort aus.
                hoechst[p] = 0;
                if (pausieren && papiere[p].Pause > 0) pauseBis[p] = i + papiere[p].Pause;
            }
            else
            {
                // Teilverkauf: Die Stufen folgen dem Geld, das noch drinsteckt (BoersenStufen).
                stufe[p] = BoersenStufen.NachVerkauf(stufe[p], vorherKosten, kosten[p], stufenGroesse[p]);
            }
            verkaeufe++;
        }

        // Kauft für Papier p eine Stufe, wenn Geld und Höchstanteil es hergeben. true, wenn gekauft.
        bool Kaufen(int p, int i, double gesamtWert)
        {
            var kursAbhaengig = BoersenStufen.ProfilOder(stufenProfil).Kurs != 0;
            if (stufe[p] >= stufen) return false;
            var kurs = papiere[p].Kerzen[i].Close;
            if (kurs <= 0) return false;
            var kasse = strat.EigeneToepfe ? eigen[p] : frei;
            // Das Stufenprofil verteilt dasselbe Geld ungleich über die Stufen – stufe[p] ist die
            // Zahl der schon gezogenen und damit der Index der nächsten.
            var betrag = Math.Min(kursAbhaengig
                ? BoersenStufen.Einsatz(stufenProfil, stufe[p], stufenGroesse[p], stufen, BoersenStufen.Abstand(papiere[p].Kerzen, i), kosten[p])
                : BoersenStufen.Einsatz(stufenProfil, stufe[p], stufenGroesse[p], stufen), kasse);
            if (betrag < 1) return false;
            // Höchstanteil: Was dieses Papier danach wert wäre, darf den Anteil nicht überschreiten.
            var schonDrin = menge[p] * kurs;
            if (gesamtWert > 0 && schonDrin + betrag > strat.HoechstAnteil * gesamtWert * 1.0001)
            {
                betrag = Math.Max(0, strat.HoechstAnteil * gesamtWert - schonDrin);
                if (betrag < Math.Max(1, stufenGroesse[p] / 4)) return false;
                betrag = Math.Min(betrag, kasse);
            }
            if (betrag < 1) return false;
            var kosten1 = gebuehr(betrag);
            gebuehren += kosten1;
            if (betrag <= kosten1) return false;
            var stueck = (betrag - kosten1) / kurs;
            menge[p] += stueck;
            kosten[p] += betrag;
            stufe[p]++;
            if (strat.EigeneToepfe) eigen[p] -= betrag;
            else
            {
                // Anteilig aus der Kasse nehmen: Steckt in ihr Geld aus dem Verkauf anderer
                // Papiere, wird dieser Kauf zu genau dem Teil aus fremdem Geld bezahlt – das ist
                // die Umschichtung, und hier wird sie gezählt.
                double fremd = 0;
                if (frei > Eps)
                {
                    var teil = Math.Min(1, betrag / frei);
                    for (var q = 0; q < n; q++)
                    {
                        var ab = herkunft[q] * teil;
                        if (q != p) fremd += ab;
                        herkunft[q] -= ab;
                    }
                }
                frei -= betrag;
                if (fremd > 0.01) { umschichtungen++; umgeschichtet += fremd; }
            }
            kaeufe++;
            buch?.Kauf(p, i, kurs, betrag - kosten1);
            letzterKauf[p] = i;
            return true;
        }

        // Einmal angelegt statt in jedem Takt neu – die Automatik spielt das hier hundertfach durch.
        var will = new int[n];                  // 0 halten, 1 kaufen oder nachkaufen, 2 verkaufen
        var staerke = new double[n];
        var reihe = new int[n];
        var modell = new BoersenQModell?[n];
        var naechstes = new int[n];             // je Papier die nächste Tabelle, die noch nicht dran war

        for (var i = von; i < bis; i++)
        {
            var gesamtWert = Wert(i);
            if (gesamtWert <= 0) break;

            // ── 1. Notbremse zuerst, genau wie beim einzelnen Agenten ──
            for (var p = 0; p < n; p++)
            {
                if (menge[p] <= Eps) continue;
                var kurs = papiere[p].Kerzen[i].Close;
                if (kurs <= 0) continue;
                // Gewinnmitnahme zuerst: Trifft ein Takt beides, hat der Gewinn Vorrang vor dem
                // Verlust – sonst hinge das Ergebnis an der Reihenfolge der Zeilen.
                // Die Gewinnmitnahme wartet die Mindesthaltedauer ab – sie ist eine Wahl, kein
                // Schutz. Nur die Notbremse darunter darf jederzeit greifen.
                if (gewinnPct > 0 && i - letzterKauf[p] >= mindestHalten
                    && kurs >= kosten[p] / menge[p] * (1 + gewinnPct / 100))
                {
                    Verkaufen(p, i, gewinnAnteil, "Gewinnmitnahme");
                    mitnahmen++;
                    if (menge[p] <= Eps) continue;
                }
                if (verlustPct <= 0) continue;
                // Das Hoch führen, bevor geprüft wird – sonst löste eine nachgezogene Bremse im
                // Takt des Einstiegs sofort aus.
                if (kurs > hoechst[p]) hoechst[p] = kurs;
                if (kurs <= (nachgezogen ? hoechst[p] : kosten[p] / menge[p]) * (1 - verlustPct / 100))
                {
                    Verkaufen(p, i, 100, "Notbremse");
                    notbremsen++;
                }
            }

            // ── 2. Übergewicht abschmelzen: die Gewichtung zwischen den Papieren zurechtrücken ──
            // Die gemeinsame Kasse verspricht in ihrer eigenen Beschreibung, dass ein Papier
            // höchstens den doppelten gleichen Anteil hält. Geprüft wurde das bisher nur beim
            // *Kauf*. Ein Papier, das danach stark stieg, wuchs über jede Grenze hinaus, und die
            // Gewichtung wurde nie wieder angefasst – ein Papier konnte am Ende den halben Korb
            // ausmachen. Also hier: Was über der Grenze liegt, wird verkauft; das Geld steht im
            // selben Takt den anderen zur Verfügung.
            // „Jedem sein Topf“ bleibt ausgenommen – dort ist Nicht-Umschichten gerade der
            // Vergleichsmaßstab –, und die Rotation hat keine Grenze (sie hält ohnehin nur eines).
            if (!strat.EigeneToepfe && strat.HoechstAnteil < 1 && gesamtWert > 0)
            {
                for (var p = 0; p < n; p++)
                {
                    if (menge[p] <= Eps) continue;
                    var kursP = papiere[p].Kerzen[i].Close;
                    if (kursP <= 0) continue;
                    var wertP = menge[p] * kursP;
                    var obergrenze = strat.HoechstAnteil * gesamtWert;
                    if (wertP <= obergrenze * (1 + UeberTol)) continue;
                    var ueber = wertP - obergrenze;
                    // Kleinkram nicht anfassen: Ein Verkauf unter einer halben Stufe kostet mehr
                    // Gebühr, als die Zurechtrückung wert ist.
                    if (ueber < Math.Max(1, stufenGroesse[p] / 2)) continue;
                    Verkaufen(p, i, ueber / wertP * 100, "Anteil war zu groß geworden", pausieren: false);
                    abgeschmolzen++;
                }
                gesamtWert = Wert(i);
            }

            // ── 3. Jeder Lerner sagt, was er täte ──
            // „Kaufen“ heißt auch „nachkaufen“, wenn er schon hält – die Regel steht in
            // BoersenQAgent.Zug und ist dieselbe wie beim einzelnen Agenten.
            for (var p = 0; p < n; p++)
            {
                var tabellen = papiere[p].Modelle;
                while (naechstes[p] < tabellen.Length && tabellen[naechstes[p]].Ab <= i)
                    modell[p] = tabellen[naechstes[p]++].Modell;
                if (modell[p] is not { } m) { will[p] = 0; continue; }
                var haelt = menge[p] > Eps;
                var einstand = haelt ? kosten[p] / menge[p] : 0;
                var gewinn = haelt && einstand > 0
                    ? (papiere[p].Kerzen[i].Close - einstand) / einstand * 100 : 0;
                will[p] = BoersenVersuch.Aktion(papiere[p].Grund, i, BoersenQAgent.Handlung(m, papiere[p].Grund, i, haelt, gewinn, kaufFreude));
                if (satzTrifft is not null) will[p] = BoersenKaufSatz.Anwenden(will[p], satzTrifft[p][i], satzNur);
            }

            // ── 4. Stärke für die Reihenfolge: der Lauf der letzten 20 Takte ──
            for (var p = 0; p < n; p++)
            {
                // Bewusst nicht erst ab „von“: Die Kurse davor gibt es (sie sind der Vorlauf), und
                // ohne sie wäre der Lauf der ersten 20 Takte eines Abschnitts verfälscht – im
                // Prüfteil stünde die Umschichtung dann am Anfang auf lauter Nullen.
                var j = Math.Max(0, i - 20);
                var alt = papiere[p].Kerzen[j].Close;
                var neu = papiere[p].Kerzen[i].Close;
                staerke[p] = alt > 0 && neu > 0 ? neu / alt - 1 : 0;
            }
            var staerkster = 0;
            for (var p = 1; p < n; p++) if (staerke[p] > staerke[staerkster]) staerkster = p;

            // Rotation braucht eine Schwelle, sonst wird aus ihr ein Karussell: Bei fünf Papieren
            // wechselt die Führung fast in jedem Takt, und jeder Wechsel kostet einen Verkauf und
            // mehrere Käufe. Gemessen waren das über 500 Handel in 800 Takten und 17 Prozent
            // Verlust, fast nur aus Gebühren. Umgeschichtet wird deshalb erst, wenn ein anderes
            // Papier um mehr als zwei gewöhnliche Takt-Bewegungen des gehaltenen vorbeizieht –
            // kleine Führungswechsel sind Rauschen, kein Grund, das Depot umzubauen.
            if (strat.NurStaerkster)
            {
                var gehalten = -1;
                for (var p = 0; p < n; p++) if (menge[p] > Eps) { gehalten = p; break; }
                if (gehalten >= 0 && gehalten != staerkster)
                {
                    var schwelle = 2 * Math.Max(0.1, papiere[gehalten].Analyse.SchwankungTakt) / 100;
                    if (staerke[staerkster] - staerke[gehalten] <= schwelle) staerkster = gehalten;

                    // Umschichten nur, wenn der Platz danach auch besetzt werden kann.
                    //
                    // Der Ausstieg unten verkauft das gehaltene Papier, sobald ein anderes vorbeigezogen
                    // ist – der Einstieg weiter unten verlangt für das neue aber ein echtes Kaufsignal
                    // seines Lerners. Trifft beides nicht im selben Takt zusammen, ist das Geld aus dem
                    // alten Papier draußen und kommt ins neue nicht hinein: Die Regel steht in bar, ohne
                    // dass das jemand entschieden hätte. Weil die Führung bei fünf Papieren ständig
                    // wechselt, passiert das dauernd – gemessen am 25.12.2026 lag „Nur der Stärkste“
                    // dadurch nur 20 Prozent der Takte im Markt, während die Regeln, die alle Papiere
                    // gleichzeitig halten dürfen, auf 89 Prozent kamen. Das ist keine Vorsicht, das ist
                    // ein Loch zwischen zwei Regeln.
                    //
                    // Also: Kann in das stärkere Papier gerade nicht eingestiegen werden, bleibt das
                    // gehaltene liegen. Sein eigener Lerner hat ja nicht „verkaufen“ gesagt – sonst
                    // griffe der gewöhnliche Ausstieg darunter. Das fügt keinen einzigen Handel hinzu,
                    // es lässt nur die aus, die ins Leere führen.
                    // Geprüft wird genau das, was der Einstieg unten verlangt: ein Kaufsignal und
                    // keine laufende Pause. Die Sperre steht bewusst nicht dabei – sie wird dort vom
                    // Kaufsignal im selben Takt aufgehoben, sie würde hier also zu Unrecht blockieren.
                    if (staerkster != gehalten && (will[staerkster] != 1 || i < pauseBis[staerkster]))
                        staerkster = gehalten;
                }
            }

            // ── Sturmwarnung ──
            if (sturmFaktor > 0)
                for (var p = 0; p < n; p++)
                {
                    var sch = papiere[p].Grund.Schwankung;
                    imSturm[p] = sch > 0 && papiere[p].Grund.Bewegung[i] > sch * sturmFaktor;
                    if (imSturm[p]) stuerme++;
                }

            if (BoersenVersuch.Trend > 0)
                for (var p = 0; p < n; p++)
                    imSturm[p] = BoersenVersuch.Sperrt(papiere[p].Grund, i)
                        || sturmFaktor > 0 && papiere[p].Grund.Schwankung > 0 && papiere[p].Grund.Bewegung[i] > papiere[p].Grund.Schwankung * sturmFaktor;

            // ── 5. Verkaufen ──
            for (var p = 0; p < n; p++)
            {
                if (menge[p] <= Eps) continue;
                // Die Mindesthaltedauer gilt für jedes freiwillige Verkaufen, auch für das
                // Umschichten: Sonst räumte die Rotation das Papier im nächsten Takt wieder aus
                // und die Dauer bremste gar nichts. Die Notbremse weiter oben ist davon
                // unberührt – ein Schutz, der auf einen Termin wartet, wäre keiner.
                if (i - letzterKauf[p] < mindestHalten) continue;
                // Im Sturm aussteigen, wenn das gewählt wurde – vor der Rotation, damit das Geld
                // nicht im selben Takt in ein anderes Papier wandert, das ebenso im Sturm steht.
                if (imSturm[p] && (sturmRaus || BoersenVersuch.Raus && BoersenVersuch.Sperrt(papiere[p].Grund, i)))
                {
                    Verkaufen(p, i, 100, "Sturmwarnung");
                    sturmAusstiege++;
                    continue;
                }
                // Rotation: Wer nicht mehr der Stärkste ist, wird geräumt. Genau hier – und nur
                // hier – wird eine Umschichtung gezählt: Geld verlässt ein Papier, weil ein anderes
                // vorbeigezogen ist. Der Kauf danach ist dieselbe Umschichtung, kein zweite.
                if (strat.NurStaerkster && p != staerkster)
                {
                    // Gezählt wird die Umschichtung nicht hier, sondern beim Kauf, der dieses Geld
                    // aufnimmt – sonst stünde dieselbe Verschiebung zweimal in der Zahl. Bleibt das
                    // Geld liegen, weil kein Lerner kaufen will, war es eben auch keine
                    // Umschichtung, sondern nur ein Verkauf.
                    Verkaufen(p, i, 100, "Umschichtung in ein stärkeres Papier", pausieren: false);
                    continue;
                }
                if (will[p] == 2)
                {
                    Verkaufen(p, i, BoersenStufen.ProfilOder(stufenProfil).Verk == 0 ? verkaufAnteil
                        : BoersenStufen.VerkaufAnteil(stufenProfil, verkaufAnteil, BoersenStufen.Abstand(papiere[p].Kerzen, i)), "Lerner");
                    if (strat.NurStaerkster) gesperrt[p] = true;
                }
            }

            // ── 6. Kaufen, in der Reihenfolge der Stärke ──
            for (var p = 0; p < n; p++)
            {
                // Einsortieren von Hand: höchstens sechs Papiere, und bei Gleichstand bleibt die
                // Reihenfolge, in der sie eingetragen sind.
                var k = p;
                while (k > 0 && staerke[reihe[k - 1]] < staerke[p]) { reihe[k] = reihe[k - 1]; k--; }
                reihe[k] = p;
            }
            var wertJetzt = Wert(i);
            foreach (var p in reihe)
            {
                if (will[p] == 1) gesperrt[p] = false;     // ein eigenes Kaufsignal hebt die Sperre auf
                // Im Sturm wird in dieses Papier nicht eingestiegen – das ist der Zweck der
                // Warnung. Andere Papiere des Korbs bleiben davon unberührt; es kann gut sein,
                // dass nur eines stürmt.
                if (imSturm[p])
                {
                    if (will[p] == 1) sturmKaeufe++;
                    continue;
                }
                // Die Pause hebt kein Kaufsignal auf – sie ist eine Regel über dem Lerner, so wie
                // die Notbremse. Gezählt wird nur, wenn er wirklich kaufen wollte; sonst stünde da
                // eine große Zahl für Takte, in denen ohnehin nichts passiert wäre.
                if (i < pauseBis[p])
                {
                    if (will[p] == 1) pausiert++;
                    continue;
                }
                if (strat.NurStaerkster)
                {
                    // Die Sperre ist gegen das Hin und Her gebaut, das hier über 500 Handel in 800
                    // Takten erzeugt hat: Nach einem Verkauf reicht „halten“ nicht zum Wiederkauf.
                    if (gesperrt[p]) continue;
                    // Eingestiegen wird wie überall auf ein echtes Kaufsignal (die Sperre oben
                    // sorgt dafür). Der Unterschied: Danach **bleibt** die Rotation drin, solange
                    // der Lerner nur „halten“ sagt. Verlangte man in jedem Takt aufs Neue ein
                    // Kaufsignal genau von dem Papier, das gerade das stärkste ist, träfe beides
                    // fast nie zusammen – gemessen lag die Regel dann 97 bis 99 Prozent der Zeit in
                    // bar und konnte weder gewinnen noch verlieren. In einem fallenden Lernteil
                    // gewann sie trotzdem die Auswahl, weil Nichtstun dort am wenigsten kostet;
                    // genau dieses irreführende Ergebnis hat ein Nutzer gemeldet.
                    if (p != staerkster || will[p] == 2) continue;
                    if (menge[p] <= Eps && will[p] != 1) continue;   // Einstieg nur auf Kaufsignal
                }
                else if (will[p] != 1) continue;
                Kaufen(p, i, wertJetzt);
            }

            var irgendwas = false;
            for (var p = 0; p < n; p++) if (menge[p] > Eps) { haltTakte[p]++; irgendwas = true; }
            if (irgendwas) imMarktTakte++;

            var wert = Wert(i);
            if (wert > spitzeLerner) spitzeLerner = wert;
            if (spitzeLerner > 0) rueckLerner = Math.Max(rueckLerner, (spitzeLerner - wert) / spitzeLerner * 100);
            if (grundstock > 0) wert += Kern(i);
            if (wert > spitze) spitze = wert;
            if (spitze > 0) rueckschlag = Math.Max(rueckschlag, (spitze - wert) / spitze * 100);
            if (kurve) punkte.Add([papiere[0].Kerzen[i].Ts, Math.Round(wert, 2)]);
        }

        var letzter = bis - 1;
        var endwert = frei;
        double halten = 0;
        for (var p = 0; p < n; p++)
        {
            var kurs = papiere[p].Kerzen[letzter].Close;
            endwert += eigen[p] + menge[p] * kurs;
            // Offene Positionen zählen zum Beitrag, als würden sie jetzt bewertet (ohne Verkaufsgebühr).
            beitrag[p] += menge[p] * kurs - kosten[p];
            halten += halteStueck[p] * kurs;
        }
        var kernEnde = grundstock > 0 ? Kern(letzter) : 0;
        endwert += kernEnde;
        var takte = Math.Max(1, bis - von);
        return new KorbLauf(endwert, halten, rueckschlag, kaeufe, verkaeufe, notbremsen, umschichtungen,
            beitrag, [.. haltAnteilRechnen(haltTakte, takte)], Math.Round(100.0 * imMarktTakte / takte, 1),
            punkte, pausiert, Math.Round(umgeschichtet, 2), abgeschmolzen, mitnahmen,
            Math.Round(gebuehren, 2), takte, stuerme, sturmKaeufe, sturmAusstiege,
            kernEnde, Math.Round(kernGebuehren, 2), rueckLerner);

        static IEnumerable<double> haltAnteilRechnen(int[] haltTakte, int takte)
        {
            foreach (var h in haltTakte) yield return Math.Round(100.0 * h / takte, 1);
        }
    }

}
