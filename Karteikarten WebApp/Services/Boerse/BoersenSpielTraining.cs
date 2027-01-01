using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Einfacher Modus des KI-Agenten: „Gewinn-Training“ (Reiter „Kauftraining“).
//
// Gedacht für den Fall, dass man nicht erst Lernfenster, Durchgänge und Takt verstehen will:
// Wertpapier, Geld, Zeitraum, Verlustgrenze – fertig. Den Rest sucht das Programm selbst.
//
// ───── Warum zwei Abschnitte ─────
// Die beste Einstellung auf einem Zeitraum ist oft die, die sich diesen Zeitraum am besten gemerkt
// hat. Deshalb wird der Zeitraum geteilt:
//
//   • Lernteil  (die ersten zwei Drittel) – hier werden die Einstellungen ausprobiert und die
//                beste ausgesucht. Nur dieser Teil entscheidet über die Wahl.
//   • Prüfteil  (das letzte Drittel)      – hier läuft NUR die gewählte Einstellung, einmal.
//                Diese Zahl ist die ehrliche: Sie entstand, ohne dass die Wahl sie kannte.
//
// Fällt der Prüfteil deutlich schlechter aus als der Lernteil, steht das als Warnung im Ergebnis.
//
// ───── Kein Blick in die Zukunft ─────
// Wie im großen Probelauf lernt der Q-Lerner je Takt nur aus Kerzen, die vor diesem Takt liegen
// (BoersenQAgent.Lernen bekommt „jetzt“ und schneidet dort ab), und gehandelt wird zum Schlusskurs
// derselben Kerze. Die Verlustgrenze ist hier direkt eingebaut (Kurs unter Einstand minus x
// Prozent) – genau das, was der Satz „Verkaufen, wenn der Kurs x Prozent unter dem Einstand liegt“
// später im echten Agenten tut.

public sealed partial class BoersenSpiel
{
    /// <summary>
    /// Die Einstellungen, die das Kauftraining im <b>Tagestakt</b> durchprobiert.
    /// Ausgesucht aus einer Rastersuche auf echten Kursen: In diesem Bereich liegen die
    /// brauchbaren Werte, darunter wird er hektisch, darüber verschläft er die Wende.
    /// </summary>
    private static readonly (string Name, int Lernfenster, int Episoden)[] TrainingKandidatenTag =
    [
        ("kurzes Gedächtnis, schnell",        80, 40),
        ("kurzes Gedächtnis, sehr gründlich", 100, 200),
        ("kurzes Gedächtnis, gründlich",     120, 100),
        ("mittleres Gedächtnis, sparsam",    150, 25),
        ("mittleres Gedächtnis",             150, 50),
        ("mittleres Gedächtnis, gründlich",  180, 100),
        ("langes Gedächtnis",                220, 100),
        ("langes Gedächtnis, sparsam",       250, 25),
        ("sehr langes Gedächtnis",           250, 100),
        ("sehr langes Gedächtnis, gründlich", 300, 200),
        ("sehr langes Gedächtnis, sparsam",  400, 40),
        ("längstes Gedächtnis, gründlich",   500, 150),
    ];

    /// <summary>
    /// Dieselbe Liste für den <b>Stundentakt</b> – und zwar eine ganz andere. Gemessen auf echten
    /// Stundenkursen gilt hier umgekehrt: je länger das Gedächtnis und je weniger Handel, desto
    /// besser. Der Grund ist die Gebühr: Bei 200 Handeln im Fenster frisst sie jeden Vorteil auf.
    /// Kurze Lernfenster (unter 300 Takten) verlieren im Stundentakt verlässlich und fehlen deshalb.
    /// </summary>
    private static readonly (string Name, int Lernfenster, int Episoden)[] TrainingKandidatenStunde =
    [
        ("kurzes Gedächtnis (gut 1 Monat)",      800, 40),
        ("kurzes Gedächtnis, gründlich",         800, 120),
        ("mittleres Gedächtnis, sparsam",       1200, 25),
        ("mittleres Gedächtnis",                1200, 70),
        ("mittleres Gedächtnis, gründlich",     1200, 120),
        ("langes Gedächtnis, sparsam",          2000, 40),
        ("langes Gedächtnis",                   2000, 70),
        ("langes Gedächtnis, gründlich",        2000, 120),
        ("langes Gedächtnis, sehr gründlich",   2000, 200),
        ("sehr langes Gedächtnis, sparsam",     3000, 25),
        ("sehr langes Gedächtnis (gut 4 Monate)", 3000, 70),
        ("sehr langes Gedächtnis, gründlich",   3000, 120),
    ];

    // Zwölf weitere Gedächtnisse, die nur das Tiefentraining dazunimmt (BoersenTief). Die äußersten
    // Lernfenster bleiben gleich: Sie bestimmen, wie viel Vorlauf vor dem Zeitraum gebraucht wird.
    private static readonly (string Name, int Lernfenster, int Episoden)[] TiefKandidatenTag = TiefListe(TrainingKandidatenTag,
        (90, 300), (120, 40), (150, 200), (180, 40), (200, 70), (220, 250), (270, 60), (300, 80), (350, 120), (400, 150), (450, 60), (500, 300));
    private static readonly (string Name, int Lernfenster, int Episoden)[] TiefKandidatenStunde = TiefListe(TrainingKandidatenStunde,
        (800, 200), (1000, 40), (1000, 100), (1200, 200), (1500, 40), (1500, 100), (1500, 200), (2000, 300), (2500, 40), (2500, 120), (3000, 40), (3000, 200));

    private static (string Name, int Lernfenster, int Episoden)[] TiefListe(
        (string Name, int Lernfenster, int Episoden)[] liste, params (int Fenster, int Episoden)[] dazu) =>
        [.. liste, .. dazu.Select(x => ($"Gedächtnis {x.Fenster} Takte, {x.Episoden} Durchgänge", x.Fenster, x.Episoden))];

    /// <summary>Die festen Gedächtnisse für diesen Takt – im Tiefentraining doppelt so viele.</summary>
    private static (string Name, int Lernfenster, int Episoden)[] TrainingListe(BoersenTakt.Info takt) => takt.Tagesliste
        ? BoersenTief.Wahl(TrainingKandidatenTag, TiefKandidatenTag)
        : BoersenTief.Wahl(TrainingKandidatenStunde, TiefKandidatenStunde);

    /// <summary>Ergebnis eines einzelnen Trainingslaufs.</summary>
    private readonly record struct TrainingLauf(
        double Endwert, double Halten, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen, int Lagen,
        int Pausiert = 0,
        /// <summary>Takte, in denen die Marktlage beim Lernen nie vorkam – dort tut er nichts,
        /// weil er keine Meinung hat, nicht weil Nichtstun sich gelohnt hätte.</summary>
        int UnbekannteLagen = 0,
        /// <summary>Wie oft nach einem vollständigen Ausstieg wieder gekauft wurde.</summary>
        int WiederEin = 0,
        /// <summary>Davon: wie oft der Kurs danach noch tiefer stand – der Rückkauf also zu früh kam.</summary>
        int ZuFrueh = 0,
        /// <summary>Wie viel tiefer es in diesen Fällen im Mittel noch ging, in Prozent.</summary>
        double ZuFruehMittel = 0,
        /// <summary>Der schlimmste dieser Fälle, in Prozent.</summary>
        double ZuFruehMax = 0,
        /// <summary>Wie viele Takte im Mittel zwischen Ausstieg und Rückkauf lagen.</summary>
        double AbstandMittel = 0,
        /// <summary>Wie oft die Gewinnmitnahme gegriffen hat – die Gegenrichtung zur Notbremse.</summary>
        int Mitnahmen = 0,
        /// <summary>Was alle Gebühren zusammen gekostet haben, in der Spielwährung.</summary>
        double Gebuehren = 0,
        /// <summary>Wie viele Takte der Abschnitt hatte – für „Handel je 100 Takte“.</summary>
        int Takte = 0,
        /// <summary>Wie viele Takte als Sturm galten.</summary>
        int Stuerme = 0,
        /// <summary>Wie viele Käufe die Sturmwarnung verhindert hat.</summary>
        int SturmKaeufe = 0,
        /// <summary>Wie oft die Sturmwarnung zum Ausstieg geführt hat.</summary>
        int SturmAusstiege = 0);

    /// <summary>
    /// Spielt einen Abschnitt mit dem Q-Lerner durch: kaufen in Stufen, verkaufen, wenn er es für
    /// richtig hält – und immer dann, wenn die Verlustgrenze reißt. Gibt nur Zahlen zurück.
    /// </summary>
    /// <param name="grund">
    /// Vorgerechnete Lagen (<c>BoersenQAgent.Grundlagen</c>) – spart bei vielen Läufen auf derselben
    /// Kursreihe sehr viel Rechenzeit. Fehlt sie, rechnet der Q-Lerner sie selbst aus.
    /// </param>
    /// <param name="pause">
    /// Takte, die nach einem <b>vollständigen</b> Ausstieg gewartet wird, bevor dasselbe Papier
    /// wieder gekauft werden darf. 0 = aus. Ein Teilverkauf löst keine Pause aus – er ist kein
    /// Ausstieg, und sonst wäre das gestaffelte Nachkaufen blockiert. Die Pause ist eine Regel
    /// <i>über</i> dem Lerner, so wie die Notbremse: Der Lerner kennt sie nicht und lernt auch
    /// nicht mit ihr; sie hält ihn nur davon ab, in einen noch fallenden Kurs zurückzuspringen.
    /// </param>
    /// <param name="modelle">
    /// Fertig mitgeschobene Tabellen (<c>BoersenQAgent.Mitschieben</c>) für genau dieses Gedächtnis.
    /// Fehlen sie, wird hier gelernt; das Ergebnis ist dasselbe.
    /// </param>
    private TrainingLauf TrainingSpielen(BoersenStand s, IReadOnlyList<Kerze> kerzen, int von, int bis,
        BoersenQLernen q, double start, double einsatz, int stufen, double verlustPct, string typ,
        int maxLernen = 60, double verkaufAnteil = 100, BoersenGrundlage? grund = null, int pause = 0, int rueckblick = 10,
        double kaufFreude = 0, (int Ab, BoersenQModell Modell)[]? modelle = null,
        string bremsBezug = "einstand", string stufenProfil = "gleich",
        double gewinnPct = 0, double gewinnAnteil = 100, int mindestHalten = 0,
        double sturmFaktor = 0, bool sturmRaus = false,
        // ── Zwei Zusätze, beide nur für die Nachbeurteilung des Prüfteils ──
        // spannen: Wird eine Liste übergeben, trägt der Lauf jede Zeitspanne ein, in der er
        //   überhaupt etwas hielt (erster Kauf bis vollständiger Ausstieg). Der Zufalls-Gegenspieler
        //   braucht genau diese Spannen, um dieselbe Marktzeit zu bekommen. Standard null, weil der
        //   Lauf im Raster tausendfach aufgerufen wird und dort keine Liste anlegen soll.
        // gebuehrErsatz: Rechnet den Lauf mit einer ANDEREN Gebühr durch, ohne die Einstellungen des
        //   Spielers anzufassen – für die Gebühren-Schmerzgrenze. Standard null = die echte Gebühr.
        List<(int Ein, int Aus)>? spannen = null,
        Func<double, double>? gebuehrErsatz = null,
        // verlauf: der Wert nach jedem Takt, damit sich der Rückschlag samt Grundstock ausrechnen lässt.
        List<(int Takt, double Wert)>? verlauf = null,
        // anteile: welcher Teil des Werts nach jedem Takt im Markt steht, für den Zufalls-Gegenspieler.
        double[]? anteile = null,
        // satzTrifft: der Kaufsatz neben dem Lerner, je Takt; satzNur: als Bedingung statt als zusätzlicher Grund (BoersenKaufSatz).
        bool[]? satzTrifft = null, bool satzNur = false,
        // buch: schreibt jeden Handel mit, nur für den Sieger (BoersenHandelsBuch).
        BoersenHandelsBuch? buch = null,
        // bestand: was der Lerner aus dem Abschnitt davor mitbringt; am Ende steht darin, was er weitergibt (BoersenSpielTagestraining.cs).
        TagesBestand? bestand = null)
    {
        // Einmal auflösen statt bei jedem Handel zu fragen.
        var geb = gebuehrErsatz ?? (x => Gebuehr(s, x));
        grund ??= BoersenQAgent.Grundlagen(kerzen, messBis: von);
        var bremse = BoersenKi.Bremse;
        var sofort = BoersenBremse.Sofort && verlustPct > 0;
        var ki = bremse == "aus" ? null : BoersenKi.Lage(kerzen);
        modelle ??= BoersenQAgent.Mitschieben(kerzen, grund, von, bis, q, GebuehrAnteil(s, einsatz),
            BoersenQAgent.NeuAlle(q.NeuAlle, bis - von, maxLernen));
        var geld = start;
        double menge = 0, kosten = 0;
        var stufe = 0;
        BoersenQModell? modell = null;
        var naechstes = 0;                      // die nächste Tabelle, die noch nicht dran war
        int kaeufe = 0, verkaeufe = 0, notbremsen = 0, mitnahmen = 0;
        // Was die Gebühren zusammen gekostet haben. Ohne diese Zahl ist nicht zu sehen, ob ein
        // schwaches Ergebnis an der Regel liegt oder einfach daran, dass zu oft gehandelt wurde –
        // und genau das ist im feinen Takt der häufigste Grund.
        var gebuehren = 0.0;
        // Wann zuletzt gekauft wurde – für die Mindesthaltedauer.
        var letzterKauf = int.MinValue / 2;
        // Beginn der laufenden Marktzeit-Spanne; -1 heißt „gerade nichts im Markt“.
        var spanneAb = -1;
        // Zähler für die Sturmwarnung: wie viele Takte als Sturm galten, wie viele Käufe sie
        // verhindert hat und wie oft sie zum Ausstieg geführt hat.
        int stuerme = 0, sturmKaeufe = 0, sturmAusstiege = 0;
        double spitze = start, rueckschlag = 0;
        var pauseBis = int.MinValue;            // bis zu diesem Takt darf nicht gekauft werden
        var pausiert = 0;                       // wie oft die Pause einen Kauf verhindert hat
        var unbekannteLagen = 0;                // Takte in einer Lage, die beim Lernen nie vorkam

        // ── Ist er zu früh wieder eingestiegen? ──
        // Nach jedem vollständigen Ausstieg wird der erste Rückkauf beobachtet: Stand der Kurs in
        // den nächsten „rueckblick“ Takten noch tiefer, war der Rückkauf verfrüht, und die Differenz
        // ist das, was Warten gebracht hätte. Das ist die Zahl, an der man sieht, ob eine Pause
        // überhaupt nötig ist – ohne sie wäre Feld 8 bloß ein Bauchgefühl.
        var letzterAusstieg = -1;
        int wiederEin = 0, zuFrueh = 0, abstandSumme = 0;
        double zuFruehSumme = 0, zuFruehSchlimmst = 0;

        // ── Woran die Notbremse hängt ──
        // „einstand“: wie seit jeher – x Prozent unter dem, was die Stücke gekostet haben. Die
        // Bremse steht dann fest, egal wie weit der Kurs inzwischen gelaufen ist, und ein Gewinn
        // kann vollständig wieder zerrinnen, ohne dass sie je greift.
        // „hoch“: x Prozent unter dem **höchsten Kurs seit dem Einstieg** – die Bremse wird
        // nachgezogen und sichert, was schon verdient ist. Sie fällt nie unter den Einstand-Bezug,
        // denn der Höchstkurs startet beim Einstieg.
        var nachgezogen = bremsBezug == "hoch";
        double hoechst = 0;
        var kursAbhaengig = BoersenStufen.ProfilOder(stufenProfil).Kurs != 0;
        var verkaufNachKurs = BoersenStufen.ProfilOder(stufenProfil).Verk != 0;
        if (bestand is not null && von > 0)
        {
            var vor = kerzen[von - 1].Close;
            pauseBis = von + bestand.Pause;
            if (bestand.Anteil > 0.001 && vor > 0)
            {
                menge = start * bestand.Anteil / vor;
                geld = start * (1 - bestand.Anteil);
                kosten = menge * vor * bestand.Einstand;
                hoechst = vor * bestand.Hoechst;
                letzterKauf = von - bestand.SeitKauf;
                // Der neue Plan kann andere Stufen haben: gezogen sind so viele, wie Geld im Markt ist.
                stufe = Math.Clamp((int)Math.Round(bestand.Anteil * stufen), 1, stufen);
            }
        }

        for (var i = von; i < bis; i++)
        {
            var kurs = kerzen[i].Close;
            if (kurs <= 0) continue;

            while (naechstes < modelle.Length && modelle[naechstes].Ab <= i) modell = modelle[naechstes++].Modell;

            // Mitten im Takt, also vor allem, was erst der Schlusskurs entscheidet. Der Höchstkurs ist hier noch der bis zum vorigen Takt.
            var gestoppt = false;
            if (sofort && menge > Eps && BoersenBremse.Kurs(kerzen[i], (nachgezogen ? hoechst : kosten / menge) * (1 - verlustPct / 100)) is { } mitten)
            {
                kurs = mitten;
                Verkaufen(100, "Notbremse");
                notbremsen++;
                kurs = kerzen[i].Close;
                gestoppt = true;   // wie bei der gewöhnlichen Bremse: In diesem Takt entscheidet der Lerner nichts mehr
            }

            // Der Höchstkurs wird geführt, solange etwas gehalten wird – und zwar bevor die Bremse
            // prüft, sonst löste eine nachgezogene Bremse im Takt des Einstiegs sofort aus.
            if (menge > Eps && kurs > hoechst) hoechst = kurs;

            // Notbremse zuerst – genau wie im echten Agenten, wo Verkaufssätze Vorrang haben. Sie
            // räumt ganz: Der Verkaufsanteil sagt, wie der Lerner aussteigt; eine Bremse, die nur
            // ein Drittel verkauft, bremst nicht.
            // ── Gewinnmitnahme ──
            // Die Gegenrichtung zur Notbremse, und bis zum 25.12.2026 gab es sie überhaupt nicht:
            // Der Lerner konnte nur über den Verlust aus einer Position geworfen werden, nie über
            // den Gewinn. Das ist unsymmetrisch – wer einen Stopp nach unten für nötig hält, muss
            // sich auch fragen, ob ein Ziel nach oben hilft. Es wird zuerst geprüft: Trifft ein
            // Takt beides, hat der Gewinn Vorrang vor dem Verlust, sonst hinge das Ergebnis daran,
            // in welcher Reihenfolge die Zeilen stehen.
            // Die Gewinnmitnahme wartet die Mindesthaltedauer ab – sie ist eine Wahl, kein Schutz.
            // Nur die Notbremse darunter darf jederzeit greifen.
            if (menge > Eps && gewinnPct > 0 && i - letzterKauf >= mindestHalten
                && kurs >= kosten / menge * (1 + gewinnPct / 100))
            {
                Verkaufen(gewinnAnteil, "Gewinnmitnahme");
                mitnahmen++;
            }
            if (menge > Eps && verlustPct > 0
                && kurs <= (nachgezogen ? hoechst : kosten / menge) * (1 - verlustPct / 100))
            {
                Verkaufen(100, "Notbremse");
                notbremsen++;
            }
            else if (modell is not null && !gestoppt)
            {
                var haelt = menge > Eps;
                // ── Sturmwarnung ──
                // „Hohe Schwankung“ hat je Papier eine andere Bedeutung, deshalb wird sie am
                // Papier selbst gemessen: an der eigenen üblichen Bewegung (dem Median der
                // 20-Takte-Schwankung, denselben Zahlen, aus denen auch das Lageraster kommt).
                // Sturm heißt: Die Schwankung der letzten 20 Takte liegt über dem Vielfachen.
                var sturm = false;
                if (sturmFaktor > 0 && grund.Schwankung > 0)
                {
                    sturm = grund.Bewegung[i] > grund.Schwankung * sturmFaktor;
                    if (sturm) stuerme++;
                }
                var gesperrt = BoersenVersuch.Sperrt(grund, i);
                sturm |= gesperrt;
                var eigenerSturm = sturm;
                var unruhe = ki is not null && bremse != "klein" && ki[i] >= BoersenKi.Unruhe;   // ohne Schätzung NaN, dann nie
                sturm |= unruhe;
                // Im Sturm aussteigen, wenn das gewählt wurde. Vor der Kaufprüfung, damit nicht
                // im selben Takt verkauft und wieder gekauft wird.
                if (sturm && (sturmRaus && eigenerSturm || gesperrt && BoersenVersuch.Raus || unruhe && bremse == "raus") && haelt && i - letzterKauf >= mindestHalten)
                {
                    Verkaufen(100, "Sturmwarnung");
                    sturmAusstiege++;
                    haelt = menge > Eps;
                }
                var gewinn = haelt ? (kurs - kosten / menge) / (kosten / menge) * 100 : 0;
                {
                    // 1 heißt kaufen – oder nachkaufen, wenn er schon hält (BoersenQAgent.Zug).
                    // „Unbekannt“ heißt: Diese Marktlage kam beim Lernen nie vor. Dann ist Nichtstun
                    // keine Entscheidung, sondern Ratlosigkeit – und genau das will man wissen,
                    // wenn im Prüfteil kaum noch gehandelt wird.
                    var (aktion, unbekannt) = BoersenQAgent.HandlungMitKenntnis(
                        modell, grund, i, haelt, gewinn, kaufFreude);
                    if (unbekannt) unbekannteLagen++;
                    aktion = BoersenVersuch.Aktion(grund, i, aktion);
                    if (satzTrifft is not null) aktion = BoersenKaufSatz.Anwenden(aktion, satzTrifft[i], satzNur);
                    var willKaufen = aktion == 1;
                    // Im Sturm wird nicht eingestiegen – das ist der ganze Zweck der Warnung.
                    if (willKaufen && sturm) sturmKaeufe++;
                    else if (willKaufen && i < pauseBis) pausiert++;
                    else if (willKaufen && stufe < stufen)
                    {
                        // Der Einsatz hängt an der Stufe: Ein Profil verteilt dasselbe Geld
                        // anders über die vier Stufen (BoersenStufen.Einsatz).
                        // Die Stufenzahl gehört dazu: Die Profile sind für vier Stufen aufgeschrieben und
                        // werden bei anderer Zahl umgelegt (BoersenStufen.Gewicht).
                        var stufenEinsatz = BoersenStufen.Einsatz(stufenProfil, stufe, einsatz, stufen,
                            kursAbhaengig ? BoersenStufen.Abstand(kerzen, i) : 0, kosten);
                        if (bremse == "klein" && ki is not null && ki[i] > 1) stufenEinsatz *= Math.Max(0.2, 1 / ki[i]);
                        // Reicht das Geld nach einem Verlust nicht mehr für die volle Stufe, wird mit
                        // dem gekauft, was da ist – wie im Korb. Vorher fiel der Kauf ganz aus: Bei
                        // vollem Einsatz in einer Stufe war nach dem ersten Verlust für immer Schluss.
                        // Reste unter einer Viertelstufe bleiben liegen, sie zahlten fast nur Gebühr;
                        // ohne Bestand gilt das nicht, sonst stünde er wieder still.
                        if (geld < stufenEinsatz && (stufe == 0 || geld >= stufenEinsatz / 4)) stufenEinsatz = geld;
                        var stueck = AgentStueck(s, stufenEinsatz, kurs, typ);
                        var brutto = stueck * kurs;
                        var gebuehr = geb(brutto);
                        if (stueck > Eps && brutto + gebuehr <= geld + 0.005)
                        {
                            // Erst hier zählen: Reicht das Geld nicht, findet der Kauf nicht statt
                            // und kostet folglich auch nichts.
                            gebuehren += gebuehr;
                            geld -= brutto + gebuehr;
                            menge += stueck;
                            kosten += brutto + gebuehr;
                            // Erste Stufe einer neuen Lage: Hier beginnt eine Marktzeit-Spanne.
                            if (spannen is not null && stufe == 0) spanneAb = i;
                            stufe++; kaeufe++; letzterKauf = i;
                            buch?.Kauf(0, i, kurs, brutto);
                            // Erster Kauf nach einem Ausstieg: nachsehen, wie es weiterging.
                            if (letzterAusstieg >= 0)
                            {
                                wiederEin++;
                                abstandSumme += i - letzterAusstieg;
                                letzterAusstieg = -1;
                                var tief = double.MaxValue;
                                for (var j = i + 1; j < Math.Min(i + 1 + rueckblick, bis); j++)
                                    if (kerzen[j].Low > 0) tief = Math.Min(tief, kerzen[j].Low);
                                if (tief < kurs && kurs > 0)
                                {
                                    var weiter = (1 - tief / kurs) * 100;
                                    zuFrueh++;
                                    zuFruehSumme += weiter;
                                    zuFruehSchlimmst = Math.Max(zuFruehSchlimmst, weiter);
                                }
                            }
                        }
                    }
                    // Die Mindesthaltedauer: Der Lerner darf verkaufen wollen, aber nicht sofort
                    // wieder. Sie ist die direkteste Bremse gegen zu häufigen Handel – anders als
                    // die Pause, die nur den Wiedereinstieg verzögert, kürzt sie die Zahl der
                    // Runden selbst. Die Notbremse hält sie NICHT auf: Ein Schutz, der auf einen
                    // Termin wartet, ist kein Schutz.
                    else if (aktion == 2 && haelt && i - letzterKauf >= mindestHalten)
                        Verkaufen(verkaufNachKurs ? BoersenStufen.VerkaufAnteil(stufenProfil, verkaufAnteil, BoersenStufen.Abstand(kerzen, i)) : verkaufAnteil, "Lerner");
                }
            }

            var wert = geld + menge * kurs;
            spitze = Math.Max(spitze, wert);
            if (spitze > 0) rueckschlag = Math.Max(rueckschlag, (spitze - wert) / spitze * 100);
            verlauf?.Add((i, wert));
            if (anteile is not null && wert > 0) anteile[i - von] = menge * kurs / wert;
            continue;

            // Verkauf nach dem eingestellten Anteil. Bleibt nur ein Krümel übrig, ist die Runde
            // trotzdem zu Ende – genau wie im echten Agenten.
            void Verkaufen(double anteil, string warum)
            {
                var teil = menge * BoersenStufen.Anteil(menge, anteil, kurs, einsatz) / 100.0;
                var bruttoV = teil * kurs;
                buch?.Verkauf(0, i, kurs, bruttoV, teil / menge * 100, warum);
                var gebuehrV = geb(bruttoV);
                gebuehren += gebuehrV;
                geld += bruttoV - gebuehrV;
                var kostenAnteil = kosten * Math.Min(1, teil / menge);
                var vorherMenge = menge;
                var vorherKosten = kosten;
                menge -= teil;
                kosten -= kostenAnteil;
                if (menge <= Eps) { menge = 0; kosten = 0; }
                // Nach einem vollständigen Ausstieg beginnt der Höchstkurs neu: Sonst hinge die
                // nachgezogene Bremse beim nächsten Einstieg noch am Hoch der vorigen Runde und
                // löste womöglich sofort aus.
                if (menge <= Eps) hoechst = 0;
                if (menge <= vorherMenge * 0.05)
                {
                    stufe = 0;
                    letzterAusstieg = i;
                    // Vollständig draußen: Die Spanne ist zu Ende.
                    if (spannen is not null && spanneAb >= 0) { spannen.Add((spanneAb, i)); spanneAb = -1; }
                    if (pause > 0) pauseBis = i + pause;   // Ausstieg – ab jetzt gilt die Pause
                }
                // Teilverkauf: Die Stufen folgen dem Geld, das noch drinsteckt (BoersenStufen).
                else stufe = BoersenStufen.NachVerkauf(stufe, vorherKosten, kosten, einsatz);
                verkaeufe++;
            }
        }

        // Hält er am Ende noch, bleibt die letzte Spanne offen. Sie hier zu schließen ist wichtig:
        // Bei einem Lerner, der zum Schluss im Markt sitzt, ist das oft die längste von allen.
        if (spannen is not null && spanneAb >= 0) spannen.Add((spanneAb, bis - 1));
        if (bestand is not null && kerzen[bis - 1].Close is > 0 and var schluss)
        {
            var wert = geld + menge * schluss;
            var haelt = menge > Eps && wert > 0;
            bestand.Anteil = haelt ? menge * schluss / wert : 0;
            bestand.Einstand = haelt ? kosten / menge / schluss : 0;
            bestand.Hoechst = haelt ? hoechst / schluss : 0;
            bestand.SeitKauf = haelt ? Math.Min(bis - letzterKauf, 100_000) : 0;
            bestand.Pause = (int)Math.Clamp((long)pauseBis - bis, 0, 1000);
        }
        var haltenStueck = (start - geb(start)) / kerzen[von].Close;
        return new TrainingLauf(geld + menge * kerzen[bis - 1].Close, haltenStueck * kerzen[bis - 1].Close,
            rueckschlag, kaeufe, verkaeufe, notbremsen, modelle.Length > 0 ? modelle[^1].Modell.Lagen : 0, pausiert,
            unbekannteLagen,
            wiederEin, zuFrueh,
            zuFrueh > 0 ? Math.Round(zuFruehSumme / zuFrueh, 2) : 0,
            Math.Round(zuFruehSchlimmst, 2),
            wiederEin > 0 ? Math.Round((double)abstandSumme / wiederEin, 1) : 0,
            mitnahmen, Math.Round(gebuehren, 2), bis - von, stuerme, sturmKaeufe, sturmAusstiege);
    }

