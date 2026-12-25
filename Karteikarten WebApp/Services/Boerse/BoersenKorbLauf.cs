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
            + "Papier deutlich vorbeizieht; dann wird umgeschichtet. Die radikalste Umschichtung: Das ganze Geld "
            + "steht in einem einzigen Papier.",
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
        public required int[] Grund { get; init; }
        public BoersenKursAnalyse.Ergebnis Analyse { get; set; } = new();
        public BoersenQLernen Q { get; set; } = new();
        /// <summary>Pause nach einem Ausstieg, in Takten – je Papier, weil jedes anders fällt.</summary>
        public int Pause { get; set; }
        public string EinstellungName { get; set; } = "";
        public bool Abgeleitet { get; set; }
        public double LernErtrag { get; set; }
        /// <summary>Die mitgeschobenen Tabellen: ab welchem Takt welche gilt.</summary>
        public (int Ab, BoersenQModell Modell)[] Modelle { get; set; } = [];

        /// <summary>Die Tabelle, die zum Takt <paramref name="i"/> gehört (die jüngste davor).</summary>
        public BoersenQModell? ModellFuer(int i)
        {
            BoersenQModell? m = null;
            foreach (var (ab, modell) in Modelle)
            {
                if (ab > i) break;
                m = modell;
            }
            return m;
        }
    }

    /// <summary>Was ein Korblauf ergeben hat.</summary>
    public readonly record struct KorbLauf(
        double Endwert, double Halten, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen,
        int Umschichtungen, double[] Beitrag, double[] HaltAnteil, double ImMarkt, List<double[]> Punkte,
        int Pausiert = 0, double Umgeschichtet = 0, int Abgeschmolzen = 0);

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
    public static KorbLauf Spielen(Func<double, double> gebuehr, KorbPapier[] papiere, int von, int bis,
        KorbStrategie strat, double start, double gesamt, int stufen, double verlustPct, double verkaufAnteil,
        bool kurve, double kaufFreude = 0)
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
        // Nur für die Rotation: Hat der Lerner eines Papiers verkauft, bleibt es gesperrt, bis er
        // wieder von sich aus kaufen will. Ohne das wird sein „verkaufen“ im nächsten Takt, in dem
        // er nur noch „halten“ sagt, sofort wieder als Kaufsignal gelesen – gemessen waren das über
        // 500 Handel in 800 Takten, praktisch alles Gebühr.
        var gesperrt = new bool[n];
        // Die Pause: bis zu diesem Takt wird das Papier nach einem Ausstieg nicht wieder gekauft.
        var pauseBis = new int[n];
        for (var p = 0; p < n; p++) pauseBis[p] = int.MinValue;
        var pausiert = 0;
        int kaeufe = 0, verkaeufe = 0, notbremsen = 0, umschichtungen = 0, abgeschmolzen = 0;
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
        double spitze = start, rueckschlag = 0;
        // „Nur halten“ zum Vergleich: am ersten Takt gleichmäßig alles kaufen und liegen lassen.
        var halteStueck = new double[n];
        for (var p = 0; p < n; p++)
        {
            var teil = start / n;
            var kurs0 = papiere[p].Kerzen[von].Close;
            if (kurs0 > 0) halteStueck[p] = (teil - gebuehr(teil)) / kurs0;
        }

        double Wert(int i)
        {
            var w = frei;
            for (var p = 0; p < n; p++) w += eigen[p] + menge[p] * papiere[p].Kerzen[i].Close;
            return w;
        }

        // Verkauft von Papier p den Anteil „anteil“ (in Prozent des Bestands).
        void Verkaufen(int p, int i, double anteil, bool pausieren = true)
        {
            var kurs = papiere[p].Kerzen[i].Close;
            if (menge[p] <= Eps || kurs <= 0) return;
            var stueck = menge[p] * Math.Clamp(anteil, 1, 100) / 100;
            // Was übrig bliebe, muss einen eigenen Verkauf noch wert sein. Sonst halbiert ein
            // Verkaufsanteil von 50 Prozent den Bestand immer weiter und jeder dieser Mini-Verkäufe
            // kostet die volle feste Gebühr – am Ende bezahlt man mehr Gebühr, als die Stücke wert
            // sind. Also: Rest zu klein → alles raus.
            if ((menge[p] - stueck) * kurs < Math.Max(1, stufenGroesse[p] / 20)) stueck = menge[p];
            var brutto = stueck * kurs;
            var netto = brutto - gebuehr(brutto);
            var teilKosten = kosten[p] * (stueck / menge[p]);
            var vorherMenge = menge[p];
            beitrag[p] += netto - teilKosten;
            menge[p] -= stueck;
            kosten[p] -= teilKosten;
            if (strat.EigeneToepfe) eigen[p] += netto; else { frei += netto; herkunft[p] += netto; }
            if (menge[p] <= Eps)
            {
                menge[p] = 0; kosten[p] = 0; stufe[p] = 0;
                if (pausieren && papiere[p].Pause > 0) pauseBis[p] = i + papiere[p].Pause;
            }
            else
            {
                // Teilverkauf: so viele Stufen freigeben, wie Bestand abgegeben wurde. Ohne das
                // bleibt ein Papier, das einmal alle Stufen gezogen und danach einen Teil verkauft
                // hat, für immer auf „alle Stufen gezogen“ stehen – es kann nie wieder nachkaufen,
                // sein Handel endet mitten im Zeitraum, und sein Geld bleibt dort liegen, wo es
                // gerade ist. Genau das sah man in der Kurve: Handel nur im ersten Abschnitt.
                stufe[p] = (int)Math.Floor(stufe[p] * (menge[p] / vorherMenge));
            }
            verkaeufe++;
        }

        // Kauft für Papier p eine Stufe, wenn Geld und Höchstanteil es hergeben. true, wenn gekauft.
        bool Kaufen(int p, int i, double gesamtWert)
        {
            if (stufe[p] >= stufen) return false;
            var kurs = papiere[p].Kerzen[i].Close;
            if (kurs <= 0) return false;
            var kasse = strat.EigeneToepfe ? eigen[p] : frei;
            var betrag = Math.Min(stufenGroesse[p], kasse);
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
            return true;
        }

        for (var i = von; i < bis; i++)
        {
            var gesamtWert = Wert(i);
            if (gesamtWert <= 0) break;

            // ── 1. Notbremse zuerst, genau wie beim einzelnen Agenten ──
            for (var p = 0; p < n; p++)
            {
                if (menge[p] <= Eps || verlustPct <= 0) continue;
                var kurs = papiere[p].Kerzen[i].Close;
                if (kurs > 0 && kurs <= kosten[p] / menge[p] * (1 - verlustPct / 100))
                {
                    Verkaufen(p, i, 100);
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
                    Verkaufen(p, i, ueber / wertP * 100, pausieren: false);
                    abgeschmolzen++;
                }
                gesamtWert = Wert(i);
            }

            // ── 3. Jeder Lerner sagt, was er täte ──
            var will = new int[n];              // 0 halten, 1 kaufen, 2 verkaufen
            // Nachkaufen: Er hält schon, will nicht verkaufen, und das Kursbild taugt zum Einstieg.
            // Ohne diese zweite Frage kam jedes Papier über eine einzige Stufe nie hinaus – warum,
            // steht in BoersenQAgent.WillRein.
            var nachkauf = new bool[n];
            for (var p = 0; p < n; p++)
            {
                will[p] = 0;
                nachkauf[p] = false;
                if (papiere[p].ModellFuer(i) is not { } modell) continue;
                var haelt = menge[p] > Eps;
                var einstand = haelt ? kosten[p] / menge[p] : 0;
                var kurs = papiere[p].Kerzen[i].Close;
                var gewinn = haelt && einstand > 0 ? (kurs - einstand) / einstand * 100 : 0;
                if (BoersenQAgent.Entscheiden(modell, papiere[p].Kerzen, i, haelt, gewinn, papiere[p].Grund,
                    kaufFreude) is { } ent) will[p] = ent.Aktion;
                nachkauf[p] = haelt && will[p] != 2
                    && BoersenQAgent.WillRein(modell, papiere[p].Kerzen, i, papiere[p].Grund, kaufFreude);
            }

            // ── 4. Stärke für die Reihenfolge: der Lauf der letzten 20 Takte ──
            var staerke = new double[n];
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
                }
            }

            // ── 5. Verkaufen ──
            for (var p = 0; p < n; p++)
            {
                if (menge[p] <= Eps) continue;
                // Rotation: Wer nicht mehr der Stärkste ist, wird geräumt. Genau hier – und nur
                // hier – wird eine Umschichtung gezählt: Geld verlässt ein Papier, weil ein anderes
                // vorbeigezogen ist. Der Kauf danach ist dieselbe Umschichtung, kein zweite.
                if (strat.NurStaerkster && p != staerkster)
                {
                    // Gezählt wird die Umschichtung nicht hier, sondern beim Kauf, der dieses Geld
                    // aufnimmt – sonst stünde dieselbe Verschiebung zweimal in der Zahl. Bleibt das
                    // Geld liegen, weil kein Lerner kaufen will, war es eben auch keine
                    // Umschichtung, sondern nur ein Verkauf.
                    Verkaufen(p, i, 100, pausieren: false);
                    continue;
                }
                if (will[p] == 2)
                {
                    Verkaufen(p, i, verkaufAnteil);
                    if (strat.NurStaerkster) gesperrt[p] = true;
                }
            }

            // ── 6. Kaufen, in der Reihenfolge der Stärke ──
            var reihe = Enumerable.Range(0, n).OrderByDescending(p => staerke[p]).ToArray();
            var wertJetzt = Wert(i);
            foreach (var p in reihe)
            {
                if (will[p] == 1) gesperrt[p] = false;     // ein eigenes Kaufsignal hebt die Sperre auf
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
                    // Die Sperre der Rotation bleibt auch fürs Nachkaufen zu: Sie ist gegen das
                    // Hin und Her gebaut, das dort über 500 Handel in 800 Takten erzeugt hat.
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
                else if (will[p] != 1 && !nachkauf[p]) continue;
                Kaufen(p, i, wertJetzt);
            }

            var irgendwas = false;
            for (var p = 0; p < n; p++) if (menge[p] > Eps) { haltTakte[p]++; irgendwas = true; }
            if (irgendwas) imMarktTakte++;

            var wert = Wert(i);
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
        var takte = Math.Max(1, bis - von);
        return new KorbLauf(endwert, halten, rueckschlag, kaeufe, verkaeufe, notbremsen, umschichtungen,
            beitrag, [.. haltAnteilRechnen(haltTakte, takte)], Math.Round(100.0 * imMarktTakte / takte, 1),
            punkte, pausiert, Math.Round(umgeschichtet, 2), abgeschmolzen);

        static IEnumerable<double> haltAnteilRechnen(int[] haltTakte, int takte)
        {
            foreach (var h in haltTakte) yield return Math.Round(100.0 * h / takte, 1);
        }
    }

}