    /// <summary>
    /// Holt die Kurse für Kauftraining und Kurs-Analyse: mit Vorlauf für das größte Lernfenster,
    /// in der Spielwährung, im gewünschten Takt gebündelt – und sagt, wo der handelbare Teil beginnt
    /// (<c>Beginn</c>) und wo der Lernteil endet (<c>Grenze</c>, zwei Drittel). <b>Eine</b> Stelle für
    /// beide, damit die Analyse genau die Kurse sieht, mit denen danach trainiert wird.
    /// </summary>
    private async Task<(List<Kerze> Kerzen, BoersenMeta Meta, int Beginn, int Grenze, string? Hinweis)>
        TrainingKurseAsync(BoersenStand s, string sym, double jahre, BoersenTakt.Info takt, int maxLernfenster)
    {
        var (roh, meta, vonTs, hinweis) = await TrainingRohAsync(s, sym, jahre, takt, maxLernfenster);
        var kerzen = BoersenTakt.Buendeln(roh, takt.Buendel);
        var beginn = kerzen.FindIndex(k => k.Ts >= vonTs);
        if (beginn < 0) beginn = 0;
        // Ohne Vorlauf kann der Lerner die Lage nicht bestimmen – dann ein Stück später anfangen.
        if (beginn < BoersenQAgent.Vorlauf) beginn = Math.Min(BoersenQAgent.Vorlauf, Math.Max(0, kerzen.Count - 1));
        var handelbar = kerzen.Count - beginn;
        if (handelbar < 60)
            throw new BoersenFehler($"Für dieses Wertpapier gibt es im Takt „{takt.Name}“ zu wenige Kurse – "
                + "längeren Zeitraum oder gröberen Takt wählen");

        // Zwei Drittel lernen, ein Drittel prüfen
        var grenze = beginn + handelbar * 2 / 3;
        if (MessPruefTage > 0)
        {
            var ab = (MessEnde ?? DateTimeOffset.UtcNow).AddDays(-MessPruefTage).ToUnixTimeSeconds();
            grenze = kerzen.FindIndex(k => k.Ts >= ab);
            if (grenze < beginn + 40 || kerzen.Count - grenze < 4) throw new BoersenFehler("In diesem Abschnitt gibt es zu wenige Kurse");
        }
        if (MessPruefAb > 0)
        {
            // „Heute“ prüft genau die letzte Kerze, gelernt wird aus allen davor.
            grenze = double.IsInfinity(MessPruefAb) ? kerzen.Count - 1 : kerzen.FindIndex(k => k.Ts >= MessPruefAb);
            if (grenze < 0) throw new BoersenFehler(NochKeineKurse);
            if (grenze < beginn + 250) throw new BoersenFehler("Zu wenige Kurse: Zum Lernen ist mindestens ein Jahr nötig");
        }
        BoersenKi.Anhaengen(kerzen, sym, takt.Schluessel);
        return (kerzen, meta, beginn, grenze, hinweis);
    }

    /// <summary>Nur für den Prüfstand (benchmarks/10-pruefstand): tut so, als wäre es dieser Tag. Sonst immer null.</summary>
    internal static DateTimeOffset? MessEnde;
    /// <summary>Nur im eigenen Programm eines Live-Duells an einer einzelnen Aktie: Der Prüfteil sind genau die letzten so vielen Tage statt eines Drittels.</summary>
    internal static int MessPruefTage;
    /// <summary>Nur im Rechenprogramm des Tagestrainings: Ab diesem Zeitpunkt wird gehandelt statt gelernt, unendlich = nur die letzte Kerze. 0 = aus.</summary>
    internal static double MessPruefAb;
    internal const string NochKeineKurse = "In diesem Zeitraum gibt es noch keine Kurse";
    /// <summary>Nur im Rechenprogramm des Massentests: Der Prüfteil Takt für Takt. Wert ist nur das Geld des Lerners, Anteil dessen Teil im Markt.</summary>
    internal static bool MessWegMerken;
    internal static List<(double Ts, double Wert, double Anteil, double Kurs)>? MessWeg;

    /// <summary>
    /// Dieselben Kurse, noch <b>ungebündelt</b>: Der Korb muss die Reihen mehrerer Papiere erst
    /// aneinander angleichen und darf sie danach erst zu größeren Takten zusammenfassen
    /// (<see cref="BoersenZeitachse"/>). <c>VonTs</c> ist der Zeitpunkt, ab dem gehandelt werden soll.
    /// </summary>
    private async Task<(List<Kerze> Kerzen, BoersenMeta Meta, double VonTs, string? Hinweis)>
        TrainingRohAsync(BoersenStand s, string sym, double jahre, BoersenTakt.Info takt, int maxLernfenster)
    {
        // Kurse holen: davor so viel Vorlauf, wie das größte Lernfenster braucht. Im Stundentakt
        // reicht der Kursdienst nur rund zwei Jahre zurück – dann wird der Zeitraum gekürzt statt
        // abgelehnt, und das steht als Hinweis im Ergebnis.
        takt = BoersenKrypto.Takt(takt, sym);
        var bis = MessEnde ?? DateTimeOffset.UtcNow;
        var von = bis.AddDays(-jahre * 365);
        // Wunsch: so viel Vorlauf, dass das größte Lernfenster vom ersten Takt an voll ist.
        // Muss: die 61 Takte, die der Lerner zum Erkennen der Lage braucht, plus etwas Luft. Reicht
        // der Kursdienst nicht so weit, wird nur das Muss erzwungen – das Lernfenster wächst dann
        // in den ersten Wochen eben mit, statt den ganzen Zeitraum zusammenzustreichen.
        var wunschVorlauf = (BoersenQAgent.Vorlauf + maxLernfenster + 1) * takt.KalenderSek;
        var mindestVorlauf = (BoersenQAgent.Vorlauf + 120) * takt.KalenderSek;
        // Der Kursdienst zählt von heute zurück, nicht vom Ende der Zeitspanne. Bei einem Ende vor wenigen Tagen reicht seine Reserve;
        // dort bleibt der Beginn gleich, damit ein nachgerechnetes Ergebnis dieselben Kurse bekommt.
        var frueheste = (bis < DateTimeOffset.UtcNow.AddDays(-20) ? new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero) : bis).AddDays(-takt.MaxTageZurueck);
        string? hinweis = null;
        var holenAb = von.AddSeconds(-wunschVorlauf);
        if (holenAb < frueheste)
        {
            holenAb = frueheste;
            // Bleibt nach dem Mindestvorlauf zu wenig übrig, rückt auch der Start nach hinten.
            var frueherStart = frueheste.AddSeconds(mindestVorlauf);
            if (von < frueherStart)
            {
                von = frueherStart;
                hinweis = $"Im Takt „{takt.Name}“ reicht der Kursdienst nur rund {takt.MaxTageZurueck} Tage zurück – "
                    + "und davor braucht der Lerner noch seinen Vorlauf. Der Zeitraum wurde deshalb auf "
                    + $"{Fmt((bis - von).TotalDays, 0)} Tage gekürzt.";
            }
        }
        if (von >= bis.AddDays(-20))
            throw new BoersenFehler($"Im Takt „{takt.Name}“ bleibt für diesen Zeitraum zu wenig übrig – "
                + "kürzeren Zeitraum oder den Takt „1 Tag“ wählen");
        List<Kerze> kerzen;
        BoersenMeta meta;
        try
        {
            (kerzen, meta) = await BoersenKrypto.VerlaufAsync(sym,
                holenAb.ToUnixTimeSeconds(), bis.ToUnixTimeSeconds(), takt.Intervall);
        }
        catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        if (kerzen.Count > 25_000 * takt.Buendel) kerzen = kerzen.Skip(kerzen.Count - 25_000 * takt.Buendel).ToList();

        var fx = await BoersenKurse.FxAsync(meta.Currency, s.Settings.Currency);
        if (fx != 1)
            kerzen = kerzen.Select(k => new Kerze(k.Ts, k.Open * fx, k.High * fx, k.Low * fx, k.Close * fx)).ToList();

        return (kerzen, meta, von.ToUnixTimeSeconds(), hinweis);
    }

    /// <summary>
    /// Nur die Kurs-Analyse, ohne zu trainieren: Sie schaut sich den Kursverlauf des Wertpapiers an
    /// und leitet daraus Startwerte ab (Verlustgrenze, Lernfenster, Durchgänge, Rat zum Takt).
    /// Gerechnet wird auf demselben Lernteil, den danach auch das Training benutzt – der Prüfteil
    /// bleibt ungesehen. Verändert nichts.
    /// </summary>
    public async Task<object> KursAnalyseAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        const int stufen = 4;
        var gesamt = Math.Clamp(Zahl(d["einsatz"], "Einsatz", pflicht: false) ?? 10_000, 4, 1e9);
        var einsatz = Math.Max(1, Math.Round(gesamt / stufen, 2));
        var liste = TrainingListe(takt);

        var (kerzen, meta, beginn, grenze, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, liste.Max(k => k.Lernfenster));
        var analyse = BoersenKursAnalyse.Rechnen(kerzen, beginn, grenze, takt,
            Gebuehr(s, einsatz) / einsatz, einsatz, s.Settings.FeeFixed, s.Settings.FeePct);

        return new
        {
            symbol = sym, name = meta.Name, typ = meta.Type,
            takt = takt.Schluessel, taktName = takt.Name,
            waehrung = s.Settings.Currency,
            von = kerzen[beginn].Ts, bis = kerzen[Math.Max(beginn, grenze - 1)].Ts,
            einsatz, stufen, hinweis,
            analyse,
        };
    }

    // ───────────────────────────── Das Training in drei Schritten ─────────────────────────────
    //
    //   Laden     – Geld, Zeitraum, Takt, Kurse und was die Kurse selbst sagen. Hängt an keiner
    //               Stellschraube.
    //   Wählen    – auf dem Lernteil das beste Gedächtnis für eine Stellung suchen.
    //   Auswerten – das gewählte einmal über den Prüfteil schicken und alles zusammenschreiben.
    //
    // Von Hand läuft „Wählen“ einmal, in der Automatik (BoersenSpielAutomatik.cs) für jede Stellung
    // des Rasters. Beide nehmen dieselben drei Schritte – deshalb steht hinter „Automatik“ und
    // „noch einmal von Hand gerechnet“ dieselbe Zahl.

    /// <summary>So viele Stufen verteilt das Training den Einsatz – immer.</summary>
    private const int TrainingStufen = 4;

    /// <summary>
    /// Die Stellschrauben, die keine Frage der Lebenslage sind, sondern des Handelns: Sie lassen
    /// sich ausprobieren. <c>PauseEin</c> = -1 heißt „so lang, wie die Kurse es vorschlagen“.
    /// </summary>
    private readonly record struct TrainingStellung(
        double Verlust, double VerkaufAnteil, int PauseEin, double KaufFreude, string Charakter,
        // false = eine innere Probe der Automatik: nur die einfache Suche, ohne Nachschärfen
        bool Voll = true,
        int Stufen = TrainingStufen, double RasterWeite = 1, string Eigen = "",
        bool FreudeFest = false, double QuoteVon = 0, double QuoteBis = 0, bool ZahlFest = false,
        // Betrag nach Kurs: null = ausprobieren, sonst die feste Stärke (0 = aus)
        double? Kurs = 0,
        // Den Verkaufsanteil feiner suchen und vom Kurs abhängig machen
        bool VerkaufSuchen = false,
        // Startwert des Nachschärfens; Runden > 0 (aus einem Seed wie „4711-839“) rechnet genau so viele
        int Seed = 1, int Runden = 0,
        // So viele Runden wird weitergeschärft, sobald eine Einstellung das Halten schlägt
        int Nach = NachRunden,
        // Der Kaufsatz dieses Durchlaufs, leer = nur der Lerner; KaufSaetze: ob Kaufsätze gesucht werden
        string KaufSatz = "", bool KaufSaetze = true)
    {
        /// <summary>Die Kauffreuden, die antreten: alle, oder nur die fest eingestellte.</summary>
        public double[] Freuden(double[] alle) => FreudeFest ? [KaufFreude] : alle;

        // ── Die gewünschte Handelsquote: Käufe plus Verkäufe je 100 Takte, gemessen am Lernteil ──
        public bool QuoteAktiv => QuoteVon > 0 || QuoteBis > 0;
        /// <summary>Wie weit eine Quote außerhalb der Spanne liegt – 0 heißt: passt.</summary>
        public double Fern(double quote) => quote < QuoteVon ? QuoteVon - quote : QuoteBis > 0 && quote > QuoteBis ? quote - QuoteBis : 0;
        public static double Quote(int handel, int takte) => takte > 0 ? handel * 100.0 / takte : 0;
        /// <summary>Nur was in der Spanne liegt; passt nichts, das, was ihr am nächsten kommt.</summary>
        public IReadOnlyList<T> Nah<T>(IReadOnlyList<T> liste, Func<T, double> quote)
        {
            if (!QuoteAktiv || liste.Count == 0) return liste;
            var ich = this;
            var fern = liste.Select(x => ich.Fern(quote(x))).ToArray();
            var grenze = fern.Min() is > 0 and var m ? m + 0.25 : 0;
            return [.. liste.Where((_, i) => fern[i] <= grenze)];
        }

        /// <summary>Hat der Nutzer die Beträge je Stufe selbst festgelegt? Dann sucht niemand Verteilung oder Zahl.</summary>
        public bool StufenFest => Eigen.Length > 0;
        public string Grundprofil => BoersenStufen.MitKurs(StufenFest ? Eigen : "gleich", Kurs ?? 0).Id;
        public BoersenStufen.Profil[] Profile => StufenFest ? [BoersenStufen.ProfilOder(Grundprofil)]
            : Kurs is null or 0 ? BoersenStufen.Profile : [.. BoersenStufen.Profile.Select(KursDazu)];
        private BoersenStufen.Profil KursDazu(BoersenStufen.Profil p) => BoersenStufen.MitKurs(p.Id, Kurs ?? 0);
        /// <summary>Die Kursstärken, die antreten; leer, wenn eine fest eingestellt ist.</summary>
        public double[] Kursstaerken => Kurs is null ? BoersenTief.Wahl<double[]>([-40, -20, -10, 10, 20, 40],
            [-60, -40, -30, -20, -10, -5, 5, 10, 20, 30, 40, 60]) : [];

        public double[] Verkaufsstaerken => VerkaufSuchen ? BoersenTief.Wahl<double[]>([-40, -20, -10, 10, 20, 40],
            [-60, -40, -30, -20, -10, -5, 5, 10, 20, 30, 40, 60]) : [];
        /// <summary>Verkaufsanteil × Kursstärke, beides zusammen: Der Anteil ist nur der Mittelwert, um den der Kurs ihn verschiebt.</summary>
        public (double Anteil, double Staerke)[] VerkaufKreuz()
        {
            if (!VerkaufSuchen) return [];
            double[] staerken = [0, .. Verkaufsstaerken];
            return [.. from a in BoersenTief.Wahl<double[]>([100, 90, 80, 70, 60, 50, 40, 33, 25, 15],
                           [100, 95, 90, 85, 80, 75, 70, 65, 60, 55, 50, 45, 40, 33, 25, 20, 15, 10])
                       from v in staerken select (a, v)];
        }

        /// <summary>
        /// Betrag nach Kurs × Stufenzahl × Verteilung. Alle drei zusammen, weil sie dasselbe Geld aufteilen: Wer bei
        /// tiefem Kurs viel setzt, braucht vielleicht weniger Stufen.
        /// </summary>
        public (int Zahl, BoersenStufen.Profil Profil)[] KursKreuz()
        {
            var ich = this;
            return [.. from st in Zahlen(StufenZahlen)
                       from pr in st == 1 ? ich.Profile[..1] : ich.Profile
                       from k in ich.Kursstaerken
                       select (st, BoersenStufen.MitKurs(pr.Id, k))];
        }
        /// <summary>Die Stufenzahlen, die antreten: alle, oder nur die fest eingestellte (auch bei eigenen Beträgen).</summary>
        public int[] Zahlen(int[] alle) => StufenFest || ZahlFest ? [Stufen] : alle;
        public int[] AndereStufen(int jetzt) => [.. Zahlen(StufenZahlen).Where(x => x != jetzt)];

        /// <summary>
        /// Jede andere Stufenzahl mit jeder Verteilung und mehreren Notbremsen. Nur an der besten Einstellung
        /// gemessen verlor eine andere Zahl oft bloß, weil Verteilung und Bremse für die alte gemacht waren.
        /// Gelernt wird je Zahl nur einmal, der Rest sind reine Durchläufe.
        /// </summary>
        public IEnumerable<(int Zahl, BoersenStufen.Profil Profil, double Bremse)> StufenKreuz(int jetzt)
        {
            var ich = this;
            return from st in AndereStufen(jetzt)
                   from pr in st == 1 ? ich.Profile[..1] : ich.Profile
                   from bf in BoersenTief.Wahl<double[]>([0.7, 1, 1.4], [0.5, 0.7, 0.85, 1, 1.2, 1.5, 2])
                   select (st, pr, bf);
        }
    }

    /// <summary>Feste Kauffreude und gewünschte Handelsquote aus der Anfrage – bis 0 heißt: nach oben offen.</summary>
    private static (bool Fest, double Von, double Bis) FreudeUndQuote(JsonObject d)
    {
        var von = Math.Clamp(Zahl(d["quoteVon"], "Handelsquote von", pflicht: false, positiv: false) ?? 0, 0, 200);
        var bis = Math.Clamp(Zahl(d["quoteBis"], "Handelsquote bis", pflicht: false, positiv: false) ?? 0, 0, 200);
        if (bis > 0 && bis < von) throw new BoersenFehler("Bei der Handelsquote muss „bis“ größer sein als „von“");
        return (d["freudeFest"] is JsonValue f && f.TryGetValue<bool>(out var b) && b, von, bis);
    }

    /// <summary>„kursStufen“: „auto“ probiert aus, eine Zahl gilt fest. Eigene Beträge bleiben bei „auto“ unverändert,
    /// denn dort steht „fest“ dran; wer sie am Kurs hängen will, stellt eine Stärke ein.</summary>
    private static double? KursLesen(JsonObject d)
    {
        if (d["kursStufen"] is JsonValue v && v.TryGetValue<string>(out var wort) && wort == "auto")
            return d["stufenBetraege"] is JsonArray ? 0 : null;
        return Math.Clamp(Zahl(d["kursStufen"], "Betrag nach Kurs", pflicht: false, positiv: false) ?? 0, -100, 100);
    }

    /// <summary>
    /// Der Seed aus der Anfrage: „4711“ (rechnet, bis die Zeit um ist) oder „4711-35“ (genau 35 Runden, also
    /// auf gleichen Kursen exakt dasselbe Ergebnis, egal wie schnell der Server gerade ist).
    /// </summary>
    private static (int Seed, int Runden) SeedLesen(JsonObject d)
    {
        var text = (d["seed"] as JsonValue)?.ToString().Trim() ?? "";
        // Ohne Angabe jedes Mal ein anderer. StellungLesen setzt ihn in die Anfrage, damit alle denselben sehen.
        if (text.Length == 0) d["seed"] = text = Random.Shared.Next(1, 1_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var teile = text.Split('-');
        if (teile.Length > 2 || !int.TryParse(teile[0], out var seed) || seed is < 1 or > 999_999_999)
            throw new BoersenFehler("Der Seed muss eine Zahl von 1 bis 999999999 sein, zum Beispiel 4711");
        var runden = 0;
        if (teile.Length == 2 && (!int.TryParse(teile[1], out runden) || runden is < 1 or > 20_000))
            throw new BoersenFehler("Hinter dem Strich im Seed steht die Zahl der Runden, zum Beispiel 4711-35");
        return (seed, runden);
    }

    /// <summary>
    /// Das Gebiet, das ein Seed zusätzlich absucht. Acht gibt es: enge oder weite Notbremse, feines oder grobes
    /// Raster, wenige oder viele Stufen. Aufeinanderfolgende Seeds liegen in verschiedenen Gebieten, acht
    /// hintereinander decken alle ab.
    /// </summary>
    private readonly record struct SeedGebiet(int Nummer, double Bremse, bool MitStufen)
    {
        public static SeedGebiet Zu(int seed, IEnumerable<double> bremsen, bool stufenFrei)
        {
            var liste = bremsen.Where(x => x > 0).Distinct().Order().ToArray();
            return new((seed - 1) % 8, liste.Length > 0 ? liste[liste.Length / 2] : 10, stufenFrei);
        }

        private bool Weit => (Nummer & 1) == 1;
        private bool Grob => (Nummer & 2) == 2;
        private bool Viele => (Nummer & 4) == 4;

        public bool Drin(double bremse, double weite, int stufen) =>
            (Weit ? bremse >= Bremse : bremse <= Bremse) && (Grob ? weite >= 1 : weite <= 1)
            && (!MitStufen || (Viele ? stufen >= 4 : stufen <= 3));

        public string Name => $"Notbremse {(Weit ? "ab" : "bis")} {Fmt(Bremse, 1)} %, {(Grob ? "grobes" : "feines")} Raster"
            + (!MitStufen ? "" : Viele ? ", 4 bis 8 Stufen" : ", 1 bis 3 Stufen");
    }

    /// <summary>Gibt Kauffreude und Handelsquote an das Abschlusstraining der Automatik weiter.</summary>
    private static void FreudeUndQuoteWeiter(JsonObject von, JsonObject nach)
    {
        foreach (var feld in new[] { "freudeFest", "quoteVon", "quoteBis", "stufenZahlFest", "kursStufen", "verkaufSuchen", "seed", "grundstock", "runden", "rasterWeite", "haltenAb", "kaufSaetze", "wissen" })
            if (von[feld] is { } w) nach[feld] = w.DeepClone();
    }

    private static double QuoteVon(StufenZeile z) => TrainingStellung.Quote(z.Lauf.Kaeufe + z.Lauf.Verkaeufe, z.Lauf.Takte);

    /// <summary>
    /// Ohne Startguthaben: Der Nutzer legt die Beträge je Stufe fest („stufenBetraege“). Startguthaben und
    /// Einsatz sind dann ihre Summe. Muss am Anfang jedes Trainings stehen, bevor jemand diese Werte liest.
    /// </summary>
    private static void EigeneStufen(JsonObject d)
    {
        if (d["stufenBetraege"] is not JsonArray { Count: > 0 } liste) return;
        var werte = liste.Select(x => Zahl(x, "Betrag je Stufe") ?? 0).ToArray();
        if (werte.Length > 8) throw new BoersenFehler("Höchstens 8 Stufen");
        if (werte.Any(x => x is < 1 or > 1e8)) throw new BoersenFehler("Jede Stufe braucht einen Betrag zwischen 1 und 100.000.000");
        var summe = Math.Round(werte.Sum(), 2);
        if (summe < 100) throw new BoersenFehler("Die Stufen müssen zusammen mindestens 100 ergeben");
        d["start"] = summe; d["einsatz"] = summe; d["stufen"] = (double)werte.Length;
        d["stufenEigen"] = BoersenStufen.EigeneKennung(werte);
    }

    /// <summary>Liest die Stellschrauben aus dem Anfragekörper – für alle Trainings dieselbe Prüfung.</summary>
    private static TrainingStellung StellungLesen(JsonObject d)
    {
        var verlust = Zahl(d["verlust"], "Verlustgrenze", pflicht: false) ?? 15;
        if (verlust is < 1 or > 90) throw new BoersenFehler("Die Verlustgrenze muss zwischen 1 und 90 Prozent liegen");
        var verkaufAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100;
        if (verkaufAnteil is < 1 or > 100)
            throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");
        // positiv: false – die 0 ist hier die Vorgabe und heißt „aus“, kein Tippfehler.
        var pause = (int)Math.Clamp(Zahl(d["pause"], "Pause", pflicht: false, positiv: false) ?? 0, -1, 500);
        var kaufFreude = Math.Clamp(Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) ?? 0, 0, 100);
        // Stufenzahl und Rasterweite sind STARTWERTE, keine Festlegungen: Die Suche probiert
        // weiterhin die ganze Leiter durch. Was der Nutzer hier einträgt, ist der Anker der
        // Sparsamkeitsregel – bei Gleichstand gewinnt sein Wert, nicht irgendein gefundener.
        var stufen = (int)Math.Clamp(
            Zahl(d["stufen"], "Stufenzahl", pflicht: false) ?? TrainingStufen, 1, 8);
        var rasterWeite = Math.Clamp(
            Zahl(d["rasterWeite"], "Rasterweite", pflicht: false) ?? 1, 0.2, 4);
        var (fest, qVon, qBis) = FreudeUndQuote(d);
        return new(verlust, verkaufAnteil, pause, kaufFreude, Text(d, "charakter") ?? "auto",
            true, stufen, rasterWeite, d["stufenBetraege"] is JsonArray ? Text(d, "stufenEigen") ?? "" : "", fest, qVon, qBis,
            d["stufenZahlFest"] is JsonValue sf && sf.TryGetValue<bool>(out var zf) && zf,
            KursLesen(d), d["verkaufSuchen"] is JsonValue vs && vs.TryGetValue<bool>(out var vf) && vf, SeedLesen(d).Seed, SeedLesen(d).Runden,
            (int)Math.Clamp(Zahl(d["runden"], "Runden", pflicht: false) ?? BoersenTief.Wahl(NachRunden, NachRundenTief), 1, 10_000),
            KaufSaetze: !(d["kaufSaetze"] is JsonValue ks && ks.TryGetValue<bool>(out var kaufSaetze) && !kaufSaetze));
    }

    /// <summary>
    /// Die Gedächtnisse, die gegeneinander antreten: die festen aus der Liste (nach Charakter
    /// eingeschränkt, „vorsichtig“ heißt langes Gedächtnis, „mutig“ kurzes) und davor die aus dem
    /// Kursverlauf abgeleiteten. Die abgeleiteten ersetzen die festen nicht – nur im Wettbewerb
    /// sieht man, ob die Ableitung etwas taugt –, und sie kommen mit zwei Nachbarn, weil die Zahl
    /// eine Schätzung ist und kein Punkt.
    /// </summary>
    /// <param name="knapp">
    /// true: nur zwei Gedächtnisse statt aller – das aus den Kursen abgeleitete und eines aus der
    /// festen Liste. Dafür gibt es die Automatik: Sie rechnet dasselbe Papier hundertfach durch,
    /// und das volle Feld an Gedächtnissen je Rasterzeile wäre ein Vielfaches an Rechenzeit, ohne
    /// die Rangfolge der Stellschrauben zu ändern. Das richtige Gedächtnis sucht danach das
    /// gewöhnliche Training mit der Siegereinstellung.
    /// </param>
    private static List<(string Name, int Lernfenster, int Episoden, bool Abgeleitet)> TrainingKandidaten(
        BoersenKursAnalyse.Ergebnis analyse, BoersenTakt.Info takt, string charakter, bool knapp = false)
    {
        var liste = TrainingListe(takt);
        var grundliste = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;
        var mitte = grundliste[grundliste.Length / 2].Lernfenster;
        var fest = charakter switch
        {
            "vorsichtig" => liste.Where(k => k.Lernfenster > mitte).ToArray(),
            "ausgewogen" => liste.Where(k => k.Lernfenster == mitte).ToArray(),
            "mutig" => liste.Where(k => k.Lernfenster < mitte).ToArray(),
            _ => liste,
        };
        if (fest.Length == 0) fest = liste;
        var aus = new List<(string Name, int Lernfenster, int Episoden, bool Abgeleitet)>();
        if (analyse.Lernfenster > 0)
        {
            var (unten, oben) = takt.Tagesliste ? (80, 500) : (400, 3000);
            foreach (var (name, faktor) in new (string, double)[]
            {
                ("aus den Kursen abgeleitet", 1),
                ("abgeleitet, kürzeres Gedächtnis", 0.6),
                ("abgeleitet, längeres Gedächtnis", 1.6),
            })
            {
                var fenster = Math.Clamp((int)Math.Round(analyse.Lernfenster * faktor), unten, oben);
                if (aus.Any(x => x.Lernfenster == fenster)
                    || fest.Any(x => x.Lernfenster == fenster && x.Episoden == analyse.Episoden)) continue;
                aus.Add((name, fenster, analyse.Episoden, true));
            }
        }
        aus.AddRange(fest.Select(k => (k.Name, k.Lernfenster, k.Episoden, false)));
        if (!knapp) return aus;

        // Knapp: das erste abgeleitete und das erste feste Gedächtnis, mehr nicht. Doppelt
        // genannte fallen schon oben weg, deshalb kann hier auch nur eines übrig bleiben.
        var zwei = new List<(string Name, int Lernfenster, int Episoden, bool Abgeleitet)>();
        var ersteAbgeleitet = aus.FindIndex(x => x.Abgeleitet);
        if (ersteAbgeleitet >= 0) zwei.Add(aus[ersteAbgeleitet]);
        var ersteFeste = aus.FindIndex(x => !x.Abgeleitet);
        if (ersteFeste >= 0) zwei.Add(aus[ersteFeste]);
        return zwei.Count > 0 ? zwei : aus;
    }

    // ───────── Zwischenwerte beim Gedächtnis (Nachschärfen) ─────────

    private static bool GleichesGedaechtnis(BoersenQLernen a, BoersenQLernen b) =>
        a.Lernfenster == b.Lernfenster && a.Episoden == b.Episoden && a.Weitblick == b.Weitblick;

    private static string GedaechtnisName(BoersenQLernen q) =>
        $"Gedächtnis {q.Lernfenster} Takte, {q.Episoden} Durchgänge, Weitblick {q.Weitblick} (nachgeschärft)";

    /// <summary>
    /// Wie kurz und wie lang ein nachgeschärftes Gedächtnis sein darf: die Spanne des gewählten Charakters und etwas
    /// darüber hinaus, damit auch die Werte zwischen zwei Charakteren drankommen. Nie länger als das längste der
    /// Liste, denn weiter reicht der geladene Vorlauf nicht.
    /// </summary>
    private static (int Von, int Bis) GedaechtnisSpanne(BoersenKursAnalyse.Ergebnis analyse, BoersenTakt.Info takt, string charakter)
    {
        var fest = TrainingKandidaten(analyse, takt, charakter).Where(x => !x.Abgeleitet).Select(x => x.Lernfenster).ToArray();
        var alle = TrainingListe(takt).Select(x => x.Lernfenster).ToArray();
        return (Math.Max(alle.Min(), (int)(fest.Min() * 0.85)), Math.Min(alle.Max(), (int)(fest.Max() * 1.15)));
    }

    /// <summary>Ein Gedächtnis in der Nähe: immer ein anderes Lernfenster, manchmal auch andere Durchgänge und ein anderer Weitblick.</summary>
    private static BoersenQLernen GedaechtnisMischen(BoersenQLernen q, (int Von, int Bis) fenster, Random wuerfel)
    {
        double Faktor() => 0.7 + 0.7 * wuerfel.NextDouble();
        return new()
        {
            // In Fünferschritten: Feiner unterscheidet die Messung nicht, und jedes Gedächtnis wird eigens gelernt.
            Lernfenster = Math.Clamp((int)Math.Round(q.Lernfenster * Faktor() / 5) * 5, fenster.Von, fenster.Bis),
            Episoden = wuerfel.Next(2) == 0 ? q.Episoden : Math.Clamp((int)Math.Round(q.Episoden * Faktor() / 5) * 5, 20, 300),
            Weitblick = wuerfel.Next(2) == 0 ? q.Weitblick : Math.Clamp((int)Math.Round(q.Weitblick * Faktor()), 3, 150),
            NeuAlle = q.NeuAlle, Fein = q.Fein,
        };
    }

    /// <summary>
    /// Alles, was für ein Papier feststeht, bevor eine Stellschraube ins Spiel kommt. Die Tabellen
    /// werden beim ersten Gebrauch gelernt und dann aufgehoben.
    /// </summary>
    private sealed class TrainingGrundlage
    {
        public required BoersenStand S { get; init; }
        public required string Sym { get; init; }
        /// <summary>Für wen gerechnet wird – nur für den Fortschrittsbalken; null bei inneren Proben.</summary>
        public string? Nutzer { get; init; }
        /// <summary>Was wirklich gerechnet wurde, Schritt für Schritt: Name, Einstellungen, Durchläufe.</summary>
        public List<(string Was, int Varianten, int Laeufe)> Rechnung { get; } = [];
        public required double Start { get; init; }
        /// <summary>Das eingestellte Startguthaben, mit Grundstock. <c>Start</c> ist nur das Geld des Lerners.</summary>
        public double StartGanz { get; init; }
        /// <summary>„Grundstock halten“ als Anteil, 0 bis 0,9.</summary>
        public double Grundstock { get; init; }
        /// <summary>Der Einsatz je Stufe.</summary>
        public required double Einsatz { get; init; }
        public required BoersenTakt.Info Takt { get; init; }
        public required List<Kerze> Kerzen { get; init; }
        public required BoersenGrundlage Grund { get; init; }
        public required BoersenMeta Meta { get; init; }
        public required int Beginn { get; init; }
        public required int Grenze { get; init; }
        public required string? Hinweis { get; init; }

        /// <summary>
        /// Die Mitte des Prüfteils. Beide Hälften werden einzeln gerechnet und nebeneinander gezeigt; die
        /// Gewichtsrechnung sieht nur in die erste.
        /// </summary>
        public int PruefMitte => Grenze + (Kerzen.Count - Grenze) / 2;

        /// <summary>Läuft seit dem Beginn der Rechnung – daran misst das Nachschärfen, wie viel Zeit noch bleibt.</summary>
        /// <summary>„Seed-Runden“ des Nachschärfens und das Gebiet dazu.</summary>
        public (string Seed, string Gebiet) Seed { get; set; }
        /// <summary>Ob das Halten im Lernteil geschlagen wurde, nach wie vielen Runden, und wie viele es insgesamt waren.</summary>
        public (bool Erreicht, int Ab, int Runden) Plus { get; set; }
        /// <summary>Die Haltedauer aus dem ersten Suchschritt.</summary>
        public int Halten { get; set; }
        /// <summary>Kürzer als so viele Tage wird keine Haltedauer probiert (Live-Modus); 0 = alle.</summary>
        public double HaltenAb { get; set; }
        public System.Diagnostics.Stopwatch Uhr { get; } = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>Die Gewichtsrechnung – siehe <c>Gewichte</c>. Liegt hier, weil die Auswertung in einer
        /// anderen Methode sitzt.</summary>
        public (string Name, double Gewicht, double Klein, double Gross, int N)[] Gewichte { get; set; } = [];

        public required BoersenKursAnalyse.Ergebnis Analyse { get; init; }

        private BoersenKaufSatzSpeicher? _saetze;
        /// <summary>Wann ein Kaufsatz zutrifft. Seine Prozentzahl stammt nur aus dem Vorlauf und dem Lernteil.</summary>
        public BoersenKaufSatzSpeicher Saetze => _saetze ??= new(Kerzen, Grenze);

        private readonly ConcurrentDictionary<(int, int, int, long, long), Lazy<(int Ab, BoersenQModell Modell)[]>> _tabellen = new();

        /// <summary>Von wo aus nachgeschärft wurde und was es im Lernteil brachte (strenge Zahl, in Prozent).</summary>
        public List<(string Name, double Vorher, double Nachher, int Versuche)> Startpunkte { get; } = [];

        /// <summary>Merkt sich, welche Tabellen es gibt; <see cref="Aufraeumen"/> wirft alle späteren weg. Das
        /// Nachschärfen lernt Tausende, die danach niemand mehr braucht – behalten wären es viele Gigabyte.</summary>
        public HashSet<(int, int, int, long, long)> Tabellenstand() => [.. _tabellen.Keys];
        public void Aufraeumen(HashSet<(int, int, int, long, long)> behalten)
        {
            foreach (var k in _tabellen.Keys) if (!behalten.Contains(k)) _tabellen.TryRemove(k, out _);
        }
        private readonly ConcurrentDictionary<long, BoersenGrundlage> _raster = new();

        /// <summary>
        /// Das Lageraster zu einer Rasterweite. <c>Grund</c> ist das zur Weite 1, also das, mit dem
        /// die Gedächtnisse ausgesucht werden; weitere entstehen erst, wenn die Suche sie braucht.
        /// </summary>
        public BoersenGrundlage Raster(double weite) =>
            Math.Abs(weite - 1) < 0.001 ? Grund
                : _raster.GetOrAdd((long)Math.Round(weite * 1000), _ => BoersenQAgent.Grundlagen(Kerzen, weite, messBis: Grenze));

        /// <summary>
        /// Die Gewohnheitstabellen für ein Gedächtnis – gelernt mit dem Gebührenanteil, der zu
        /// <paramref name="einsatz"/> gehört.
        ///
        /// <para>Der Einsatz steht im Schlüssel, seit das Training auch die Höhe durchprobiert
        /// (25.12.2026): Was ein Handel kostet, hängt am Einsatz, und der Lerner richtet sein
        /// ganzes Verhalten danach. Bei 50 Euro je Stufe frisst eine feste Gebühr jeden kleinen
        /// Gewinn, bei 5000 Euro fällt sie kaum auf – derselbe Lerner müsste sich also ganz anders
        /// verhalten. Mit einem Schlüssel ohne Einsatz hätte die Suche über die Höhe lauter
        /// Tabellen benutzt, die für eine andere Höhe gelernt waren, und das Ergebnis wäre still
        /// falsch gewesen.</para>
        /// </summary>
        /// <param name="weite">
        /// Die Rasterweite. Sie steht aus demselben Grund im Schlüssel wie der Einsatz: Eine
        /// Tabelle, die mit anderen Lagegrenzen gelernt wurde, bedeutet etwas anderes – ihre Zeile
        /// 137 ist nicht dieselbe Marktlage. Ohne die Weite im Schlüssel benutzte die Suche
        /// Tabellen eines fremden Rasters, und das Ergebnis wäre still falsch.
        /// </param>
        public (int Ab, BoersenQModell Modell)[] Tabellen(BoersenQLernen q, double? einsatz = null, double weite = 1)
        {
            var e = einsatz ?? Einsatz;
            // Der Weitblick gehört aus demselben Grund in den Schlüssel wie Einsatz und Weite:
            // Eine Tabelle, die mit anderer Abzinsung gelernt wurde, ist eine andere Tabelle.
            return _tabellen.GetOrAdd((q.Lernfenster, q.Episoden, q.Weitblick, (long)Math.Round(e * 100),
                (long)Math.Round(weite * 1000)), _ => new(() =>
                BoersenQAgent.Mitschieben(Kerzen, Raster(weite), Beginn, Grenze, q, GebuehrAnteil(S, e),
                    BoersenQAgent.NeuAlle(q.NeuAlle, Grenze - Beginn, Takt.MaxLernen)))).Value;
        }
    }

    /// <summary>Ein Gedächtnis und was es auf dem Lernteil ergab.</summary>
    private readonly record struct TrainingErgebnis(
        string Name, int Lernfenster, int Episoden, bool Abgeleitet, TrainingLauf Lauf,
        int Weitblick = 0)
    {
        public BoersenQLernen Q => new()
        {
            Lernfenster = Lernfenster, Episoden = Episoden, NeuAlle = 20, Weitblick = Weitblick,
        };
    }

    /// <summary>Schritt 1: die Vorgaben des Nutzers prüfen und die Kurse holen.</summary>
    private async Task<TrainingGrundlage> TrainingLadenAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));

        var start = Pflicht(d["start"], "Startguthaben");
        if (start is < 100 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
        var gesamt = Pflicht(d["einsatz"], "Einsatz");
        if (gesamt < 4 || gesamt > start)
            throw new BoersenFehler("Der Einsatz muss mindestens 4 betragen und darf das Startguthaben nicht übersteigen");
        // Ab hier rechnet alles nur mit dem Geld des Lerners. Der Grundstock kommt erst im Ergebnis dazu.
        var grundstock = GrundstockLesen(d);
        var startGanz = start;
        start *= 1 - grundstock;
        gesamt *= 1 - grundstock;
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        // Takt aus Services/Boerse/BoersenTakt.cs – fest („1d“, „60m“) oder eigene Zahl („4h“, „3d“).
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        // Die Stufenzahl steht im selben Anfragekörper; hier wird sie nur gebraucht, um den
        // Betrag je Stufe auszurechnen. Dieselbe Klammer wie in StellungLesen.
        var stufenZahl = (int)Math.Clamp(
            Zahl(d["stufen"], "Stufenzahl", pflicht: false) ?? TrainingStufen, 1, 8);
        var einsatz = Math.Round(gesamt / stufenZahl, 2);
        if (einsatz < 1) throw new BoersenFehler("Der Einsatz ist zu klein – mindestens 4 je Training");

        var liste = TrainingListe(takt);
        var (kerzen, meta, beginn, grenze, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, liste.Max(k => k.Lernfenster));
        return new TrainingGrundlage
        {
            S = s, Sym = sym, Nutzer = nutzer, Start = start, StartGanz = startGanz, Grundstock = grundstock, Einsatz = einsatz, Takt = takt,
            Kerzen = kerzen, Meta = meta, Beginn = beginn, Grenze = grenze, Hinweis = hinweis,
            // Die Lagen hängen nur an den Kursen – einmal für alle Läufe ausrechnen.
            Grund = BoersenQAgent.Grundlagen(kerzen, messBis: grenze),
            // Was die Kurse selbst sagen (BoersenKursAnalyse.cs) – nur auf dem Lernteil: Sähe die
            // Analyse den Prüfteil mit, wäre dessen Zahl nichts mehr wert.
            Analyse = BoersenKursAnalyse.Rechnen(kerzen, beginn, grenze, takt,
                Gebuehr(s, einsatz) / Math.Max(1, einsatz), einsatz, s.Settings.FeeFixed, s.Settings.FeePct),
        };
    }

    // ───────── Die Notbremse wird mitgesucht ─────────
    //
    // Bis zum 25.12.2026 war die Notbremse das einzige, was das Training **nicht** gesucht hat: Der
    // Nutzer gab eine Prozentzahl vor, und die galt. Dabei ist gerade sie die Stelle, an der ein
    // guter Lauf verdorben wird – eine feste Grenze unter dem Einstand steht still, während der
    // Kurs läuft, und ein Gewinn kann vollständig zerrinnen, ohne dass sie je greift.
    //
    // Jetzt werden zwei Dinge durchprobiert:
    //   * **Woran** sie hängt – am Einstand (wie bisher) oder am Höchstkurs seit dem Einstieg
    //     (nachgezogen, sichert Verdientes).
    //   * **Wie weit** sie weg ist – aus der Vorgabe abgeleitet und aus dem, was die Kurse selbst
    //     sagen: die übliche Gegenbewegung nach dem Einstieg und ein Vielfaches der gewöhnlichen
    //     Bewegung je Takt. Eine Bremse, die enger sitzt als das normale Zappeln des Papiers,
    //     reißt beim Zappeln – deshalb müssen diese Zahlen aus den Kursen kommen und nicht geraten
    //     sein.
    //
    // Dazu kommt der Verkaufsanteil, weil er dieselbe Frage von der anderen Seite stellt.

    /// <summary>Eine Notbremse: woran sie hängt, wie weit sie weg ist, und woher die Zahl kommt.</summary>
    /// <summary>
    /// Die Gewinnmitnahme: Bei <paramref name="Prozent"/> über dem Einstand wird
    /// <paramref name="Anteil"/> Prozent des Bestands verkauft. 0 heißt: keine.
    /// </summary>
    private readonly record struct Mitnahme(double Prozent, double Anteil, string Woher)
    {
        public string Name => Prozent <= 0 ? "keine"
            : $"bei {Fmt(Prozent)} % Gewinn {Fmt(Anteil)} % verkaufen";
    }

    /// <summary>
    /// Welche Gewinnmitnahmen durchprobiert werden. Die Weiten kommen aus den Kursen: Ein Ziel,
    /// das weiter weg liegt als das, was dieses Papier in einer üblichen Haltedauer überhaupt
    /// zurücklegt, wird nie erreicht – und eines, das näher liegt als das gewöhnliche Zappeln,
    /// verkauft bei jedem Wackler. Dazu immer „keine“, denn eine Gewinnmitnahme deckelt den
    /// Gewinn: Sie hilft nur, wenn der Kurs danach wirklich zurückkommt.
    /// </summary>
    private static List<Mitnahme> MitnahmeVarianten(BoersenKursAnalyse.Ergebnis a)
    {
        var aus = new List<Mitnahme> { new(0, 0, "keine Gewinnmitnahme") };
        var s = a.SchwankungTakt > 0 ? a.SchwankungTakt : 1;
        // Sechs Weiten statt drei und drei Anteile statt zwei: Mit drei Stützstellen lag der
        // Rasterverlust bei 25 % (benchmarks/04-raster.py), mit sechs bei gut 4 %. Kostet nichts
        // an Lernzeit – die Gewinnmitnahme ändert die Gebühr nicht, es sind reine Durchläufe.
        foreach (var (mal, wort) in BoersenTief.Wahl<(double, string)[]>(
                 [(2.5, "2,5"), (4.0, "4"), (6.0, "6"), (9.0, "9"), (13.0, "13"), (19.0, "19")],
                 [(2.5, "2,5"), (3.2, "3,2"), (4.0, "4"), (5.0, "5"), (6.0, "6"), (7.5, "7,5"), (9.0, "9"), (11.0, "11"), (13.0, "13"), (19.0, "19")]))
            foreach (var anteil in BoersenTief.Wahl<double[]>([33, 50, 100], [25, 33, 50, 75, 100]))
                aus.Add(new(Math.Round(Math.Clamp(s * mal, 1, 200), 1), anteil,
                    $"{wort} × die übliche Bewegung je Takt"));
        return aus;
    }

    private readonly record struct Bremse(string Bezug, double Prozent, string Woher)
    {
        public bool Nachgezogen => Bezug == "hoch";
        public string Name => Prozent <= 0
            ? "keine Notbremse"
            : $"{Fmt(Prozent)} % unter dem {(Nachgezogen ? "Höchstkurs seit dem Einstieg" : "Einstand")}";
    }

    /// <summary>Ein durchgespielter Vorschlag: Gedächtnis, Bremse, Verkaufsanteil – und was dabei herauskam.</summary>
    private readonly record struct BremsZeile(
        string Gedaechtnis, BoersenQLernen Q, bool Abgeleitet, Bremse Bremse, double VerkaufAnteil,
        TrainingLauf Lauf, bool Vergleich);

    /// <summary>
    /// Die Weiten, die ausprobiert werden. Drei aus der Vorgabe des Nutzers, der Rest aus den
    /// gemessenen Kursen. Doppelte fallen weg (auf ein Zehntel Prozent gerundet verglichen), damit
    /// nicht dieselbe Zahl unter zwei Namen zweimal gerechnet wird.
    /// </summary>
    private static List<(double Prozent, string Woher)> BremsWeiten(double vorgabe, BoersenKursAnalyse.Ergebnis a)
    {
        var aus = new List<(double Prozent, string Woher)>();

        // ── Die Untergrenze: dreimal die übliche Bewegung je Takt ──
        // Eine Bremse, die enger sitzt als das gewöhnliche Zappeln des Papiers, ist keine Bremse,
        // sondern ein Reißwolf: Sie greift bei jeder normalen Schwankung, verkauft zum schlechten
        // Kurs und zahlt zweimal Gebühr, und der Kurs steht einen Takt später wieder da, wo er war.
        // Im Stundentakt sind das schnell hundert Auslösungen in einem Abschnitt.
        //
        // Das war ein echter Fehler: Vorher stand hier nur ein fester Boden von 1 Prozent. Bei
        // einem Papier, das 105 Prozent im Jahr schwankt, sind 1 Prozent auf Stundenkerzen weniger
        // als eine halbe gewöhnliche Bewegung. Deine eigene Eingabe bleibt davon unberührt – wenn
        // du 1 Prozent willst, bekommst du 1 Prozent –, aber das Programm leitet nichts Engeres
        // mehr ab, als es selbst für sinnvoll hält.
        var boden = Math.Max(1, Math.Round(a.SchwankungTakt * 3, 1));

        void Dazu(double pct, string woher, bool eigene = false)
        {
            if (!(pct > 0)) return;
            var p = Math.Round(Math.Clamp(pct, eigene ? 1 : boden, 90), 1);
            if (aus.Any(x => Math.Abs(x.Prozent - p) < 0.05)) return;
            aus.Add((p, woher));
        }
        Dazu(vorgabe, "deine Vorgabe", eigene: true);
        Dazu(vorgabe * 0.6, "enger als deine Vorgabe");
        Dazu(vorgabe * 1.6, "weiter als deine Vorgabe");
        Dazu(a.Dip75, "so tief geht es in 3 von 4 Fällen");
        Dazu(a.Dip90, "so tief geht es in 9 von 10 Fällen");
        Dazu(a.SchwankungTakt * 3, "3 × die übliche Bewegung je Takt");
        Dazu(a.SchwankungTakt * 6, "6 × die übliche Bewegung je Takt");
        if (BoersenTief.An)
        {
            Dazu(vorgabe * 0.4, "viel enger als deine Vorgabe");
            Dazu(vorgabe * 0.8, "etwas enger als deine Vorgabe");
            Dazu(vorgabe * 1.25, "etwas weiter als deine Vorgabe");
            Dazu(vorgabe * 2.2, "viel weiter als deine Vorgabe");
            Dazu(a.SchwankungTakt * 4.5, "4,5 × die übliche Bewegung je Takt");
            Dazu(a.SchwankungTakt * 9, "9 × die übliche Bewegung je Takt");
            Dazu(a.SchwankungTakt * 13, "13 × die übliche Bewegung je Takt");
        }
        return aus;
    }

    /// <summary>Alle Bremsen, die durchprobiert werden: jede Weite einmal fest und einmal nachgezogen.</summary>
    private static List<Bremse> BremsVarianten(double vorgabe, BoersenKursAnalyse.Ergebnis a) =>
        [.. BremsWeiten(vorgabe, a).SelectMany(w => new[]
        {
            new Bremse("einstand", w.Prozent, w.Woher),
            new Bremse("hoch", w.Prozent, w.Woher),
        })];

    /// <summary>
    /// Welche Verkaufsanteile mitgesucht werden. Der eingestellte ist immer dabei, dazu eine
    /// Leiter über den ganzen Bereich.
    ///
    /// <para>Hier standen bis zum 25.12.2026 <b>zwei</b> Werte, und das war nach
    /// <c>benchmarks/04-raster.py</c> das gröbste Gitter im ganzen Programm: Bei zwei
    /// Stützstellen geht rund ein Drittel des erreichbaren Gewinns daran verloren, dass das
    /// Gitter das Optimum nicht trifft. Jetzt sind es sechs.</para>
    ///
    /// <para>Der Anteil wirkt stärker, als er aussieht: Er entscheidet, ob eine Runde mit einem
    /// Schlag endet oder in Raten – und ob überhaupt. Bleibt ein Rest liegen, gilt die Runde
    /// trotzdem als beendet, der Lerner darf also wieder von vorn kaufen, ohne vorher ganz
    /// ausgestiegen zu sein.</para>
    /// </summary>
    private static double[] BremsAnteile(double eingestellt) =>
        [.. BoersenTief.Wahl<double[]>([eingestellt, 100, 80, 60, 40, 25], [eingestellt, 100, 90, 80, 70, 60, 50, 40, 33, 25])
            .Where(x => x is > 0 and <= 100)
            .Select(x => Math.Round(x, 1)).Distinct()];

    /// <summary>
    /// Schritt 2b: Über den besten Gedächtnissen jede Bremse und jeden Verkaufsanteil einmal über
    /// den Lernteil. Das ist billig, weil die Gewohnheitstabellen schon gelernt sind und hier nur
    /// wiederverwendet werden – gesucht wird also breit, ohne noch einmal zu lernen.
    ///
    /// <para>Dazu eine Zeile ganz ohne Bremse. Sie ist <b>nur zum Vergleich</b> und wird nie
    /// gewählt: Der Nutzer hat eine Verlustgrenze eingestellt, die ihm stillschweigend wegzunehmen
    /// wäre eine Anmaßung. Sie steht da, damit man sieht, was die Bremse gekostet oder gebracht
    /// hat – ohne diese Zahl weiß niemand, ob sie überhaupt etwas nützt.</para>
    /// </summary>
    private BremsZeile[] TrainingBremsen(TrainingGrundlage g, TrainingStellung e,
        TrainingErgebnis[] gedaechtnisse, int pause)
    {
        var besten = gedaechtnisse.Take(BremsGedaechtnisse).ToArray();
        var varianten = BremsVarianten(e.Verlust, g.Analyse);
        var anteile = BremsAnteile(e.VerkaufAnteil);

        var plan = new List<(TrainingErgebnis K, Bremse B, double Anteil, bool Vergleich)>();
        foreach (var k in besten)
        {
            foreach (var b in varianten)
                foreach (var anteil in anteile)
                    plan.Add((k, b, anteil, false));
            plan.Add((k, new Bremse("einstand", 0, "zum Vergleich"), e.VerkaufAnteil, true));
        }

        var zeilen = new BremsZeile[plan.Count];
        Parallel.For(0, plan.Count, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
        {
            var (k, b, anteil, vergleich) = plan[i];
            var lauf = TrainingSpielen(g.S, g.Kerzen, g.Beginn, g.Grenze, k.Q, g.Start, g.Einsatz,
                e.Stufen, b.Prozent, g.Meta.Type ?? "", g.Takt.MaxLernen, anteil, g.Grund, pause,
                g.Analyse.DipTakte, e.KaufFreude, g.Tabellen(k.Q), b.Bezug, e.Grundprofil, mindestHalten: g.Halten);
            zeilen[i] = new BremsZeile(k.Name, k.Q, k.Abgeleitet, b, anteil, lauf, vergleich);
        });
        // Das Beste zuerst, Vergleichszeilen bleiben hinten: Sie sind keine Vorschläge.
        return [.. zeilen.OrderBy(z => z.Vergleich)
            .ThenBy(z => e.Fern(TrainingStellung.Quote(z.Lauf.Kaeufe + z.Lauf.Verkaeufe, z.Lauf.Takte))).ThenByDescending(z => z.Lauf.Endwert)];
    }

    /// <summary>So viele der besten Gedächtnisse bekommen die volle Bremsensuche.</summary>
    private static int BremsGedaechtnisse => BoersenTief.Wahl(3, 6);

    // ───────── Stufenprofil und Einsatzhöhe ─────────
    //
    // Bis zum 25.12.2026 war beides gesetzt: vier gleich große Stufen in der Höhe, die der Nutzer
    // eingetippt hat. Beides sind aber Entscheidungen, die das Training genauso gut messen kann
    // wie das Gedächtnis – und die Höhe ist sogar die folgenreichste von allen, weil an ihr die
    // Gebühr hängt. Bei 50 Euro je Stufe frisst eine feste Gebühr jeden kleinen Gewinn.
    //
    // Deshalb wird hier **neu gelernt**: Jede Höhe bekommt ihre eigenen Gewohnheitstabellen. Das
    // ist der teure Teil des ganzen Trainings, und es ist genau der Teil, der sich nicht sparen
    // lässt, ohne dass die Zahlen still falsch werden.

    /// <summary>Die Vielfachen der eingegebenen Einsatzhöhe, die durchprobiert werden.</summary>
    // Verdoppelt am 25.12.2026. Der Rasterverlust – wie viel vom erreichbaren Gewinn danebengeht,
    // weil das Gitter das Optimum nicht trifft – lag bei fünf Stützstellen bei 7,7 % und liegt
    // bei neun bei 2,1 % (benchmarks/04-raster.py). Unter rund 7 % lohnt kein feineres Gitter
    // mehr, weil die Messung selbst nicht genauer ist.
    /// <summary>
    /// Nachgeschärft wird von zehn verschiedenen Ausgangspunkten aus statt nur vom Sieger (Wunsch vom 26.12.2026).
    /// </summary>
    private const int NachStarts = 10;

    /// <summary>So viele Runden wird weitergeschärft, sobald eine Einstellung das Halten schlägt, wenn die Seite nichts
    /// anderes sagt. 800 Runden waren im Prüfteil von 40 Aktien 4,3 Punkte schlechter als 40 (27.12.2026).</summary>
    private const int NachRunden = 40;
    /// <summary>Dasselbe im Tiefentraining, rund zwei bis drei Minuten.</summary>
    private const int NachRundenTief = 3000;

    /// <summary>So viele Runden wird höchstens nach einer Einstellung gesucht, die das Halten schlägt. Manche Papiere
    /// steigen im Lernteil so gleichmäßig, dass es keine gibt; ohne Grenze liefe die Rechnung dann ewig.</summary>
    private const int SuchRunden = 400;

    /// <summary>
    /// Die Regel „suchen, bis der Unterschied zum Halten im Plus ist, dann dort weiterschärfen“ (Wunsch vom 27.12.2026).
    /// Zählt die Runden und meldet sie dem Fortschrittsbalken. Ein alter Seed wie „4711-35“ bringt seine eigene
    /// Rundenzahl mit. Die Zeit spielt keine Rolle: Nur so ergibt derselbe Seed immer dasselbe.
    /// </summary>
    private sealed class Nachschaerfrunden(string? nutzer, int genau, int nach)
    {
        public int Runde { get; private set; }
        /// <summary>Nach so vielen Runden war das Plus erreicht; -1 = noch nicht.</summary>
        public int PlusAb { get; private set; } = -1;
        public bool ImPlus => PlusAb >= 0;
        public void PlusErreicht() => PlusAb = Runde;
        private int Bis => genau > 0 ? genau : ImPlus ? PlusAb + nach : Math.Max(SuchRunden, nach);

        /// <summary>Runde 1 legt 2 Punkte in den Bereich, Runde 2 deren 4, dann 8 und ab da immer 16.</summary>
        public int Punkte => 1 << Math.Min(Runde, 4);

        /// <summary>Beginnt die nächste Runde; false, wenn alle durch sind.</summary>
        public bool Weiter()
        {
            BoersenFortschritt.Teil(nutzer, (double)Runde / Bis, ImPlus
                ? $"Besser als Halten, weiter nachschärfen, Runde {Math.Min(Runde - PlusAb + 1, Bis - PlusAb)} von {Bis - PlusAb}"
                : $"Suche, bis das Halten geschlagen ist, Runde {Math.Min(Runde + 1, Bis)} von höchstens {Bis}");
            // „Zum Ende kommen“. Mindestens eine Runde muss sein, denn ein Seed mit 0 Runden hieße „bis zum Schluss“.
            if (Runde >= Bis || Runde > 0 && BoersenFortschritt.SollEnden(nutzer)) return false;
            Runde++;
            return true;
        }

        /// <summary>Wo der i-te Punkt im Bereich 0 bis 1 liegt: jeder in seinem Abschnitt, die Stelle darin würfelt der Seed.</summary>
        public double Stelle(int i, Random wuerfel) => (i + wuerfel.NextDouble()) / Punkte;
    }

    /// <summary>
    /// Lange Läufe rechnen Millionen Einstellungen. Ab <paramref name="hoechstens"/> bleibt nur die bessere Hälfte
    /// im Speicher; die Auswahl sieht ohnehin nur die Spitze an.
    /// </summary>
    private static void Ausduennen<T>(List<T> liste, int hoechstens, Func<T, bool> reiss, Func<T, double> fern, Func<T, double> wert)
    {
        if (liste.Count <= hoechstens) return;
        var bleibt = liste.OrderBy(reiss).ThenBy(fern).ThenByDescending(wert).Take(hoechstens / 2).ToArray();
        liste.Clear();
        liste.AddRange(bleibt);
    }

    /// <remarks>Seit dem 26.12.2026 nur noch 1: Eingesetzt wird immer genau der eingestellte Betrag. In Prozent
    /// ändert die Höhe nichts (Hinweis des Nutzers), nur eine feste Gebühr wiegt bei kleinem Einsatz schwerer.
    /// Vorher wuchs bei Höhen über 1 auch das Startguthaben mit und wich im Bericht vom eingestellten ab.</remarks>
    private static readonly double[] HoehenFaktoren = [1];

    /// <summary>
    /// Wie weit die Lageklassen gezogen werden (1 = ungefähr gleich volle Klassen). Kleiner heißt
    /// feiner: mehr verschiedene Lagen, aber je Lage weniger Erfahrung. Größer heißt gröber: Der
    /// Lerner sieht weniger Unterschiede, dafür jeden öfter. Welches von beidem besser ist, hängt
    /// an der Länge des Lernteils und ist deshalb nichts, was man vorher wissen kann.
    /// </summary>
    // Mit drei Stützstellen das gröbste Gitter überhaupt: 25,3 % Rasterverlust. Mit sieben sind
    // es 4 % (benchmarks/04-raster.py). Jede Weite kostet eigenes Neulernen – das ist der Preis,
    // und er ist bewusst bezahlt.
    private static double[] RasterWeiten => BoersenTief.Wahl<double[]>([0.5, 0.65, 0.8, 1, 1.25, 1.55, 1.9], [0.5, 0.65, 0.8, 0.9, 1, 1.1, 1.25, 1.55, 1.9]);

    /// <summary>Dasselbe feiner, nur für ein einzelnes Papier. Dafür wurde frei, was die Einsatzhöhe an Rechenzeit
    /// kostete (26.12.2026); im Korb bräuchte jede Weite je Papier eigene Tabellen.</summary>
    private static double[] RasterWeitenFein => BoersenTief.Wahl<double[]>(
        [0.5, 0.57, 0.65, 0.72, 0.8, 0.9, 1, 1.12, 1.25, 1.4, 1.55, 1.7, 1.9],
        [0.4, 0.45, 0.5, 0.57, 0.65, 0.72, 0.8, 0.9, 1, 1.12, 1.25, 1.4, 1.55, 1.7, 1.9, 2.2, 2.5]);

    /// <summary>
    /// Wie viele Stufen das Geld bekommt. Bis zum 25.12.2026 waren es immer vier – eine Zahl, die
    /// nie jemand entschieden hat. Weniger, größere Stufen sparen Gebühr; mehr, kleinere steigen
    /// behutsamer ein. Der Gesamteinsatz bleibt gleich, nur seine Aufteilung ändert sich.
    /// </summary>
    // Vier Stützstellen bedeuteten 13 % Rasterverlust. Mit sieben sind es 3,5 %. Die 1 ist dabei
    // kein Füllwert: Sie heißt „alles auf einmal hinein“, und das ist eine ernstzunehmende Regel –
    // sie zahlt die Gebühr genau einmal.
    private static int[] StufenZahlen => [1, 2, 3, 4, 5, 6, 7, 8];

    /// <summary>So viele der besten Bremszeilen bekommen die Profil- und Höhensuche.</summary>
    private static int ProfilZeilen => BoersenTief.Wahl(9, 18);

    /// <summary>Ein durchgespieltes Paket aus Gedächtnis, Bremse, Verkaufsanteil, Stufenprofil und Höhe.</summary>
    private readonly record struct StufenZeile(
        string Gedaechtnis, BoersenQLernen Q, Bremse Bremse, double VerkaufAnteil,
        string Profil, string ProfilName, double Einsatz, double Faktor, TrainingLauf Lauf, bool Fein,
        double Weite, int Stufen, Mitnahme Mitnahme, int Pause, double KaufFreude, int Halten,
        double SturmFaktor, bool SturmRaus, string SturmName,
        // Der Ertrag über die zweite Hälfte des Lernteils allein – die Gegenprobe (BoersenWahl).
        /// <summary>Der mittlere der drei Drittel-Erträge – die Zahl, nach der ausgewählt wird.</summary>
        double Hinten = 0,
        /// <summary>Alle drei Drittel einzeln, damit die Streuung sichtbar wird.</summary>
        double[]? Drittel = null,
        /// <summary>Vorsprung vor dem Halten, streng: der kleinere aus ganzem Lernteil und mittlerem Drittel.</summary>
        double Vorsprung = 0,
        /// <summary>Kaufsatz neben dem Lerner (BoersenKaufSatz); leer = keiner.</summary>
        string KaufSatz = "");

    /// <summary>
    /// Schritt 2c: über den besten Bremszeilen jedes Stufenprofil in jeder Höhe. Danach eine
    /// <b>Feinsuche um den Scheitelpunkt</b>: Rund um das beste Paket werden Höhe und Bremsweite
    /// noch einmal enger abgetastet (±15 % und ±30 %), denn ein grobes Raster trifft das Optimum
    /// fast nie genau – es trifft nur die Gegend.
    ///
    /// <para>Die Höhe selbst steht fest, siehe HoehenFaktoren.</para>
    /// </summary>
    private StufenZeile[] TrainingStufenSuche(TrainingGrundlage g, TrainingStellung e,
        BremsZeile[] bremsen, int pause)
    {
        var echte = bremsen.Where(z => !z.Vergleich).ToArray();
        if (echte.Length == 0) return [];
        // Zuerst von jedem Gedächtnis die beste Bremse, dann der Rest: Sonst füllte ein einziges Gedächtnis mit
        // lauter ähnlichen Bremsen alle Plätze, und die anderen kämen nie ins große Raster.
        var basis = echte.DistinctBy(z => (z.Q.Lernfenster, z.Q.Episoden, z.Q.Weitblick)).Concat(echte)
            .Distinct().Take(ProfilZeilen).ToArray();
        // Der Weitblick gehört dazu. Ohne ihn griff die Suche nach einem anderen Gedächtnis als dem des Siegers.
        // Ein nachgeschärftes Gedächtnis steht in keiner Liste und bringt sich selbst mit.
        BremsZeile Zu(StufenZeile z) => (basis.FirstOrDefault(b => GleichesGedaechtnis(b.Q, z.Q)) is { Gedaechtnis: not null } b ? b
            : new BremsZeile(z.Gedaechtnis, z.Q, false, z.Bremse, z.VerkaufAnteil, default, false)) with { VerkaufAnteil = z.VerkaufAnteil };
        // Die eingestellte Bremse muss mit in die Stufensuche, auch wenn sie es nicht unter die
        // besten drei geschafft hat: Sonst kann die Sparsamkeitsregel sie gar nicht mehr wählen,
        // und das Training empfähle in jedem Fall eine Abweichung – obwohl die eingestellte
        // vielleicht innerhalb der Rauschmarge gleich gut war.
        var vorgabe = echte.FirstOrDefault(z => !z.Bremse.Nachgezogen
            && Math.Abs(z.Bremse.Prozent - e.Verlust) < 0.05
            && Math.Abs(z.VerkaufAnteil - e.VerkaufAnteil) < 0.5);
        if (vorgabe.Gedaechtnis is not null && !basis.Contains(vorgabe)) basis = [.. basis, vorgabe];

        // Der Einsatz je Stufe hängt an der Stufenzahl: Dasselbe Geld auf zwei Stufen heißt doppelt
        // so große Stufen. Sonst verglichen wir nicht Aufteilungen, sondern Beträge.
        // ── Die Kauffreude kreuz und quer, nicht nur um den Sieger herum ──
        //
        // Sie stand bisher im Umfeld: erst den Sieger suchen, dann an ihm die Kauffreuden
        // durchprobieren. Das findet nur, was zu einer bereits gewählten Einstellung passt – und
        // die Kauffreude ändert, WANN überhaupt gekauft wird, also auch, welche Notbremse und
        // welche Einsatzhöhe sinnvoll sind. Jetzt läuft das ganze Grobraster einmal je
        // Kauffreude.
        //
        // Das kostet Laufzeit, aber kein zusätzliches LERNEN: Die Kauffreude ändert die Gebühr
        // nicht, also auch nicht die Q-Tabellen – sie werden wiederverwendet. Es sind reine
        // Durchläufe, und davon siebenmal so viele.
        // ABGESCHMÜCKT am 25.12.2026: Die Kauffreude wird NICHT mehr zusätzlich mit allen 19
        // Gewinnmitnahmen gekreuzt. Beides sind reine Durchläufe, aber zusammen sind es 7 × 19 =
        // 133 Varianten je gelernter Tabelle, und sie haben wenig miteinander zu tun: Die
        // Kauffreude entscheidet, ob überhaupt EINGESTIEGEN wird, die Gewinnmitnahme, wann
        // AUSGESTIEGEN wird. Jetzt läuft die Kauffreude über alles, womit sie wirklich
        // zusammenhängt – Gedächtnis, Notbremse, Stufenprofil, Einsatzhöhe, Rasterweite –, und
        // die Gewinnmitnahmen laufen einmal bei der eingestellten Kauffreude. Aus 7 × 19 werden
        // 7 + 19 = 26: rund fünfmal weniger Durchläufe bei gleicher Abdeckung jeder einzelnen
        // Stellschraube.
        StufenZeile Sieger(IReadOnlyList<StufenZeile> aus) =>
            BoersenWahl.WaehlenOhneReisswolf(aus, z => Streng(z, g), z => Abw(z, e), Reiss);
        // Schlägt das Halten im ganzen Lernteil und in mindestens zwei seiner drei Drittel.
        static bool Plus(StufenZeile z) => z.Vorsprung > 0 && !Reiss(z);

        var grobAlle = new List<StufenZeile>(GrobRaster(g, e, pause, basis, alleMitnahmen: true));
        foreach (var kfg in e.Freuden(KaufFreuden).Where(x => Math.Abs(x - e.KaufFreude) > 0.5))
            grobAlle.AddRange(GrobRaster(g, e with { KaufFreude = kfg }, pause, basis, alleMitnahmen: false));
        var grob = grobAlle.ToArray();

        StufenZeile[] GrobRaster(TrainingGrundlage g, TrainingStellung e, int pause, BremsZeile[] basis,
            bool alleMitnahmen)
            => StufenLaeufe(g, e, pause, [.. from b in basis
            from pr in e.Profile
            from f in HoehenFaktoren
            // Die Weiten sind VIELFACHE der eingestellten, nicht absolute Zahlen: Trägt jemand
            // 0,24 ein, tastet die Suche um 0,24 herum ab und nicht um 1 herum. Bei der Vorgabe 1
            // kommt dasselbe heraus wie vorher.
            from w in RasterWeitenFein
            // Die Gewinnmitnahme kostet hier wenig: Sie ändert nichts an der Gebühr, also auch
            // nichts an den gelernten Tabellen – es ist nur ein weiterer Durchlauf, kein Lernen.
            from mn in (alleMitnahmen ? MitnahmeVarianten(g.Analyse) : [MitnahmeVarianten(g.Analyse)[0]])
            select (b, pr.Id, pr.Name, g.Einsatz * f, f, b.Bremse, false,
                Math.Round(Math.Clamp(w * (e.RasterWeite > 0 ? e.RasterWeite : 1), 0.1, 6), 3),
                e.Stufen, mn)], g.Halten);

        // ── Feinsuche: oben am Scheitelpunkt enger abtasten ──
        var spitze = Sieger(e.Nah(grob, QuoteVon));
        var feinPlan = new List<(BremsZeile B, string Id, string Name, double Einsatz, double Faktor, Bremse Br,
            bool Fein, double Weite, int Stufen, Mitnahme Mn)>();
        var basisZeile = Zu(spitze);
        var profil = BoersenStufen.ProfilOder(spitze.Profil);
        foreach (var bf in new[] { 0.7, 0.85, 1.15, 1.3 })
        {
            var bremsWeite = Math.Round(Math.Clamp(spitze.Bremse.Prozent * bf, 1, 90), 1);
            feinPlan.Add((basisZeile, profil.Id, profil.Name, spitze.Einsatz, spitze.Faktor,
                spitze.Bremse with { Prozent = bremsWeite, Woher = "Feinsuche um den besten Wert" }, true,
                spitze.Weite, spitze.Stufen, spitze.Mitnahme));
        }
        // Und das Lageraster: enger und weiter um die beste Weite. Das ist der teuerste Teil der
        // Feinsuche, weil jede Weite ein eigenes Raster und damit eigene Tabellen braucht.
        foreach (var rf in new[] { 0.8, 1.25 })
            feinPlan.Add((basisZeile, profil.Id, profil.Name, spitze.Einsatz, spitze.Faktor,
                spitze.Bremse, true, Math.Round(spitze.Weite * rf, 3), spitze.Stufen, spitze.Mitnahme));
        // ── Und die Stufenzahl ──
        // Sie steht hier und nicht im groben Raster, weil sie dort alles vervierfacht hätte: Jede
        // Stufenzahl ändert den Einsatz je Stufe und damit die Gebühr, also muss für jede neu
        // gelernt werden. Am Scheitelpunkt gesucht kostet sie drei Läufe statt tausend. Der
        // Gesamteinsatz bleibt gleich – zwei Stufen heißen doppelt so große Stufen.
        var ohneZahl = feinPlan.Count;
        foreach (var (st, pr, bf) in e.StufenKreuz(spitze.Stufen))
            feinPlan.Add((basisZeile, pr.Id, pr.Name,
                spitze.Einsatz * spitze.Stufen / (double)st, spitze.Faktor,
                bf == 1 ? spitze.Bremse : spitze.Bremse with { Prozent = Math.Round(Math.Clamp(spitze.Bremse.Prozent * bf, 1, 90), 1), Woher = "Suche nach der Stufenzahl" },
                true, spitze.Weite, st, spitze.Mitnahme));
        // Mit der Kauffreude des Siegers, sonst träte er hier gegen Einstellungen an, denen sie fehlt.
        var ohneKurs = feinPlan.Count;
        foreach (var (st, pr) in e.KursKreuz())
            feinPlan.Add((basisZeile, pr.Id, pr.Name, spitze.Einsatz * spitze.Stufen / (double)st, spitze.Faktor,
                spitze.Bremse, true, spitze.Weite, st, spitze.Mitnahme));
        var fein = StufenLaeufe(g, e with { KaufFreude = spitze.KaufFreude }, pause, feinPlan, g.Halten);

        // ── Pause und Kauffreude ──
        // Beide wurden bisher nur von der Automatik durchprobiert; wer von Hand trainiert, bekam
        // einfach, was er eingetippt hatte. Sie kosten nichts: Keine der beiden ändert die
        // Gebühr, also auch nicht die gelernten Tabellen – es sind reine Durchläufe.
        var spitze2 = Sieger(e.Nah([.. grob, .. fein], QuoteVon));
        // Gewinnmitnahme und Kauffreude zusammen: Im großen Raster läuft jede nur mit der Vorgabe der anderen.
        // Wer früher verkauft, muss aber auch wieder einsteigen wollen – das zeigt sich erst gemeinsam.
        var mitKreuz = new List<StufenZeile>();
        var zeile2 = Zu(spitze2);
        foreach (var kf in e.Freuden(KaufFreuden))
            mitKreuz.AddRange(StufenLaeufe(g, e with { KaufFreude = kf }, pause, [.. MitnahmeVarianten(g.Analyse)
                .Where(mn => mn != spitze2.Mitnahme || Math.Abs(kf - spitze2.KaufFreude) > 0.5)
                .Select(mn => (zeile2, spitze2.Profil, spitze2.ProfilName, spitze2.Einsatz, spitze2.Faktor,
                    spitze2.Bremse, true, spitze2.Weite, spitze2.Stufen, mn))], g.Halten));
        spitze2 = Sieger(e.Nah([.. grob, .. fein, .. mitKreuz], QuoteVon));

        // ── Wie viel er beim Verkaufen abgibt, und ob das am Kurs hängt ──
        var verkauf = StufenLaeufe(g, e with { KaufFreude = spitze2.KaufFreude }, pause, [.. e.VerkaufKreuz()
            .Where(x => x.Staerke != 0 || Math.Abs(x.Anteil - spitze2.VerkaufAnteil) > 0.5)
            .Select(x => (Zu(spitze2) with { VerkaufAnteil = x.Anteil }, BoersenStufen.MitVerkauf(spitze2.Profil, x.Staerke).Id, spitze2.ProfilName,
                spitze2.Einsatz, spitze2.Faktor, spitze2.Bremse, true, spitze2.Weite, spitze2.Stufen, spitze2.Mitnahme))], g.Halten);
        mitKreuz.AddRange(verkauf);
        spitze2 = Sieger(e.Nah([.. grob, .. fein, .. mitKreuz], QuoteVon));

        // ── Pause, Sturmwarnung und Haltedauer: immer in jeder Kombination ──
        // Einzeln probiert konnte am Ende nur eine von ihnen gewinnen, nie zwei zusammen. Im Kauftraining an der
        // besten Einstellung, im Tiefentraining (und mit gewünschter Handelsquote) an den drei besten und
        // mit jeder Kauffreude. Es kostet kein Neulernen, das sind reine Durchläufe.
        // ── Die Mindesthaltedauer ──
        // Die direkteste Bremse gegen zu häufigen Handel: Der Lerner darf verkaufen wollen, aber
        // nicht sofort wieder. Sie kostet kein Neulernen und steht deshalb in der Feinsuche.
        // Die Werte kommen aus dem Takt, nicht aus dem Bauch: nichts, ein Tag, drei Tage, zwei
        // Wochen – gerechnet in Takten. Im Stundentakt sind das 0, 7, 21 und 70 Takte.
        // ── Die Sturmwarnung ──
        // Sie kostet kein Neulernen: Der Lerner lernt weiter AUCH aus den Krisen – er handelt in
        // ihnen nur nicht mehr. Das ist der wichtige Unterschied zum Herausschneiden der Krisen
        // aus den Kursen: Dann wüsste er gar nicht, was eine Krise ist, und der Prüfteil prüfte
        // nichts mehr, weil auch aus ihm die schweren Stellen verschwunden wären.
        var umfeld = new List<StufenZeile>();
        int freudenZahl = 0, satzZahl = 0;
        // Die inneren Proben der Automatik lassen sie weg: Das Abschlusstraining sucht sie ohnehin.
        var saetze = e.KaufSaetze && e.Voll ? BoersenKaufSatz.Alle : [];
        var breit = BoersenTief.An || e.QuoteAktiv;
        {
            if (BoersenTief.An) BoersenFortschritt.Schritt(g.Nutzer, "Pause, Sturmwarnung, Haltedauer und Kauffreude in jeder Kombination");
            var spitzen = !breit ? [spitze2] : grob.Concat(fein).Concat(mitKreuz).OrderBy(z => e.Fern(QuoteVon(z))).ThenByDescending(z => Streng(z, g))
                .DistinctBy(z => (z.Q.Lernfenster, z.Q.Episoden, z.Q.Weitblick, z.Bremse.Bezug, z.Bremse.Prozent, z.Profil, z.Faktor, z.Weite, z.Stufen))
                .Take(2).Prepend(spitze2).ToArray();
            var kreuz = (from z in spitzen
                         from p in Pausen(g)
                         from sw in SturmVarianten
                         from hl in HaltePlan(g)
                         from kf in breit ? e.Freuden(KaufFreuden) : [z.KaufFreude]
                         where p != z.Pause || sw.Faktor > 0 || hl != z.Halten || Math.Abs(kf - z.KaufFreude) > 0.5
                         select (z, p, sw, hl, kf)).ToArray();
            var teile = new StufenZeile[kreuz.Length][];
            Parallel.For(0, kreuz.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            {
                var (z, p, sw, hl, kf) = kreuz[i];
                var b = Zu(z);
                teile[i] = StufenLaeufe(g, e with { KaufFreude = kf }, p, [(b, z.Profil, z.ProfilName, z.Einsatz, z.Faktor,
                    z.Bremse, true, z.Weite, z.Stufen, z.Mitnahme)], hl, sw);
            });
            umfeld.AddRange(teile.SelectMany(x => x));
            // Die feine Kauffreude an mehreren Stellen: an den besten Einstellungen, die sich in etwas anderem als der Kauffreude unterscheiden
            if (!e.FreudeFest)
            {
                var stellen = grob.Concat(fein).Concat(mitKreuz).Concat(umfeld).Where(z => !Reiss(z)).OrderBy(z => e.Fern(QuoteVon(z))).ThenByDescending(z => Streng(z, g))
                    .DistinctBy(z => (z.Q.Lernfenster, z.Q.Episoden, z.Q.Weitblick, z.Bremse.Bezug, z.Bremse.Prozent, z.Profil, z.Weite, z.Stufen, z.Halten, z.Pause, z.SturmFaktor, z.Mitnahme))
                    .Take(FreudenStellen).ToArray();
                var plan = (from z in stellen from kf in KaufFreudenFein where Math.Abs(kf - z.KaufFreude) > 0.005 select (z, kf)).ToArray();
                var freudig = new StufenZeile[plan.Length];
                Parallel.For(0, plan.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
                {
                    var (z, kf) = plan[i];
                    freudig[i] = StufenLaeufe(g, e with { KaufFreude = kf }, z.Pause, [(Zu(z), z.Profil, z.ProfilName, z.Einsatz, z.Faktor,
                        z.Bremse, true, z.Weite, z.Stufen, z.Mitnahme)], z.Halten, (z.SturmFaktor, z.SturmRaus, z.SturmName))[0];
                });
                umfeld.AddRange(freudig);
                freudenZahl = freudig.Length;
            }
            // Kaufsätze neben dem Lerner, an mehreren verschiedenen Einstellungen und mit mehreren Kauffreuden
            if (saetze.Length > 0)
            {
                var stellen = grob.Concat(fein).Concat(mitKreuz).Concat(umfeld).Where(z => !Reiss(z)).OrderBy(z => e.Fern(QuoteVon(z))).ThenByDescending(z => Streng(z, g))
                    .DistinctBy(z => (z.Q.Lernfenster, z.Q.Episoden, z.Q.Weitblick, z.Bremse.Bezug, z.Bremse.Prozent, z.Profil, z.Weite, z.Stufen, z.Halten, z.Pause, z.SturmFaktor, z.Mitnahme))
                    .Take(FreudenStellen).ToArray();
                var plan = (from z in stellen from sa in saetze from kf in e.FreudeFest ? [z.KaufFreude] : new[] { z.KaufFreude, 0, 15, 50 }.Distinct() select (z, sa, kf)).ToArray();
                var mitSatz = new StufenZeile[plan.Length];
                Parallel.For(0, plan.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
                {
                    var (z, sa, kf) = plan[i];
                    mitSatz[i] = StufenLaeufe(g, e with { KaufFreude = kf, KaufSatz = sa }, z.Pause, [(Zu(z), z.Profil, z.ProfilName, z.Einsatz, z.Faktor,
                        z.Bremse, true, z.Weite, z.Stufen, z.Mitnahme)], z.Halten, (z.SturmFaktor, z.SturmRaus, z.SturmName))[0];
                });
                umfeld.AddRange(mitSatz);
                satzZahl = mitSatz.Length;
            }
            if (BoersenTief.An) BoersenFortschritt.Schritt(g.Nutzer, "Nachschärfen");
        }
        // Die Kauffreude steht nicht mehr hier: Sie läuft jetzt im Grobraster kreuz und quer mit
        // allem anderen durch, und ein zweites Abtasten am Sieger brächte nichts mehr.
        // ── Verdichten, bis das Zeitbudget aufgebraucht ist ──
        //
        // Die Suche hört nicht auf, weil ihre Liste zu Ende ist, sondern weil die Zeit um ist.
        // Was übrig bleibt, geht in ein immer FEINERES Gitter über den GANZEN Bereich.
        //
        // Hier stand zuerst das Gegenteil: ein Fenster, das sich um die bisherige Spitze immer
        // enger zusammenzieht. Das klang vernünftig und war falsch. Nachgemessen
        // (benchmarks/05-nachschaerfen.py) bleibt das enge Fenster bei 3,22 von 4,00 stehen,
        // ganz gleich wie viele Runden es bekommt, während dasselbe Rechenbudget breit verteilt
        // auf 3,50 kommt. Der Grund: Das enge Fenster glaubt seinem ersten Treffer. War der nur
        // Rauschen, sucht es den Rest der Zeit an der falschen Stelle weiter und kommt dort nie
        // wieder weg. Ein dichteres Gitter über den ganzen Bereich kann das korrigieren.
        //
        // Das ist kein Widerspruch zu benchmarks/02 und 03, wo mehr Rechnen den Prüfteil
        // verschlechtert hat. Dort waren die Kandidaten voneinander unabhängige Strategien –
        // mehr Würfe heißen dort nur mehr Gelegenheiten, Rauschen für Können zu halten. Hier
        // sind es Stützstellen auf einer stetigen Kurve: Zwischen zwei guten Werten liegt wieder
        // ein guter, und das Verdichten findet ihn, statt neu zu würfeln.
        var nach = new List<StufenZeile>();
        var scharf = 0;
        // Die inneren Proben der Automatik schärfen nicht nach: Sie rufen diese Suche rund hundertmal auf.
        // Verdichtet wird nur die abschließende Suche.
        if (e.Voll)
        {
            static object Schluessel(StufenZeile z) => (z.Q.Lernfenster, z.Q.Episoden, z.Q.Weitblick,
                (z.Bremse.Bezug, z.Bremse.Prozent, z.VerkaufAnteil, z.Profil, z.Weite, z.Stufen),
                (z.Mitnahme.Prozent, z.Mitnahme.Anteil, z.Pause, z.KaufFreude, z.Halten, z.SturmFaktor, z.SturmRaus), z.KaufSatz);
            StufenZeile[] bisher = [.. grob, .. fein, .. mitKreuz, .. umfeld];
            var bekannt = bisher.Select(Schluessel).ToHashSet();
            var passend = e.Nah(bisher, QuoteVon);
            var sauber = passend.Where(z => !Reiss(z)).ToArray();
            List<(StufenZeile Zeile, string Name)> Starts(StufenZeile[] aus, int anzahl) => BoersenWahl.Startpunkte(aus,
                BoersenWahl.WaehlenOhneReisswolf(aus, z => Streng(z, g), z => Abw(z, e), Reiss), anzahl, z => Streng(z, g),
                [z => "Gedächtnis: " + z.Gedaechtnis, z => z.Stufen == 1 ? "1 Stufe" : $"{z.Stufen} Stufen", z => "Verteilung: " + z.ProfilName,
                    z => $"Kauffreude {Fmt(z.KaufFreude, 0)}", z => z.Bremse.Nachgezogen ? "Notbremse am Höchstkurs" : "Notbremse am Einstand",
                    z => z.Mitnahme.Prozent > 0 ? "mit Gewinnmitnahme" : "ohne Gewinnmitnahme"]);
            // Die Hälfte sucht überall, die andere bleibt im Gebiet des Seeds. So deckt jeder Seed etwas anderes ab.
            var gut = sauber.Length > 0 ? sauber : passend;
            var gebiet = SeedGebiet.Zu(e.Seed, gut.Select(z => z.Bremse.Prozent), e.Zahlen(StufenZahlen).Length > 1);
            bool Drin(StufenZeile z) => gebiet.Drin(z.Bremse.Prozent, z.Weite, z.Stufen);
            var zeit = new Nachschaerfrunden(g.Nutzer, e.Runden, e.Nach);
            if (gut.Any(Plus)) zeit.PlusErreicht();
            List<(StufenZeile Zeile, string Name)> starts = [];
            List<StufenZeile>[] gruppen = [];
            int[] versuche = [];
            var frei = 0;
            Beginnen([.. gut.Where(z => zeit.ImPlus ? Plus(z) : true)], [.. gut]);

            // Legt die Ausgangspunkte fest: am Anfang und noch einmal, sobald das Halten geschlagen ist.
            // Schlagen nur wenige das Halten, füllen die besten übrigen auf: Es sollen immer zehn sein.
            void Beginnen(StufenZeile[] aus, StufenZeile[] rest)
            {
                Startpunkte();
                var drin = BoersenWahl.Auffuellen(NachStarts / 2, Starts, aus.Where(Drin).ToArray(), rest.Where(Drin).ToArray());
                starts = BoersenWahl.Auffuellen(NachStarts - drin.Count, Starts, aus, rest);
                frei = starts.Count;
                starts.AddRange(drin.Select(x => (x.Zeile, "Gebiet des Seeds: " + x.Name)));
                gruppen = [.. starts.Select(x => new List<StufenZeile> { x.Zeile })];
                versuche = new int[starts.Count];
            }
            void Startpunkte()
            {
                for (var k = 0; k < starts.Count; k++)
                    if (versuche[k] > 0) g.Startpunkte.Add((starts[k].Name, Streng(starts[k].Zeile, g), Streng(Bester(gruppen[k]), g), versuche[k]));
            }
            // Ist das Halten geschlagen, wird nur noch von Einstellungen aus weitergesucht, die das auch schaffen.
            StufenZeile Bester(List<StufenZeile> gruppe) => Sieger(e.Nah(gruppe, QuoteVon) is var nah && zeit.ImPlus
                && nah.Where(Plus).ToArray() is { Length: > 0 } plus ? plus : nah);

            var freuden = e.Freuden(KaufFreudenFein);
            var zahlen = e.Zahlen(StufenZahlen);
            double[] verkaeufe = [0, .. e.Verkaufsstaerken];
            double[] kurse = [e.Kurs ?? 0, .. e.Kursstaerken];
            double[] anteile = e.VerkaufSuchen ? [.. e.VerkaufKreuz().Select(x => x.Anteil).Distinct()] : BremsAnteile(e.VerkaufAnteil);
            var mitnahmen = MitnahmeVarianten(g.Analyse).ToArray();
            var pausen = Pausen(g);
            var halteplan = HaltePlan(g);
            var stand = g.Tabellenstand();
            // Derselbe Seed würfelt zweimal dasselbe.
            var wuerfel = new Random(e.Seed);
            T Eins<T>(T[] liste) => liste[wuerfel.Next(liste.Length)];

            var fenster = GedaechtnisSpanne(g.Analyse, g.Takt, e.Charakter);
            // Die Nummern sind fest, was nicht mitspielt, fehlt in der Liste.
            int[] schrauben = [.. Enumerable.Range(0, 13), .. BoersenVersuch.Gedaechtnis > 0 ? new[] { 13 } : [], .. saetze.Length > 0 ? new[] { 14 } : []];
            string[] satzWahl = ["", "", .. saetze];
            // Mehrere Stellschrauben auf einmal verstellen, zwei bis vier, jedes Mal andere.
            StufenZeile Mischen(StufenZeile z)
            {
                foreach (var was in schrauben.OrderBy(_ => wuerfel.Next()).Take(wuerfel.Next(2, 5)).ToArray())
                    z = was switch
                    {
                        0 => z with { Bremse = z.Bremse with { Prozent = Math.Round(Math.Clamp(z.Bremse.Prozent * (0.4 + 1.6 * wuerfel.NextDouble()), 1, 90), 1) } },
                        1 => z with { Bremse = z.Bremse with { Bezug = z.Bremse.Nachgezogen ? "einstand" : "hoch" } },
                        // Nur wenige Weiten: Jede kostet eigene Tabellen.
                        2 => z with { Weite = Math.Round(Math.Clamp(z.Weite * Eins([0.8, 0.9, 1.1, 1.25]), 0.2, 4), 2) },
                        3 => z with { Mitnahme = Eins(mitnahmen) },
                        4 => z with { KaufFreude = Eins(freuden) },
                        5 => z with { Pause = Eins(pausen) },
                        6 => z with { Halten = Eins(halteplan) },
                        7 => Eins(SturmVarianten) is var sw ? z with { SturmFaktor = sw.Faktor, SturmRaus = sw.Raus, SturmName = sw.Name } : z,
                        8 => BoersenStufen.MitVerkauf(BoersenStufen.MitKurs(Eins(e.Profile).Id, BoersenStufen.ProfilOder(z.Profil).Kurs).Id, BoersenStufen.ProfilOder(z.Profil).Verk) is var pr ? z with { Profil = pr.Id, ProfilName = pr.Name } : z,
                        9 => Eins(zahlen) is var st ? z with { Einsatz = z.Einsatz * z.Stufen / st, Stufen = st } : z,
                        11 => BoersenStufen.MitKurs(z.Profil, Eins(kurse)) is var pk ? z with { Profil = pk.Id, ProfilName = pk.Name } : z,
                        12 => z with { Profil = BoersenStufen.MitVerkauf(z.Profil, Eins(verkaeufe)).Id },
                        13 => GedaechtnisMischen(z.Q, fenster, wuerfel) is var q ? z with { Q = q, Gedaechtnis = GedaechtnisName(q) } : z,
                        14 => z with { KaufSatz = Eins(satzWahl) },
                        _ => z with { VerkaufAnteil = Eins(anteile) },
                    };
                return z;
            }

            while (zeit.Weiter())
            {
                var (runde, punkte) = (zeit.Runde, zeit.Punkte);
                var plan = new List<(int Start, StufenZeile Z)>();
                var beste = new StufenZeile[starts.Count];
                Parallel.For(0, starts.Count, k => beste[k] = Bester(gruppen[k]));
                for (var k = 0; k < starts.Count; k++)
                {
                    // Jeder Ausgangspunkt hat seinen eigenen Sieger. Nähmen alle den gemeinsamen, liefen
                    // nach der ersten Runde wieder alle auf denselben Fleck.
                    var sp = beste[k];
                    var ziel = plan.Count + 3 * punkte;
                    void Dazu(StufenZeile z)
                    {
                        z = z with { Fein = true, Bremse = z.Bremse with { Woher = $"Nachschärfen, Runde {runde}" } };
                        // Was schon gerechnet ist, bringt nichts Neues; der Platz geht an eine Mischung.
                        if (plan.Count < ziel && (k < frei || Drin(z)) && bekannt.Add(Schluessel(z))) plan.Add((k, z));
                    }
                    for (var i = 0; i < punkte; i++)
                    {
                        var f = 0.4 + 1.6 * zeit.Stelle(i, wuerfel);
                        Dazu(sp with { Bremse = sp.Bremse with { Prozent = Math.Round(Math.Clamp(sp.Bremse.Prozent * f, 1, 90), 1) } });
                        // Auf Hundertstel: feiner unterscheidet die Messung nicht, und jede Weite wird eigens gelernt.
                        Dazu(sp with { Weite = Math.Round(Math.Clamp(sp.Weite * f, 0.2, 4), 2) });
                        if (sp.Mitnahme.Prozent > 0)
                            Dazu(sp with { Mitnahme = sp.Mitnahme with { Prozent = Math.Round(Math.Clamp(sp.Mitnahme.Prozent * f, 1, 200), 1) } });
                    }
                    for (var versuch = 0; plan.Count < ziel && versuch < punkte * 40; versuch++) Dazu(Mischen(sp));
                }
                var neu = new StufenZeile[plan.Count];
                Parallel.For(0, plan.Count, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
                {
                    var z = plan[i].Z;
                    neu[i] = StufenLaeufe(g, e with { KaufFreude = z.KaufFreude, KaufSatz = z.KaufSatz }, z.Pause, [(Zu(z), z.Profil, z.ProfilName, z.Einsatz,
                        z.Faktor, z.Bremse, true, z.Weite, z.Stufen, z.Mitnahme)], z.Halten, (z.SturmFaktor, z.SturmRaus, z.SturmName))[0];
                });
                for (var i = 0; i < neu.Length; i++) { gruppen[plan[i].Start].Add(neu[i]); versuche[plan[i].Start]++; }
                nach.AddRange(neu);
                scharf += neu.Length;
                Ausduennen(nach, 400_000, Reiss, z => e.Fern(QuoteVon(z)), z => Streng(z, g));
                foreach (var gr in gruppen) Ausduennen(gr, 40_000, Reiss, z => e.Fern(QuoteVon(z)), z => Streng(z, g));
                // Nicht nach jeder Runde: Was die nächste wieder braucht, soll sie nicht neu lernen.
                if (runde % 4 == 0) g.Aufraeumen(stand);
                if (!zeit.ImPlus && e.Nah([.. bisher, .. nach], QuoteVon).Where(Plus).ToArray() is { Length: > 0 } da)
                {
                    zeit.PlusErreicht();
                    Beginnen(da, [.. e.Nah([.. bisher, .. nach], QuoteVon).Where(z => !Reiss(z))]);
                }
            }
            g.Aufraeumen(stand);
            g.Seed = ($"{e.Seed}-{zeit.Runde}", gebiet.Name);
            Startpunkte();
            g.Plus = (zeit.ImPlus, Math.Max(0, zeit.PlusAb), zeit.Runde);
        }

        // Jede Einstellung läuft viermal: einmal über den ganzen Lernteil und einmal über jedes Drittel.
        void Zaehlen(string was, int n) { if (n > 0) g.Rechnung.Add((was, n, n * 4)); }
        Zaehlen("Grobraster: Notbremse × Stufenverteilung × Rasterweite × (Gewinnmitnahme + Kauffreude)", grob.Length);
        Zaehlen("Feinsuche: Notbremse und Rasterweite", ohneZahl);
        Zaehlen("Stufenzahl × Stufenverteilung × Notbremse", ohneKurs - ohneZahl);
        Zaehlen("Betrag nach Kurs × Stufenzahl × Verteilung", fein.Length - ohneKurs);
        Zaehlen("Gewinnmitnahme × Kauffreude", mitKreuz.Count - verkauf.Length);
        Zaehlen("Verkaufsanteil × Abhängigkeit vom Kurs", verkauf.Length);
        Zaehlen(breit ? "Pause × Sturmwarnung × Haltedauer × Kauffreude, an den drei Besten" : "Pause × Sturmwarnung × Haltedauer", umfeld.Count - freudenZahl - satzZahl);
        Zaehlen($"{saetze.Length} Kaufsätze × Kauffreude an {FreudenStellen} verschiedenen Einstellungen", satzZahl);
        Zaehlen($"Feine Kauffreude an {FreudenStellen} verschiedenen Einstellungen", freudenZahl);
        Zaehlen($"Nachschärfen von {g.Startpunkte.Count} Ausgangspunkten", scharf);

        var alle = grob.Concat(fein).Concat(mitKreuz).Concat(umfeld).Concat(nach).ToArray();
        var antretend = e.Nah(alle, QuoteVon);
        var gewinner = Sieger(e.Voll && antretend.Where(Plus).ToArray() is { Length: > 0 } imPlus ? imPlus : antretend);
        // Bei „selten handeln“ kann die beste Zeile aus einer früheren Runde stammen; g.Plus sagt, was der Sieger wirklich schafft.
        g.Plus = g.Plus with { Erreicht = Plus(gewinner) };
        // Angezeigt nach der strengen Zahl, Gewinner zuerst – sonst erklärte die Liste die Wahl
        // nicht, sondern widerspräche ihr.
        return [.. alle.Where(z => !z.Equals(gewinner)).OrderByDescending(z => Streng(z, g)).Prepend(gewinner)];
    }

    /// <summary>So viele der besten Zeilen gehen in die Gewichtsrechnung.</summary>
    private const int GewichteProbe = 24;

    /// <summary>
    /// Welche Stellschraube den Prüfteil trägt – gemessen auf der <b>ersten Hälfte</b> des
    /// Prüfteils, nie auf der zweiten.
    ///
    /// <para>Für jede Stellschraube werden die geprüften Zeilen am Mittelwert geteilt: die mit
    /// dem größeren Wert gegen die mit dem kleineren. Der Unterschied der beiden Durchschnitte
    /// ist das „Gewicht“ – um so viele Prozentpunkte steht die Gruppe mit dem größeren Wert
    /// besser oder schlechter da.</para>
    ///
    /// <para><b>Das ist kein Beweis und kein Rezept.</b> Es sind zwei Dutzend Punkte, aus denen
    /// sich eine Richtung ablesen lässt; zufällige Unterschiede von ein, zwei Punkten entstehen
    /// dabei ständig. Brauchbar ist die Liste als Rangfolge – welche Schraube überhaupt etwas
    /// bewegt –, nicht als Zahlenwert. Gerechnet wird auf der ERSTEN Hälfte des Prüfteils; die
    /// zweite bleibt unberührt und bleibt das Urteil.</para>
    /// </summary>
    private (string Name, double Gewicht, double Klein, double Gross, int N)[] Gewichte(
        TrainingGrundlage g, StufenZeile[] zeilen)
    {
        if (zeilen.Length < 6) return [];
        var beste = zeilen.OrderByDescending(z => Streng(z, g)).Take(GewichteProbe).ToArray();
        var pruef = new double[beste.Length];
        Parallel.For(0, beste.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
        {
            var z = beste[i];
            var st = g.Start;
            var lauf = TrainingSpielen(g.S, g.Kerzen, g.Grenze, g.PruefMitte, z.Q, st, z.Einsatz,
                z.Stufen, z.Bremse.Prozent, g.Meta.Type ?? "", g.Takt.MaxLernen, z.VerkaufAnteil,
                g.Raster(z.Weite), z.Pause, g.Analyse.DipTakte, z.KaufFreude,
                g.Tabellen(z.Q, z.Einsatz, z.Weite), z.Bremse.Bezug, z.Profil,
                z.Mitnahme.Prozent, z.Mitnahme.Anteil, z.Halten, z.SturmFaktor, z.SturmRaus, satzTrifft: g.Saetze.Fuer(z.KaufSatz), satzNur: BoersenKaufSatz.Nur(z.KaufSatz));
            pruef[i] = st > 0 ? (lauf.Endwert / st - 1) * 100 : 0;
        });

        (string, double, double, double, int)? Eine(string name, Func<StufenZeile, double> wert)
        {
            var w = beste.Select(wert).ToArray();
            var mitte = w.Average();
            var gross = Enumerable.Range(0, w.Length).Where(k => w[k] > mitte).Select(k => pruef[k]).ToArray();
            var klein = Enumerable.Range(0, w.Length).Where(k => w[k] <= mitte).Select(k => pruef[k]).ToArray();
            // Unter drei Zeilen je Seite ist der Vergleich keiner – dann stand die Schraube in
            // dieser Auswahl ohnehin fast überall gleich.
            if (gross.Length < 3 || klein.Length < 3) return null;
            return (name, gross.Average() - klein.Average(), klein.Average(), gross.Average(), w.Length);
        }

        var liste = new[]
        {
            Eine("Notbremse (Abstand)", z => z.Bremse.Prozent),
            Eine("Rasterweite", z => z.Weite),
            Eine("Stufenzahl", z => z.Stufen),
            Eine("Verkaufsanteil", z => z.VerkaufAnteil),
            Eine("Kauffreude", z => z.KaufFreude),
            Eine("Mindesthaltedauer", z => z.Halten),
            Eine("Pause", z => z.Pause),
            Eine("Gewinnmitnahme", z => z.Mitnahme.Prozent),
            Eine("Sturmwarnung", z => z.SturmFaktor),
            Eine("Lernfenster", z => z.Q.Lernfenster),
            Eine("Durchgänge", z => z.Q.Episoden),
            Eine("Weitblick", z => z.Q.Weitblick > 0 ? z.Q.Weitblick : BoersenQAgent.WeitblickFest),
        };
        return [.. liste.Where(x => x is not null).Select(x => x!.Value)
            .Select(x => (x.Item1, Math.Round(x.Item2, 2), Math.Round(x.Item3, 2),
                Math.Round(x.Item4, 2), x.Item5))
            .OrderByDescending(x => Math.Abs(x.Item2))];
    }

    /// <summary>
    /// Die strenge Zahl: die schlechtere aus ganzem Lernteil und dem <b>mittleren</b> der drei
    /// Drittel. Nach ihr wird ausgewählt, nicht nach dem Gesamtergebnis.
    /// </summary>
    private static double Streng(StufenZeile z, TrainingGrundlage g) => BoersenWahl.Streng(Ertrag(z, g), z.Hinten);

    /// <summary>Hat die Notbremse mehr als die Hälfte aller Verkäufe ausgelöst?</summary>
    private static bool Reiss(StufenZeile z) => BoersenWahl.Reisswolf(z.Lauf.Notbremsen, z.Lauf.Verkaeufe);

    /// <summary>Wie weit diese Zeile von dem abweicht, was ohne Suche gälte.</summary>
    private static double Abw(StufenZeile z, TrainingStellung e) =>
        BoersenWahl.Abweichung(z.Bremse.Nachgezogen, z.Bremse.Prozent, e.Verlust,
            z.Profil != "gleich", z.Faktor, z.VerkaufAnteil, e.VerkaufAnteil)
        // Auch eine andere Rasterweite ist eine Abweichung: Bei gleichem Ergebnis gewinnt die
        // Einteilung mit ungefähr gleich vollen Klassen, weil sie keine Annahme enthält.
        + Math.Abs(z.Weite - (e.RasterWeite > 0 ? e.RasterWeite : 1))
        // Und die Stufenzahl ebenso: Bei gleichem Ergebnis gewinnt die, die der Nutzer eingetragen
        // hat. Durch acht geteilt, damit eine Stufe mehr etwa so schwer wiegt wie ein Achtel
        // Rasterweite – sonst entschiede allein sie.
        + Math.Abs(z.Stufen - e.Stufen) / 8.0
        // Bei Gleichstand gewinnt, was länger im Markt bleibt. Früher war es umgekehrt, und das kostete Anstieg.
        - Math.Max(0, z.KaufFreude) / 100.0
        - z.Halten / 100.0
        // Und die Sturmwarnung erst recht. Sie sagt voraus, dass auf Unruhe Verlust folgt – das
        // stimmt oft, aber nicht immer, und in einer Erholung kostet sie den ganzen Aufschwung.
        + (z.SturmFaktor > 0 ? 0.3 : 0)
        // Ein Kaufsatz ist eine Regel mehr und muss sich genauso beweisen.
        + (z.KaufSatz.Length > 0 ? 0.3 : 0);

    /// <summary>Ertrag in Prozent – die einzige Zahl, mit der sich verschiedene Einsatzhöhen vergleichen lassen.</summary>
    private static double Ertrag(StufenZeile z, TrainingGrundlage g)
    {
        var start = g.Start;
        return start > 0 ? (z.Lauf.Endwert / start - 1) * 100 : 0;
    }


    /// <summary>
    /// Die Sturmwarnung: ab welchem Vielfachen der eigenen üblichen Bewegung ein Takt als Sturm
    /// gilt, und ob dann nur nicht gekauft oder auch ausgestiegen wird. 0 heißt: keine Warnung.
    /// Gemessen wird am Papier selbst, nicht an einer festen Prozentzahl – „hohe Schwankung“
    /// heißt bei einer Versorgeraktie etwas anderes als bei einem Rohstoffwert.
    /// </summary>
    internal static readonly (double Faktor, bool Raus, string Name)[] SturmVarianten =
    [
        (0, false, "keine"),
        (1.25, false, "ab 1,25-facher Bewegung nicht mehr einsteigen"),
        (1.5, false, "ab 1,5-facher Bewegung nicht mehr einsteigen"),
        (2.0, false, "ab doppelter Bewegung nicht mehr einsteigen"),
        (2.5, false, "ab 2,5-facher Bewegung nicht mehr einsteigen"),
        (3.5, false, "ab 3,5-facher Bewegung nicht mehr einsteigen"),
        (1.5, true, "ab 1,5-facher Bewegung aussteigen und draußen bleiben"),
        (2.0, true, "ab doppelter Bewegung aussteigen und draußen bleiben"),
        (2.5, true, "ab 2,5-facher Bewegung aussteigen und draußen bleiben"),
        (3.5, true, "ab 3,5-facher Bewegung aussteigen und draußen bleiben"),
    ];

    /// <summary>
    /// Welche Mindesthaltedauern durchprobiert werden – in Takten, aber gedacht in Zeit:
    /// nichts, etwa ein Tag, etwa drei Tage, etwa zwei Wochen. Eine feste Zahl wie „10 Takte“
    /// wäre im Stundentakt eineinhalb Tage und im Wochentakt zehn Wochen; deshalb umgerechnet.
    /// </summary>
    /// <summary>Die Pausen, die durchprobiert werden – Vielfache dessen, was die Kurs-Analyse vorschlägt.</summary>
    private static int[] Pausen(TrainingGrundlage g) => [.. BoersenTief.Wahl<double[]>([0, 1, 2], [0, 0.5, 1, 1.5, 2, 3])
        .Select(x => (int)Math.Round(g.Analyse.PauseTakte * x)).Distinct()];

    private static int[] HaltePlan(TrainingGrundlage g)
    {
        var jeTag = Math.Max(1, (int)Math.Round(BoersenTakt.TagSek / Math.Max(1, g.Takt.KalenderSek)));
        // Sieben Stufen statt vier: 3,5 % Rasterverlust statt 13 % (benchmarks/04-raster.py).
        // In Tagen gedacht, in Takte umgerechnet – ein halber Tag bis drei Wochen.
        // Lange Zeiten gehören dazu, höchstens der halbe Lernteil: Dort lag im Prüfteil fast der ganze Gewinn dieses Schritts.
        int[] plan = [0, .. BoersenTief.Wahl<double[]>([0.5, 1, 2, 3.5, 7, 14, 21, 30, 42, 63, 90, 126],
                [0.25, 0.5, 1, 1.5, 2, 3, 3.5, 5, 7, 10, 14, 21, 28, 35, 42, 52, 63, 77, 90, 108, 126])
            .Select(t => (int)Math.Round(jeTag * t)).Where(x => x > 0 && x <= Math.Min(2000, (g.Grenze - g.Beginn) / 2)).Distinct()];
        int[] lange = [.. plan.Where(x => x >= g.HaltenAb * jeTag)];
        return lange.Length > 0 ? lange : [plan[^1]];
    }

    private StufenZeile[] StufenLaeufe(TrainingGrundlage g, TrainingStellung e, int pause,
        List<(BremsZeile B, string Id, string Name, double Einsatz, double Faktor, Bremse Br,
            bool Fein, double Weite, int Stufen, Mitnahme Mn)> plan, int halten = 0,
        (double Faktor, bool Raus, string Name) sturm = default)
    {
        var zeilen = new StufenZeile[plan.Count];
        var (satz, nur) = (g.Saetze.Fuer(e.KaufSatz), BoersenKaufSatz.Nur(e.KaufSatz));
        Parallel.For(0, plan.Count, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
        {
            var (b, id, name, einsatz, faktor, br, fein, weite, stufenZahl, mn) = plan[i];
            var raster = g.Raster(weite);
            var start = g.Start;
            var lauf = TrainingSpielen(g.S, g.Kerzen, g.Beginn, g.Grenze, b.Q, start, einsatz,
                stufenZahl, br.Prozent, g.Meta.Type ?? "", g.Takt.MaxLernen, b.VerkaufAnteil, raster,
                pause, g.Analyse.DipTakte, e.KaufFreude, g.Tabellen(b.Q, einsatz, weite), br.Bezug, id,
                mn.Prozent, mn.Anteil, halten, sturm.Faktor, sturm.Raus, satzTrifft: satz, satzNur: nur);
            // ── Die Gegenprobe auf Dritteln ──
            // Statt noch mehr Einstellungen durchzuprobieren, wird jede einzelne härter geprüft:
            // Derselbe Lauf noch einmal über jedes der drei Drittel des Lernteils, gewertet wird
            // der mittlere Wert. Eine Einstellung muss also in mindestens zwei von drei
            // Abschnitten taugen, nicht nur im Mittel über alle.
            //
            // Das kostet drei Läufe statt einem – und genau dorthin gehört die Rechenzeit. Mehr
            // Kandidaten machen den Lernteil besser und den Prüfteil schlechter; mehr Prüfung je
            // Kandidat macht das Gegenteil.
            var spanne = g.Grenze - g.Beginn;
            var (drittel, vor) = (new double[3], new double[3]);
            for (var t = 0; t < 3; t++)
            {
                var von = g.Beginn + spanne * t / 3;
                var bis = t == 2 ? g.Grenze : g.Beginn + spanne * (t + 1) / 3;
                var d = TrainingSpielen(g.S, g.Kerzen, von, bis, b.Q, start, einsatz,
                    stufenZahl, br.Prozent, g.Meta.Type ?? "", g.Takt.MaxLernen, b.VerkaufAnteil, raster,
                    pause, g.Analyse.DipTakte, e.KaufFreude, g.Tabellen(b.Q, einsatz, weite), br.Bezug, id,
                    mn.Prozent, mn.Anteil, halten, sturm.Faktor, sturm.Raus, satzTrifft: satz, satzNur: nur);
                drittel[t] = start > 0 ? (d.Endwert / start - 1) * 100 : 0;
                vor[t] = start > 0 ? (d.Endwert - d.Halten) / start * 100 : 0;
            }
            zeilen[i] = new StufenZeile(b.Gedaechtnis, b.Q, br, b.VerkaufAnteil, id, name, einsatz, faktor, lauf, fein,
                weite, stufenZahl, mn, pause, e.KaufFreude, halten,
                sturm.Faktor, sturm.Raus, sturm.Name ?? "keine",
                BoersenWahl.Mittlerer(drittel[0], drittel[1], drittel[2]), drittel,
                BoersenWahl.Streng(start > 0 ? (lauf.Endwert - lauf.Halten) / start * 100 : 0, vor[0], vor[1], vor[2]), e.KaufSatz);
        });
        return zeilen;
    }

    /// <summary>
    /// Schritt 2: jedes Gedächtnis einmal über den Lernteil. Zurück kommen alle, das beste zuerst;
    /// bei Gleichstand bleibt die Reihenfolge der Kandidatenliste.
    /// </summary>
    private TrainingErgebnis[] TrainingWaehlen(TrainingGrundlage g, TrainingStellung e) =>
        [.. (from k in TrainingKandidaten(g.Analyse, g.Takt, e.Charakter)
             // Jedes Gedächtnis einmal je Weitblick: Der aus dem Takt abgeleitete tritt gegen die
             // alte feste Zahl an, und der Lernteil entscheidet.
             from w in TrainingWeitblicke(g.Takt)
             select new TrainingErgebnis(
                 TrainingWeitblicke(g.Takt).Length > 1
                     ? $"{k.Name}, Weitblick {w}" : k.Name,
                 k.Lernfenster, k.Episoden, k.Abgeleitet, default, w))
            .Select(k => k with { Lauf = TrainingLernteil(g, e, k.Q, e.PauseEin < 0 ? g.Analyse.PauseTakte : e.PauseEin) })
            .OrderByDescending(k => k.Lauf.Endwert)];

    // e.Stufen, nicht die feste Vier: g.Einsatz ist der Betrag JE STUFE und wurde schon mit der
    // eingegebenen Stufenzahl ausgerechnet. Mit vier Stufen gespielt kämen bei einer Eingabe von
    // 2 doppelt so viele Euro in den Markt wie gewollt – und das Gedächtnis würde unter
    // Bedingungen ausgesucht, unter denen danach nie gehandelt wird.
    private TrainingLauf TrainingLernteil(TrainingGrundlage g, TrainingStellung e, BoersenQLernen q, int pause) =>
        TrainingSpielen(g.S, g.Kerzen, g.Beginn, g.Grenze, q, g.Start, g.Einsatz, e.Stufen, e.Verlust,
            g.Meta.Type ?? "", g.Takt.MaxLernen, e.VerkaufAnteil, g.Grund, pause, g.Analyse.DipTakte,
            e.KaufFreude, g.Tabellen(q), stufenProfil: e.Grundprofil, mindestHalten: g.Halten);

    /// <summary>
    /// Welche Weitblicke durchprobiert werden: der aus dem Takt abgeleitete und – sofern er sich
    /// unterscheidet – die alte feste Zahl 20, die genau der früheren Abzinsung 0,95 entspricht.
    /// <para>
    /// Zwei statt einem, weil ich nicht weiß, ob der abgeleitete wirklich besser ist. Er ist
    /// besser <i>begründet</i>: „20 Takte voraus“ heißt im Stundentakt zwei Handelstage und im
    /// Wochentakt fünf Monate, und das kann nicht beides gemeint sein. Ob die bessere Begründung
    /// auch das bessere Ergebnis bringt, muss der Lernteil zeigen.
    /// </para>
    /// </summary>
    private static int[] TrainingWeitblicke(BoersenTakt.Info takt)
    {
        var ausTakt = BoersenQAgent.WeitblickAus(takt.KalenderSek);
        if (BoersenTief.An)
            return [.. new[] { ausTakt, BoersenQAgent.WeitblickFest, Math.Max(5, ausTakt / 2), Math.Min(150, ausTakt * 2) }.Distinct()];
        return ausTakt == BoersenQAgent.WeitblickFest
            ? [BoersenQAgent.WeitblickFest]
            : [ausTakt, BoersenQAgent.WeitblickFest];
    }

    /// <summary>
    /// Alle Tabellen auf einmal lernen, auf mehreren Kernen. Gleiche Deckelung wie bei den Mischern:
    /// Ein Knopfdruck darf nicht den ganzen Server belegen.
    /// </summary>
    private static void TrainingLernen(TrainingGrundlage g, string charakter)
    {
        var kandidaten = TrainingKandidaten(g.Analyse, g.Takt, charakter);
        // Der Weitblick kommt jetzt aus dem Takt (BoersenQAgent.WeitblickAus) – aber er wird
        // nicht verordnet: Die alte feste Zahl tritt als zweiter Kandidat mit an, damit die Suche
        // entscheidet. Gelernt wird deshalb zweimal, einmal je Weitblick.
        var weitblicke = TrainingWeitblicke(g.Takt);
        var alle = (from k in kandidaten from w in weitblicke select (k, w)).ToArray();
        Parallel.For(0, alle.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            g.Tabellen(new BoersenQLernen
            {
                Lernfenster = alle[i].k.Lernfenster, Episoden = alle[i].k.Episoden, NeuAlle = 20,
                Weitblick = alle[i].w,
            }));
    }

    /// <summary>
    /// Der erste Suchschritt: wie lange nach einem Kauf mindestens gehalten wird, mit dem mittleren Gedächtnis und
    /// sonst lauter Vorgaben. Alles danach sucht mit dieser Dauer weiter; die Kreuzsuche probiert später wieder alle.
    ///
    /// <para>Warum zuerst (Messung vom 26.12.2026, 64 Aktien, zwölf Schritte in zufälligen Reihenfolgen): Die Haltedauer
    /// war der einzige Schritt, der im Prüfteil in beiden Takten half. Ganz hinten verlor sie ihren Nutzen, weil alles andere
    /// schon auf kurzes Halten eingestellt war.</para>
    /// </summary>
    private void HaltenZuerst(TrainingGrundlage g, TrainingStellung e)
    {
        var kandidaten = TrainingKandidaten(g.Analyse, g.Takt, e.Charakter);
        var k = kandidaten[kandidaten.Count / 2];
        var q = new BoersenQLernen { Lernfenster = k.Lernfenster, Episoden = k.Episoden, NeuAlle = 20, Weitblick = TrainingWeitblicke(g.Takt)[0] };
        var pause = e.PauseEin < 0 ? g.Analyse.PauseTakte : e.PauseEin;
        var zeile = new BremsZeile(k.Name, q, k.Abgeleitet, new Bremse("einstand", e.Verlust, "Vorgabe"), e.VerkaufAnteil, default, false);
        var zeilen = HaltePlan(g).SelectMany(h => StufenLaeufe(g, e, pause, [(zeile, e.Grundprofil, "Vorgabe", g.Einsatz, 1, zeile.Bremse, false,
            e.RasterWeite > 0 ? e.RasterWeite : 1, e.Stufen, MitnahmeVarianten(g.Analyse)[0])], h)).ToArray();
        g.Halten = BoersenWahl.WaehlenOhneReisswolf(e.Nah(zeilen, QuoteVon), z => Streng(z, g), z => Abw(z, e), Reiss).Halten;
        g.Rechnung.Add(("Haltedauer, mit den Vorgaben", zeilen.Length, zeilen.Length * 4));
    }

    /// <summary>
    /// Kauftraining: sucht auf dem Lernteil die beste Einstellung und prüft sie auf dem
    /// unberührten Prüfteil. Verändert nichts am Depot.
    /// </summary>
    public async Task<object> TrainingAsync(string nutzer, JsonObject d)
    {
        BoersenGrundwissen.Lesen(d);
        BoersenKi.Lesen(d);
        BoersenBremse.Lesen(d);
        EigeneStufen(d);
        var stellung = StellungLesen(d);
        // Der erste Schritt heißt, was er tut. Das Kursholen ist der längste Einzelposten vor dem
        // Rechnen – stünde hier nur „Kauftraining“, sähe der Balken in dieser ganzen Zeit aus,
        // als hinge er.
        BoersenFortschritt.Starten(nutzer, BoersenTief.Wahl(4, 6), BoersenTief.Wahl("Kauftraining", "Tiefentraining"), "Kurse holen und ausmessen", schaerft: true);
        var g = await TrainingLadenAsync(nutzer, d);
        g.HaltenAb = Math.Clamp(Zahl(d["haltenAb"], "Haltedauer", pflicht: false, positiv: false) ?? 0, 0, 126);
        BoersenFortschritt.Schritt(nutzer, "Kurse geholt und ausgemessen");
        TrainingLernen(g, stellung.Charakter);
        HaltenZuerst(g, stellung);
        var gedaechtnisse = TrainingWaehlen(g, stellung);
        // Schritt 2b: über den besten Gedächtnissen auch die Notbremse und den Verkaufsanteil
        // durchprobieren. Kostet fast nichts, weil die Tabellen schon gelernt sind.
        var pause = stellung.PauseEin < 0 ? g.Analyse.PauseTakte : stellung.PauseEin;
        BoersenFortschritt.Schritt(nutzer, "Notbremsen und Gedächtnisse durchspielen");
        var bremsen = TrainingBremsen(g, stellung, gedaechtnisse, pause);
        // Schritt 2c: Stufenprofil und Einsatzhöhe – hier wird je Höhe neu gelernt, das ist der
        // teure Teil. Danach die Feinsuche rund um den besten Wert.
        BoersenFortschritt.Schritt(nutzer, "Feinsuche und Nachschärfen");
        var stufen = TrainingStufenSuche(g, stellung, bremsen, pause);
        BoersenFortschritt.Schritt(nutzer, "Prüfteil rechnen");
        return TrainingAuswerten(g, stellung, gedaechtnisse, bremsen, stufen);
    }

    /// <summary>Je Stufenzahl: wie viele Einstellungen antraten und was die beste im Lernteil brachte.</summary>
    private static object[] StufenVergleich(IEnumerable<(int Zahl, double Endwert)> liste, double start) =>
        [.. liste.GroupBy(x => x.Zahl).OrderBy(x => x.Key).Select(x => new
        {
            zahl = x.Key, einstellungen = x.Count(),
            ertrag = start > 0 ? Math.Round((x.Max(y => y.Endwert) / start - 1) * 100, 1) : 0,
        })];

    /// <summary>Dasselbe je Kursstärke.</summary>
    private static object[] KursVergleich(IEnumerable<(string Profil, double Endwert)> liste, double start) =>
        [.. liste.GroupBy(x => BoersenStufen.ProfilOder(x.Profil).Kurs).OrderBy(x => x.Key).Select(x => new
        {
            staerke = x.Key, einstellungen = x.Count(),
            ertrag = start > 0 ? Math.Round((x.Max(y => y.Endwert) / start - 1) * 100, 1) : 0,
        })];

    /// <summary>Die besten Verkaufsregeln (Anteil und Kursstärke) im Lernteil.</summary>
    private static object[] VerkaufVergleich(IEnumerable<(double Anteil, string Profil, double Endwert)> liste, double start) =>
        [.. liste.GroupBy(x => (x.Anteil, BoersenStufen.ProfilOder(x.Profil).Verk)).Select(x => new
        {
            anteil = x.Key.Anteil, staerke = x.Key.Verk, einstellungen = x.Count(),
            ertrag = start > 0 ? Math.Round((x.Max(y => y.Endwert) / start - 1) * 100, 1) : 0,
        }).OrderByDescending(x => x.ertrag).Take(8)];

    /// <summary>Der gefundene Kaufsatz und die besten Kaufsätze im Lernteil, nach der strengen Zahl.</summary>
    private static object? KaufSatzZeigen(string gewaehlt, string fest, Func<string, string> text, (string Satz, double Streng)[] zeilen)
    {
        if (!zeilen.Any(x => x.Satz.Length > 0)) return null;
        return new
        {
            id = fest, satz = gewaehlt.Length > 0 ? text(gewaehlt) : "", nur = BoersenKaufSatz.Nur(gewaehlt), getestet = zeilen.Where(x => x.Satz.Length > 0).Select(x => x.Satz).Distinct().Count(),
            vergleich = zeilen.GroupBy(x => x.Satz).Select(x => new
            {
                satz = x.Key.Length > 0 ? text(x.Key) : "", nur = BoersenKaufSatz.Nur(x.Key), gewaehlt = x.Key == gewaehlt, einstellungen = x.Count(), streng = Math.Round(x.Max(y => y.Streng), 1),
            }).OrderByDescending(x => x.streng).ToArray(),
        };
    }

    private static object? QuoteZiel(TrainingStellung e, double lern) => !e.QuoteAktiv ? null
        : new { von = e.QuoteVon, bis = e.QuoteBis, lern = Math.Round(lern, 1), erreicht = e.Fern(lern) <= 0 };

    private static object[] StartpunkteZeigen(IEnumerable<(string Name, double Vorher, double Nachher, int Versuche)> liste) =>
        [.. liste.Select(x => new { name = x.Name, vorher = Math.Round(x.Vorher, 1), nachher = Math.Round(x.Nachher, 1), versuche = x.Versuche })];

    private static object[] Rechenschritte(IEnumerable<(string Was, int Varianten, int Laeufe)> liste) =>
        [.. liste.Select(x => new { was = x.Was, einstellungen = x.Varianten, laeufe = x.Laeufe })];

    /// <summary>Schritt 3: die gewählte Einstellung einmal über den Prüfteil, und alles aufschreiben.</summary>
    private object TrainingAuswerten(TrainingGrundlage g, TrainingStellung e, TrainingErgebnis[] ergebnisse,
        BremsZeile[] bremsen, StufenZeile[] stufenZeilen)
    {
        var (s, sym, kerzen, meta, beginn, grenze, hinweis, grund, analyse, takt, start, einsatz) =
            (g.S, g.Sym, g.Kerzen, g.Meta, g.Beginn, g.Grenze, g.Hinweis, g.Grund, g.Analyse, g.Takt, g.Start, g.Einsatz);
        var kaufFreude = e.KaufFreude;
        // Die Mindesthaltedauer in Takten – 0 heißt: keine. Kommt aus der Feinsuche.
        var halten = 0;
        // Die Sturmwarnung – kommt aus der Feinsuche.
        var sturm = (Faktor: 0.0, Raus: false, Name: "keine");
        // Rückfallwert ist die eingegebene Stufenzahl, nicht die feste Vier – falls die Stufensuche
        // gar keinen Kandidaten gefunden hat, gilt, was im Formular steht.
        var stufen = e.Stufen;
        // Die Pause: entweder die eingestellte Zahl oder der aus den Kursen gemessene Vorschlag.
        var pause = e.PauseEin < 0 ? analyse.PauseTakte : e.PauseEin;

        // ── Gewählt wird die beste Zeile der Bremsensuche ──
        // Sie enthält Gedächtnis, Notbremse und Verkaufsanteil als ein Paket; einzeln sind diese
        // drei nicht zu beurteilen, weil eine engere Bremse nur mit dem passenden Gedächtnis
        // zusammenpasst. Vergleichszeilen (ohne Bremse) stehen hinten und werden nie gewählt.
        // Die Stufensuche hat das letzte Wort: Sie enthält alles, was die Bremssuche schon wusste,
        // plus Stufenprofil und Einsatzhöhe. Nur wenn sie leer geblieben ist (kein Kandidat),
        // bleibt es beim Sieger der Bremssuche.
        var stufenSieger = stufenZeilen.Length > 0 ? stufenZeilen[0] : (StufenZeile?)null;
        var sieger = bremsen.FirstOrDefault(z => !z.Vergleich);
        var siegerQ = stufenSieger?.Q ?? sieger.Q;
        // Ein nachgeschärftes Gedächtnis steht nicht in der Liste. Fiele die Wahl dann auf das erste, prüfte der Prüfteil einen anderen Lerner.
        if (!ergebnisse.Any(k => GleichesGedaechtnis(k.Q, siegerQ)))
            ergebnisse = [new(GedaechtnisName(siegerQ), siegerQ.Lernfenster, siegerQ.Episoden, false, stufenSieger?.Lauf ?? sieger.Lauf, siegerQ.Weitblick), .. ergebnisse];
        var beste = ergebnisse.First(k => GleichesGedaechtnis(k.Q, siegerQ));
        var gewaehlt = beste.Q;
        var bremse = stufenSieger?.Bremse ?? sieger.Bremse;
        var verlust = bremse.Prozent > 0 ? bremse.Prozent : e.Verlust;
        var verkaufAnteil = stufenSieger?.VerkaufAnteil ?? sieger.VerkaufAnteil;
        if (verkaufAnteil <= 0) verkaufAnteil = e.VerkaufAnteil;
        // Stufenprofil und Höhe. Startguthaben und Einsatz bleiben immer die eingestellten.
        var profil = stufenSieger?.Profil ?? e.Grundprofil;
        var profilName = stufenSieger?.ProfilName ?? e.Profile[0].Name;
        // Die gefundene Rasterweite – und damit das Lageraster, mit dem auch der Prüfteil laufen
        // muss. Liefe er mit einem anderen, prüfte er einen anderen Agenten.
        var rasterWeite = stufenSieger?.Weite ?? 1;
        grund = g.Raster(rasterWeite);
        // Die gefundene Stufenzahl. Sie steht nicht nur im Ergebnis, sie gilt auch für den
        // Prüflauf – sonst prüfte er einen anderen Agenten als den gefundenen.
        stufen = stufenSieger?.Stufen ?? e.Stufen;
        var mitnahme = stufenSieger?.Mitnahme ?? default;
        var kaufSatz = stufenSieger?.KaufSatz ?? "";
        var (satzAn, satzNur) = (g.Saetze.Fuer(kaufSatz), BoersenKaufSatz.Nur(kaufSatz));
        // Auch Pause und Kauffreude kommen jetzt aus der Suche, nicht mehr aus der Eingabe allein.
        if (stufenSieger is { } ss)
        {
            pause = ss.Pause; kaufFreude = ss.KaufFreude; halten = ss.Halten;
            sturm = (ss.SturmFaktor, ss.SturmRaus, ss.SturmName);
        }
        einsatz = stufenSieger is { } sz ? Math.Round(sz.Einsatz, 2) : einsatz;
        // Die Zahl für den Lernteil muss zum Sieger gehören, nicht zum Lauf mit der Vorgabe –
        // sonst stünde oben ein Ertrag, den diese Einstellung nie erzielt hat.
        beste = beste with { Lauf = stufenSieger?.Lauf ?? sieger.Lauf };

        // ── Prüfteil: nur die gewählte Einstellung, einmal ──
        // Die Marktzeit-Spannen werden hier mitgeschrieben (und nur hier) – der Zufalls-Gegenspieler
        // weiter unten braucht sie, um dieselbe Zeit im Markt zu stehen wie der Lerner.
        var pruefSpannen = new List<(int Ein, int Aus)>();
        var pruefVerlauf = new List<(int Takt, double Wert)>();
        var pruefAnteile = new double[kerzen.Count - grenze];
        var buch = new BoersenHandelsBuch();
        // Die Tabellen EINMAL lernen und an alle Prüfläufe weiterreichen. Ohne das lernte jeder der
        // dreizehn Läufe der Gebühren-Schmerzgrenze sie neu – dreizehnmal dasselbe Ergebnis, denn
        // das Lernen hat einen festen Startwert (BoersenQAgent, Random(12345)), aber auch
        // dreizehnmal dieselbe Rechenzeit. Der Lauf selbst täte es sonst von allein (modelle ??=).
        var pruefModelle = BoersenQAgent.Mitschieben(kerzen, grund, grenze, kerzen.Count, gewaehlt,
            GebuehrAnteil(s, einsatz),
            BoersenQAgent.NeuAlle(gewaehlt.NeuAlle, kerzen.Count - grenze, takt.MaxLernen));
        var pruef = TrainingSpielen(s, kerzen, grenze, kerzen.Count, gewaehlt, start, einsatz, stufen, verlust,
            meta.Type ?? "", takt.MaxLernen, verkaufAnteil, grund, pause, analyse.DipTakte, kaufFreude,
            // Haltedauer und Sturmwarnung gehören in den Prüflauf, sonst prüfte er eine andere
            // Regel als die gewählte – und genau das macht einen Prüfteil wertlos.
            pruefModelle, bremse.Bezug, profil, mitnahme.Prozent, mitnahme.Anteil, halten,
            sturm.Faktor, sturm.Raus, pruefSpannen, verlauf: pruefVerlauf, anteile: pruefAnteile, satzTrifft: satzAn, satzNur: satzNur, buch: buch);

        if (MessWegMerken) MessWeg = [.. pruefVerlauf.Select(x => (kerzen[x.Takt].Ts, x.Wert, pruefAnteile[x.Takt - grenze], kerzen[x.Takt].Close))];

        // ── A: Der Zufalls-Gegenspieler mit gleicher Marktzeit (BoersenSpielProbe.cs) ──
        var zufall = ZufallsVergleich(kerzen, grenze, kerzen.Count, start, pruefAnteile, pruefSpannen, pruef.Gebuehren, pruef.Endwert);

        // ── B: Die Gebühren-Schmerzgrenze (BoersenSpielProbe.cs) ──
        // Derselbe Prüfteil, nur mit einer anderen Gebühr. Der Lerner wird NICHT neu gelernt: Die
        // Frage ist, was dieses Verhalten bei anderen Gebühren kostet.
        var gebuehrGrenze = GebuehrenGrenze(
            geb =>
            {
                var l = TrainingSpielen(s, kerzen, grenze, kerzen.Count, gewaehlt, start, einsatz,
                    stufen, verlust, meta.Type ?? "", takt.MaxLernen, verkaufAnteil, grund, pause,
                    analyse.DipTakte, kaufFreude, pruefModelle, bremse.Bezug, profil, mitnahme.Prozent,
                    mitnahme.Anteil, halten, sturm.Faktor, sturm.Raus, null, geb, satzTrifft: satzAn, satzNur: satzNur);
                return (start > 0 ? (l.Endwert / start - 1) * 100 : 0,
                        start > 0 ? (l.Halten / start - 1) * 100 : 0);
            },
            Gebuehr(s, einsatz));

        // ── Die beiden Hälften des Prüfteils, einzeln ──
        // Damit man sieht, ob das Ergebnis über den Prüfteil hinweg stabil ist oder nur an einer Stelle hängt.
        TrainingLauf HaelfteSpielen(int von, int bis) => TrainingSpielen(s, kerzen, von, bis,
            gewaehlt, start, einsatz, stufen, verlust, meta.Type ?? "", takt.MaxLernen,
            verkaufAnteil, grund, pause, analyse.DipTakte, kaufFreude, null, bremse.Bezug, profil,
            mitnahme.Prozent, mitnahme.Anteil, halten, sturm.Faktor, sturm.Raus, satzTrifft: satzAn, satzNur: satzNur);
        var suchPruef = HaelfteSpielen(grenze, g.PruefMitte);
        var schlussPruef = HaelfteSpielen(g.PruefMitte, kerzen.Count);
        double Pct(TrainingLauf l) => start > 0 ? (l.Endwert / start - 1) * 100 : 0;

        // ── Die Gegenprobe zur Pause ──
        // Dieselbe Einstellung noch einmal auf dem Lernteil, aber mit der anderen Pause: Lief eben
        // mit Pause, läuft sie jetzt ohne – und umgekehrt mit dem gemessenen Vorschlag. Erst dieser
        // Vergleich sagt, ob die Pause bei diesem Papier überhaupt etwas bringt. Ein Lauf extra.
        var gegenPause = pause > 0 ? 0 : analyse.PauseTakte;
        var gegenprobe = gegenPause != pause
            ? TrainingLernteil(g, e, gewaehlt, gegenPause)
            : (TrainingLauf?)null;

        // Der Lauf ohne Pause ist die Antwort auf „ist er in der Vergangenheit zu früh wieder
        // eingestiegen?“. Läuft das Training selbst schon mit Pause, liefert ihn die Gegenprobe.
        var ohnePause = pause > 0 && gegenprobe is { } gp ? gp : beste.Lauf;

        static double Proz(double wert, double basis) => basis > 0 ? (wert / basis - 1) * 100 : 0;
        var lernErtrag = Proz(beste.Lauf.Endwert, start);
        var pruefErtrag = Proz(pruef.Endwert, start);
        var pruefHalten = Proz(pruef.Halten, start);

        // ── Der Grundstock (wie im Korb, BoersenKorbLauf) ──
        // Am ersten Takt des Abschnitts gekauft und nie verkauft. Der Lerner weiß nichts von ihm.
        var kernGeld = g.StartGanz - start;
        var mitKern = kernGeld > 0;
        (double Ende, double Halten, double Rueckschlag, double Gebuehr, double KernEnde) MitGrundstock(
            TrainingLauf l, List<(int Takt, double Wert)> verlauf, int von, int bis)
        {
            var gebuehr = Gebuehr(s, kernGeld);
            var (kurs0, kurs1) = (kerzen[von].Close, kerzen[bis - 1].Close);
            var kauft = kurs0 > 0 && kernGeld > gebuehr;
            var stueck = kauft ? (kernGeld - gebuehr) / kurs0 : 0;
            var bar = kauft ? 0 : kernGeld;
            double spitze = g.StartGanz, rueck = 0;
            foreach (var (i, wert) in verlauf)
            {
                var zusammen = wert + bar + stueck * kerzen[i].Close;
                spitze = Math.Max(spitze, zusammen);
                rueck = Math.Max(rueck, (spitze - zusammen) / spitze * 100);
            }
            var kern = bar + stueck * kurs1;
            return (l.Endwert + kern, kurs0 > 0 ? (g.StartGanz - Gebuehr(s, g.StartGanz)) / kurs0 * kurs1 : g.StartGanz,
                rueck, kauft ? gebuehr : 0, kern);
        }
        var lernVerlauf = new List<(int Takt, double Wert)>();
        // Der Sieger noch einmal über den Lernteil, nur um Verlauf und Handel mitzuschreiben.
        TrainingSpielen(s, kerzen, beginn, grenze, gewaehlt, start, einsatz, stufen, verlust, meta.Type ?? "",
                takt.MaxLernen, verkaufAnteil, grund, pause, analyse.DipTakte, kaufFreude, g.Tabellen(gewaehlt, einsatz, rasterWeite),
                bremse.Bezug, profil, mitnahme.Prozent, mitnahme.Anteil, halten, sturm.Faktor, sturm.Raus, verlauf: lernVerlauf, satzTrifft: satzAn, satzNur: satzNur, buch: buch);
        var lernGanz = mitKern ? MitGrundstock(beste.Lauf, lernVerlauf, beginn, grenze)
            : (beste.Lauf.Endwert, beste.Lauf.Halten, beste.Lauf.Rueckschlag, 0, 0);
        var pruefGanz = mitKern ? MitGrundstock(pruef, pruefVerlauf, grenze, kerzen.Count)
            : (pruef.Endwert, pruef.Halten, pruef.Rueckschlag, 0, 0);
        double ImMarkt() => (Math.Max(0, kernGeld) + start * pruefAnteile.DefaultIfEmpty().Average()) / g.StartGanz;
        object TeileZeigen(TrainingLauf l, double kernEnde) => new
        {
            kernEnde = Math.Round(kernEnde, 2), kernErtrag = Proz(kernEnde, kernGeld),
            lernerEnde = Math.Round(l.Endwert, 2), lernerErtrag = Proz(l.Endwert, start), lernerRueckschlag = l.Rueckschlag,
        };

        // Warnung, wenn der geprüfte Teil deutlich abfällt – dann hat die Wahl vor allem die
        // Vergangenheit auswendig gelernt.
        string? warnung = null;
        // Gar nicht gehandelt – dann ist der Lernteil kein Ergebnis, sondern nur das unangetastete
        // Startguthaben, und die „beste“ Einstellung war eine Wahl zwischen lauter Gleichständen.
        if (beste.Lauf.Kaeufe + beste.Lauf.Verkaeufe == 0)
        {
            var hinUndZurueck = einsatz > 0 ? Gebuehr(s, einsatz) / einsatz * 2 * 100 : 0;
            warnung = "Im Lernteil wurde kein einziges Mal gehandelt – der Lerner wollte in diesem "
                + "Abschnitt nie kaufen. Die Zahl für den Lernteil ist deshalb kein Ergebnis, sondern nur "
                + "das unangetastete Startguthaben, und die „beste“ Einstellung war eine Wahl "
                + "zwischen lauter Gleichständen.";
            if (analyse.KostenInTakten >= 1.5)
                warnung += $" Woran es liegt: Ein Hin und Zurück kostet bei {Fmt(einsatz)} "
                    + $"{s.Settings.Currency} je Stufe rund {Fmt(hinUndZurueck)} Prozent – so weit läuft "
                    + $"dieser Kurs im Takt „{takt.Name}“ erst in etwa {Fmt(analyse.KostenInTakten, 1)} "
                    + "gewöhnlichen Takten. Nicht zu handeln ist dann das einzig Richtige.";
            if (analyse.EinsatzMindestens > 0)
                warnung += $" Ab etwa {Fmt(analyse.EinsatzMindestens, 0)} {s.Settings.Currency} je Stufe "
                    + "bleibt die Gebühr unter einem halben Prozent; ein gröberer Takt hilft genauso.";
        }
        else if (pruefErtrag < 0 && lernErtrag > 0)
            warnung = "Im geprüften Teil hat diese Einstellung Geld verloren, obwohl sie im Lernteil vorn lag. "
                + "Das ist das übliche Zeichen dafür, dass sie eher zur Vergangenheit passt als zur Zukunft. "
                + "Mit echtem Geld würde ich sie so nicht laufen lassen.";
        else if (lernErtrag - pruefErtrag > 30)
            warnung = "Der geprüfte Teil fiel deutlich schwächer aus als der Lernteil. Die Einstellung passt "
                + "also gut zur Vergangenheit, aber nur eingeschränkt zu neuen Kursen – mit Vorsicht genießen.";
        else if (pruefErtrag < pruefHalten)
            warnung = "Im geprüften Teil wäre einfaches Liegenlassen besser gewesen als der Agent.";

        var satz = bremse.Nachgezogen
            ? $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem höchsten Kurs seit dem Einstieg liegt"
            : $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem Einstand liegt";

        // Der Stundentakt hat im Test über alle Einstellungen hinweg bestenfalls die Null gehalten –
        // das gehört dazugesagt, sonst liest man ein gutes Ergebnis als Versprechen.
        if (takt.Fein)
            hinweis = (hinweis is null ? "" : hinweis + " ")
                + $"Im Takt „{takt.Name}“ kostet jeder Handel Gebühr, und es wird viel öfter gehandelt. In meinen "
                + "Messungen hat dort keine Einstellung verlässlich Geld verdient – sie haben nur den Rückschlag "
                + "klein gehalten. Der Lerner im laufenden Spiel rechnet ohnehin mit Tageskerzen.";

        return new
        {
            symbol = sym,
            name = meta.Name,
            takt = takt.Schluessel,
            taktName = takt.Name,
            taktFein = takt.Fein,
            // Nur aus dem Tagestakt lässt sich die Einstellung 1:1 in einen echten Agenten übernehmen:
            // Der lernt im laufenden Spiel immer auf Tageskerzen.
            taktTag = takt.Schluessel == "1d",
            hinweis,
            waehrung = s.Settings.Currency,
            typ = meta.Type,
            von = kerzen[beginn].Ts,
            grenze = kerzen[Math.Min(grenze, kerzen.Count - 1)].Ts,
            bis = kerzen[^1].Ts,
            takteLernen = grenze - beginn,
            taktePruefen = kerzen.Count - grenze,
            diagramm = buch.Zeigen([(sym, meta.Name ?? sym, kerzen)], beginn, grenze),
            start = g.StartGanz,
            grundstock = !mitKern ? null : new
            {
                prozent = Math.Round(g.Grundstock * 100, 1),
                geld = Math.Round(kernGeld, 2), lerner = Math.Round(start, 2), gebuehren = Math.Round(pruefGanz.Item4, 2),
                lern = TeileZeigen(beste.Lauf, lernGanz.Item5), pruefung = TeileZeigen(pruef, pruefGanz.Item5),
            },
            einsatz,
            gesamt = einsatz * stufen,
            stufen,
            verlust,
            verkaufAnteil,
            kaufFreude,
            freudeFest = e.FreudeFest, stufenZahlFest = e.ZahlFest,
            verkaufStaerke = BoersenStufen.ProfilOder(profil).Verk,
            verkaufVergleich = VerkaufVergleich(stufenZeilen.Select(z => (z.VerkaufAnteil, z.Profil, z.Lauf.Endwert)), start),
            kursStaerke = BoersenStufen.ProfilOder(profil).Kurs, kursFest = e.Kurs is not null,
            kursVergleich = KursVergleich(stufenZeilen.Select(z => (z.Profil, z.Lauf.Endwert)), start),
            stufenVergleich = StufenVergleich(stufenZeilen.Select(z => (z.Stufen, z.Lauf.Endwert)), start),
            quoteZiel = QuoteZiel(e, TrainingStellung.Quote(beste.Lauf.Kaeufe + beste.Lauf.Verkaeufe, beste.Lauf.Takte)),
            pause,
            pauseTage = Math.Round(pause * takt.KalenderSek / 86400, 1),
            satz,
            kaufSatz = KaufSatzZeigen(kaufSatz, BoersenKaufSatz.Fest(kaufSatz, kerzen, grenze), id => BoersenKaufSatz.Text(id, kerzen, grenze), [.. stufenZeilen.Select(z => (z.KaufSatz, Streng(z, g)))]),
            // Die gewählte Einstellung – genau diese Zahlen übernimmt der Agent
            gewaehlt = new
            {
                name = beste.Name, lernfenster = beste.Lernfenster, episoden = beste.Episoden, neuAlle = 20,
                weitblick = beste.Weitblick > 0 ? beste.Weitblick : BoersenQAgent.WeitblickFest,
                fein = grund.Grenzen.Fein, wissen = grund.Grenzen.Wissen,
            },
            // ── Wie streng ausgewählt wurde ──
            // Diese Zahlen beantworten die Frage, warum der Prüfteil oft schlechter ausfällt als
            // der Lernteil: Je mehr Einstellungen antreten, desto weiter liegt der Sieger allein
            // durch Glück vorn – und desto größer muss der Vorsprung sein, damit er zählt.
            auswahl = new
            {
                kandidaten = stufenZeilen.Length,
                schritte = Rechenschritte([.. g.Rechnung.Take(1), ("Gedächtnisse × Weitblick", ergebnisse.Length, ergebnisse.Length),
                    ("Gedächtnis × Notbremse × Verkaufsanteil", bremsen.Length, bremsen.Length), .. g.Rechnung.Skip(1)]),
                seed = g.Seed.Seed, seedGebiet = g.Seed.Gebiet,
                plus = new { erreicht = g.Plus.Erreicht, ab = g.Plus.Ab, runden = g.Plus.Runden },
                startpunkte = StartpunkteZeigen(g.Startpunkte),
                bilder = BoersenQAgent.LagenZahl(BoersenTief.An) / 8,
                marge = Math.Round(BoersenWahl.Marge(
                    stufenSieger is { } ms ? Streng(ms, g) : 0, stufenZeilen.Length), 2),
                margeAlt = Math.Round(BoersenWahl.Marge(
                    stufenSieger is { } ms2 ? Streng(ms2, g) : 0, 30), 2),
                drittel = stufenSieger?.Drittel,
                // Der Abstand zwischen dem Ganzen und dem mittleren Drittel: Je größer er ist,
                // desto mehr hängt das schöne Gesamtergebnis an einem einzelnen Abschnitt.
                ganz = stufenSieger is { } ms3 ? Math.Round(Ertrag(ms3, g), 1) : 0,
                gewertet = stufenSieger is { } ms4 ? Math.Round(Streng(ms4, g), 1) : 0,
            },
            // ── Der Weitblick ──
            // Wie weit der Lerner vorausplant, und was das in Zeit bedeutet. Früher war die
            // Abzinsung fest 0,95 – das heißt 20 Takte, also im Stundentakt zwei Handelstage und
            // im Wochentakt fünf Monate. Dieselbe Zahl, völlig verschiedene Absichten.
            weitblick = new
            {
                takte = beste.Weitblick > 0 ? beste.Weitblick : BoersenQAgent.WeitblickFest,
                abzinsung = Math.Round(
                    BoersenQAgent.AbzinsungAus(beste.Weitblick > 0 ? beste.Weitblick : BoersenQAgent.WeitblickFest), 4),
                tage = takt.KalenderSek > 0
                    ? Math.Round((beste.Weitblick > 0 ? beste.Weitblick : BoersenQAgent.WeitblickFest)
                        * takt.KalenderSek / BoersenTakt.TagSek, 1) : 0,
                ausTakt = BoersenQAgent.WeitblickAus(takt.KalenderSek),
                fest = BoersenQAgent.WeitblickFest,
                festTage = takt.KalenderSek > 0
                    ? Math.Round(BoersenQAgent.WeitblickFest * takt.KalenderSek / BoersenTakt.TagSek, 1) : 0,
                // Hat die Suche den abgeleiteten genommen oder die alte feste Zahl?
                abgeleitetGewonnen = (beste.Weitblick > 0 ? beste.Weitblick : BoersenQAgent.WeitblickFest)
                    == BoersenQAgent.WeitblickAus(takt.KalenderSek),
                geklammert = BoersenQAgent.WeitblickAus(takt.KalenderSek) is 8 or 80,
            },
            // ── Die mitgesuchte Notbremse ──
            bremse = new
            {
                bezug = bremse.Bezug,
                nachgezogen = bremse.Nachgezogen,
                prozent = bremse.Prozent,
                name = bremse.Name,
                woher = bremse.Woher,
                vorgabe = e.Verlust,
                // Gewechselt? Dann soll das auffallen, nicht untergehen.
                geaendert = bremse.Nachgezogen || Math.Abs(bremse.Prozent - e.Verlust) > 0.05
                    || Math.Abs(verkaufAnteil - e.VerkaufAnteil) > 0.5,
            },
            // ── Das gefundene Stufenprofil ──
            // Dieselben vier Stufen, dasselbe Geld – nur anders verteilt. Die vier Beträge stehen
            // ausdrücklich da, damit man sieht, was „viel auf die nächste Stufe“ heißt.
            stufenProfil = profil,
            stufenProfilName = profilName,
            stufenZahl = stufen,
            // ── Die Mindesthaltedauer ──
            // In Takten gerechnet, aber auch in Tagen ausgewiesen: „21 Takte“ ist je nach Takt
            // drei Tage oder fünf Monate, und ohne die zweite Zahl ist sie nicht zu beurteilen.
            // ── Die Sturmwarnung ──
            sturm = new
            {
                faktor = sturm.Faktor,
                raus = sturm.Raus,
                name = sturm.Name,
                lernTakte = beste.Lauf.Stuerme,
                lernAnteil = beste.Lauf.Takte > 0
                    ? Math.Round(100.0 * beste.Lauf.Stuerme / beste.Lauf.Takte, 1) : 0,
                lernKaeufe = beste.Lauf.SturmKaeufe,
                lernAusstiege = beste.Lauf.SturmAusstiege,
                pruefTakte = pruef.Stuerme,
                pruefAnteil = pruef.Takte > 0 ? Math.Round(100.0 * pruef.Stuerme / pruef.Takte, 1) : 0,
                pruefKaeufe = pruef.SturmKaeufe,
                pruefAusstiege = pruef.SturmAusstiege,
                // Was „Sturm“ bei diesem Papier in Prozent bedeutet – sonst ist der Faktor blind.
                grenze = sturm.Faktor > 0 ? Math.Round(grund.Schwankung * sturm.Faktor, 2) : 0,
                ueblich = Math.Round(grund.Schwankung, 2),
            },
            halten = new
            {
                takte = halten,
                tage = halten > 0 && takt.KalenderSek > 0
                    ? Math.Round((double)halten * takt.KalenderSek / BoersenTakt.TagSek, 1) : 0,
            },
            // ── Die Gewinnmitnahme ──
            mitnahme = new
            {
                prozent = mitnahme.Prozent,
                anteil = mitnahme.Anteil,
                name = mitnahme.Name,
                woher = mitnahme.Woher ?? "",
                // Als Satz, damit der echte Agent ihn genauso ausführt wie die Notbremse.
                // Genau die Form, die BoersenAgentSatz dokumentiert – der Anteil steht vorn.
                satz = mitnahme.Prozent > 0
                    ? (mitnahme.Anteil < 100 ? $"Verkaufen von {Fmt(mitnahme.Anteil)} Prozent des Bestands, wenn "
                                             : "Verkaufen, wenn ")
                        + $"der Kurs {Fmt(mitnahme.Prozent)} Prozent über dem Einstand liegt"
                    : "",
                lern = beste.Lauf.Mitnahmen,
                pruef = pruef.Mitnahmen,
            },
            stufenBetraege = Enumerable.Range(0, stufen)
                .Select(i => Math.Round(BoersenStufen.Einsatz(profil, i, e.StufenFest ? start / stufen : einsatz, stufen), 2)),
            stufenErklaerung = BoersenStufen.ProfilOder(profil).Erklaerung,
            // ── Das Lageraster ──
            raster = new
            {
                weite = rasterWeite,
                fest = grund.Fest,
                schwankung = Math.Round(grund.Schwankung, 3),
                trend1 = Math.Round(grund.TrendGrenzen[0], 2),
                trend2 = Math.Round(grund.TrendGrenzen[1], 2),
                vola1 = Math.Round(grund.VolaGrenzen[0], 2),
                vola2 = Math.Round(grund.VolaGrenzen[1], 2),
                gewinn = Math.Round(grund.GewinnGrenze, 2),
                // Wie viele der 360 Lagen beim Lernen überhaupt vorkamen – das Maß dafür, ob der
                // Lerner den Markt überhaupt unterscheiden konnte.
                lagen = beste.Lauf.Lagen,
                moeglich = BoersenQAgent.LagenMoeglich(grund.Grenzen.Fein),
            },
            einsatzVorgabe = Math.Round(g.Einsatz, 2),
            einsatzGeaendert = Math.Abs(einsatz - g.Einsatz) > 0.005,
            // Die Suche über Profil und Höhe, das Beste zuerst. „fein“ markiert die Läufe aus der
            // Feinsuche rund um den besten Wert.
            stufenSuche = stufenZeilen.Take(24).Select(z => new
            {
                profil = z.Profil,
                profilName = z.ProfilName,
                gedaechtnis = z.Gedaechtnis,
                einsatz = Math.Round(z.Einsatz, 2),
                faktor = Math.Round(z.Faktor, 3),
                bremse = z.Bremse.Name,
                verkaufAnteil = z.VerkaufAnteil,
                ertrag = Ertrag(z, g),
                // Die Zahl, nach der wirklich gewählt wurde: die schlechtere von ganzem Lernteil
                // und zweiter Hälfte allein.
                streng = Streng(z, g),
                reisswolf = Reiss(z),
                rasterWeite = z.Weite,
                stufenZahl = z.Stufen,
                mitnahme = z.Mitnahme.Name,
                halten = z.Halten,
                sturm = z.SturmName,
                // Die drei Abschnitte einzeln – daran sieht man, ob ein glänzendes Ergebnis aus
                // einem einzelnen glücklichen Stück kommt.
                drittel = z.Drittel,
                pause = z.Pause,
                kaufFreude = z.KaufFreude, kaufSatz = z.KaufSatz.Length > 0 ? BoersenKaufSatz.Text(z.KaufSatz, kerzen, grenze) : null,
                lagen = z.Lauf.Lagen,
                rueckschlag = z.Lauf.Rueckschlag,
                kaeufe = z.Lauf.Kaeufe,
                notbremsen = z.Lauf.Notbremsen,
                fein = z.Fein,
                gewaehlt = stufenSieger is { } sw && z.Profil == sw.Profil
                    && Math.Abs(z.Einsatz - sw.Einsatz) < 0.005
                    && Math.Abs(z.Bremse.Prozent - sw.Bremse.Prozent) < 0.05
                    && z.Q.Lernfenster == sw.Q.Lernfenster && z.Q.Episoden == sw.Q.Episoden,
            }),
            // Die ganze Suche zum Nachlesen: jede Bremse, jeder Verkaufsanteil, was dabei herauskam.
            // Die Zeile ohne Bremse ist als „vergleich“ gekennzeichnet und war nie wählbar.
            // Das Tiefentraining hat hier gut 1500 Zeilen; angezeigt werden die besten und der Vergleich.
            bremsen = bremsen.Where((z, i) => i < 250 || z.Vergleich).Select(z => new
            {
                gedaechtnis = z.Gedaechtnis,
                lernfenster = z.Q.Lernfenster,
                episoden = z.Q.Episoden,
                bezug = z.Bremse.Bezug,
                nachgezogen = z.Bremse.Nachgezogen,
                prozent = z.Bremse.Prozent,
                name = z.Bremse.Name,
                woher = z.Bremse.Woher,
                verkaufAnteil = z.VerkaufAnteil,
                endwert = z.Lauf.Endwert,
                ertrag = Proz(z.Lauf.Endwert, start),
                rueckschlag = z.Lauf.Rueckschlag,
                kaeufe = z.Lauf.Kaeufe,
                notbremsen = z.Lauf.Notbremsen,
                vergleich = z.Vergleich,
                gewaehlt = !z.Vergleich && z.Bremse.Bezug == bremse.Bezug
                    && Math.Abs(z.Bremse.Prozent - bremse.Prozent) < 0.05
                    && Math.Abs(z.VerkaufAnteil - verkaufAnteil) < 0.5
                    && z.Q.Lernfenster == gewaehlt.Lernfenster && z.Q.Episoden == gewaehlt.Episoden,
            }),
            lern = new
            {
                endwert = lernGanz.Item1, ertrag = Proz(lernGanz.Item1, g.StartGanz),
                halten = lernGanz.Item2, haltenErtrag = Proz(lernGanz.Item2, g.StartGanz),
                rueckschlag = lernGanz.Item3, kaeufe = beste.Lauf.Kaeufe,
                verkaeufe = beste.Lauf.Verkaeufe, notbremsen = beste.Lauf.Notbremsen, lagen = beste.Lauf.Lagen,
                pausiert = beste.Lauf.Pausiert,
                mitnahmen = beste.Lauf.Mitnahmen,
                // ── Was der Handel selbst gekostet hat ──
                gebuehren = beste.Lauf.Gebuehren,
                gebuehrenAnteil = start > 0 ? Math.Round(beste.Lauf.Gebuehren / g.StartGanz * 100, 2) : 0,
                takte = beste.Lauf.Takte,
                // Die Handelsquote: Ausführungen je 100 Takte. Erst sie macht zwei Einstellungen
                // vergleichbar – 698 Handel sagen allein nichts, 698 auf 2622 Takte schon.
                quote = beste.Lauf.Takte > 0
                    ? Math.Round(100.0 * (beste.Lauf.Kaeufe + beste.Lauf.Verkaeufe) / beste.Lauf.Takte, 1) : 0,
                // Zum Vergleich mit dem Prüfteil: Hier ist der Anteil fast immer klein, denn die
                // Lagen stammen aus genau diesen Kursen. Weicht der Prüfteil stark ab, liegt
                // daran die geringe Handelszahl.
                unbekannt = beste.Lauf.UnbekannteLagen,
                unbekanntAnteil = beste.Lauf.Takte > 0
                    ? Math.Round(100.0 * beste.Lauf.UnbekannteLagen / beste.Lauf.Takte, 1) : 0,
            },
            // Ist er in der Vergangenheit zu früh zurück in den Kurs? Gemessen am Lauf ohne Pause.
            frueh = new
            {
                ausstiege = ohnePause.WiederEin,
                zuFrueh = ohnePause.ZuFrueh,
                mittel = ohnePause.ZuFruehMittel,
                schlimmst = ohnePause.ZuFruehMax,
                abstand = ohnePause.AbstandMittel,
                fenster = analyse.DipTakte,
                ausGegenprobe = pause > 0,
            },
            // Dieselbe Einstellung mit der jeweils anderen Pause – nur zum Vergleich auf dem Lernteil.
            gegenprobe = gegenprobe is { } gegen ? new
            {
                pause = gegenPause,
                endwert = gegen.Endwert, ertrag = Proz(gegen.Endwert, start),
                rueckschlag = gegen.Rueckschlag, handel = gegen.Kaeufe + gegen.Verkaeufe, pausiert = gegen.Pausiert,
                besser = gegen.Endwert > beste.Lauf.Endwert,
            } : null,
            // ── Die beiden neuen Nachbeurteilungen (BoersenSpielProbe.cs) ──
            // Sie stehen NEBEN dem bisherigen Urteil, nicht an seiner Stelle: Erst der Vergleich
            // beider zeigt, wo sie auseinanderlaufen, und das ist die eigentliche Auskunft.
            zufall,
            gebuehrGrenze,
            // Die Frage vor allen anderen: Hatte der Lerner überhaupt genug Stoff? Bei 360 Fächern
            // in der Q-Tabelle und zwei Jahren im Tagestakt lautet die Antwort nein, und dann
            // erklärt sie alles Übrige.
            datenlage = Datenlage(beste.Lauf.Takte, beste.Lauf.Lagen, pruef.Takte, takt.Name),
            pruefung = new
            {
                endwert = pruefGanz.Item1, ertrag = Proz(pruefGanz.Item1, g.StartGanz),
                halten = pruefGanz.Item2, haltenErtrag = Proz(pruefGanz.Item2, g.StartGanz),
                // Halten mit genau so viel Geld im Markt, wie der Lerner im Mittel hatte (samt Grundstock). Nur was darüber liegt, kam vom Kaufen und Verkaufen.
                imMarkt = ImMarkt(), gleichViel = Proz(pruefGanz.Item2, g.StartGanz) * ImMarkt(),
                rueckschlag = pruefGanz.Item3, kaeufe = pruef.Kaeufe,
                verkaeufe = pruef.Verkaeufe, notbremsen = pruef.Notbremsen, lagen = pruef.Lagen,
                mitnahmen = pruef.Mitnahmen,
                gebuehren = pruef.Gebuehren,
                gebuehrenAnteil = start > 0 ? Math.Round(pruef.Gebuehren / g.StartGanz * 100, 2) : 0,
                takte = pruef.Takte,
                quote = pruef.Takte > 0
                    ? Math.Round(100.0 * (pruef.Kaeufe + pruef.Verkaeufe) / pruef.Takte, 1) : 0,
                // ── Wieso so wenige Handel? ──
                // Takte, in denen die Marktlage beim Lernen nie vorkam. Dort ist Nichtstun keine
                // Entscheidung, sondern Ratlosigkeit: Eine unbekannte Lage zählt weder als
                // Kaufsignal (BoersenQAgent.Einstieg) noch als Verkaufssignal (Zug prüft
                // Besuche > 0). Ohne diese Zahl sah man nur „drei Handel“ und konnte nicht
                // unterscheiden, ob er abwartete oder nichts erkannte.
                unbekannt = pruef.UnbekannteLagen,
                unbekanntAnteil = pruef.Takte > 0
                    ? Math.Round(100.0 * pruef.UnbekannteLagen / pruef.Takte, 1) : 0,
            },
            // ── Die beiden Hälften des Prüfteils ──
            // Zwei unabhängige Prüfungen: Stehen sie verschieden da,
            // hängt das Ergebnis an einer Stelle und nicht an der Einstellung.
            // Welche Stellschraube den Prüfteil trägt – siehe Gewichte(). Gemessen auf der
            // ersten Hälfte des Prüfteils, das Urteil bleibt die zweite.
            gewichte = g.Gewichte.Select(x => new
            {
                name = x.Name, gewicht = x.Gewicht, klein = x.Klein, gross = x.Gross, n = x.N,
            }),
            haelften = new
            {
                suchErtrag = Math.Round(Pct(suchPruef), 2),
                schlussErtrag = Math.Round(Pct(schlussPruef), 2),
                suchHalten = Math.Round(start > 0 ? (suchPruef.Halten / start - 1) * 100 : 0, 2),
                schlussHalten = Math.Round(start > 0 ? (schlussPruef.Halten / start - 1) * 100 : 0, 2),
                suchTakte = suchPruef.Takte,
                schlussTakte = schlussPruef.Takte,
                einig = Math.Sign(Pct(suchPruef)) == Math.Sign(Pct(schlussPruef)),
            },
            warnung,
            // Was die Kurse selbst hergeben – und ob die Wahl daher kam
            analyse,
            abgeleitetGewonnen = beste.Abgeleitet,
            // Alle ausprobierten Einstellungen, damit man den Abstand zur zweitbesten sieht
            alle = ergebnisse.Select(x => new
            {
                name = x.Name, lernfenster = x.Lernfenster, episoden = x.Episoden, abgeleitet = x.Abgeleitet,
                weitblick = x.Weitblick > 0 ? x.Weitblick : BoersenQAgent.WeitblickFest,
                ertrag = Proz(x.Lauf.Endwert, start), rueckschlag = x.Lauf.Rueckschlag,
                handel = x.Lauf.Kaeufe + x.Lauf.Verkaeufe,
            }).ToList(),
        };
    }
}
