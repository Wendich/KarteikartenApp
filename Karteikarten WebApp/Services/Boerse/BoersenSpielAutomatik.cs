using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Automatik im Kauftraining: alle Stellschrauben einmal durchprobieren.
//
// ───── Was hier gesucht wird und was nicht ─────
// Nicht gesucht wird, was der Mensch entscheiden muss, weil es keine Frage des besseren Ertrags
// ist, sondern seiner Lage: **Zeitraum, Startguthaben und Einsatz**. Wer die suchen lässt,
// bekommt immer dieselbe Antwort – den Zeitraum, in dem der Kurs am besten lief, und den vollen
// Einsatz. Das ist keine Einstellung, das ist Rückspiegel.
//
// Der **Takt** ist der Grenzfall und wird auf Wunsch mitgesucht (siehe unten „Den Takt
// mitsuchen“). Er gehört nicht zum Rückspiegel: Ob ein Papier auf Tages- oder Wochenkerzen besser
// zu handeln ist, ist eine echte Frage und nicht dadurch beantwortet, dass man die Antwort kennt.
// Zugleich ist er keine freie Stellschraube wie die anderen, denn er entscheidet mit, wie viel
// Kursgeschichte es überhaupt gibt und wie oft Gebühr anfällt. Deshalb ist er ausgeschaltet
// voreingestellt und hat eine eigene Suchstufe.
//
// Gesucht wird das, wofür es keine gute Begründung von außen gibt:
//   • Notbremse (Verlustgrenze)   8 / 15 / 25 / 40 Prozent
//   • Verkaufsanteil            100 / 60 / 30 Prozent des Bestands je Verkauf
//   • Pause nach dem Ausstieg   keine / der aus den Kursen gemessene Vorschlag
//   • Kauffreude                  0 / 15 / 30 / 50
// Das sind 4 × 3 × 2 × 4 = 96 Einstellungen, in sinnvollen Schritten statt fein gekämmt. Feiner
// zu rastern wäre teurer und zugleich schlechter: Zwischen 15 und 17 Prozent Notbremse liegt kein
// Können, sondern Rauschen.
//
// Das Gedächtnis (Lernfenster und Episoden) steht nicht im Raster. Es wird zum Schluss gesucht –
// vom gewöhnlichen Kauftraining, das ohnehin alle Gedächtnisse durchprobiert. Im Raster läuft
// jede Einstellung mit zwei festen Gedächtnissen, dem mittleren und dem aus den Kursen
// abgeleiteten, und es zählt das bessere der beiden. So kostet eine Rasterzeile einen Lauf statt
// zwölf, und das Gedächtnis des Siegers wird trotzdem richtig gewählt.
//
// ───── Warum der Prüfteil ehrlich bleibt ─────
// Das ganze Raster läuft **nur auf dem Lernteil**. Der Prüfteil wird genau einmal angefasst: vom
// abschließenden Kauftraining mit der gefundenen Einstellung. Würde stattdessen nach dem
// besten Prüfteil gesucht, wäre dessen Zahl nichts mehr wert – man hätte 96-mal gewürfelt und die
// höchste Augenzahl als Können ausgegeben.
//
// ───── Den Takt mitsuchen ─────
// Auf Wunsch (Schalter „takte“) läuft die Suche in zwei Stufen, denn jeder Takt braucht eigene
// Kurse, eine eigene Analyse und eigene Q-Tabellen – alle sechs Takte mit dem vollen 96er-Raster
// wären knapp sechshundert Durchläufe.
//   Stufe 1: je Takt ein **grobes** Raster (Notbremse × Verkaufsanteil 100/60 × Pause ×
//            Kauffreude 0/30 = 32 Zeilen). Es entscheidet allein, welcher Takt gewinnt.
//   Stufe 2: auf dem Sieger-Takt das **volle** 96er-Raster, genau wie sonst auch.
// So kostet die Takt-Suche etwa das Dreifache eines gewöhnlichen Automatik-Laufs statt des
// Sechsfachen, und die Feinsuche findet trotzdem auf dem ganzen Raster statt.
//
// Verglichen werden nur Takte, die den gewählten Zeitraum wirklich abdecken. Im Stunden-Bereich
// reicht der Kursdienst nur rund zwei Jahre zurück; ein Stundentakt über fünf Jahre würde still
// auf zwei gekürzt und träte dann mit einem kürzeren, jüngeren Prüfteil an als der Tagestakt. Das
// wäre kein Vergleich, sondern ein Trick. Welche Takte deshalb draußen blieben, steht im Ergebnis.
//
// ───── Was die Automatik trotzdem nicht aus der Welt schafft ─────
// Wer 96 Einstellungen auf demselben Lernteil misst, findet auch dann die beste, wenn keine davon
// etwas taugt – irgendeine ist immer vorn. Deshalb stehen im Ergebnis der Abstand zum Mittelfeld
// und zum schlechtesten Lauf. Liegen alle dicht beieinander, war die Einstellung an diesem Papier
// gleichgültig, und der Sieger ist Glück. Das steht dann auch so da.
public partial class BoersenSpiel
{
    /// <summary>Notbremse in Prozent – von eng bis weit, in Schritten, die man auch erklären kann.</summary>
    private static double[] AutoVerlust => BoersenTief.Wahl<double[]>([8, 15, 25, 40], [5, 8, 11, 15, 20, 25, 40]);
    /// <summary>Wie viel Prozent des Bestands ein Verkauf umfasst: alles, gut die Hälfte, ein Drittel.</summary>
    private static readonly double[] AutoVerkaufAnteil = [100, 80, 60, 40, 25];
    /// <summary>Kauffreude (BoersenQAgent.Beste): aus, wenig, mittel, hoch.</summary>
    private static double[] AutoKaufFreude => BoersenTief.Wahl<double[]>([0, 15, 30, 50], [0, 8, 15, 22, 30, 50]);

    /// <summary>
    /// Auf so viele Stufen verteilt das Raster den Einsatz. Nicht die ganze Leiter 1–8: Jede
    /// Stufenzahl ändert den Betrag je Stufe und damit die Gebühr, also muss für jede neu gelernt
    /// werden – das ist die teuerste Spalte des Rasters. Vier Werte spannen den Bereich auf
    /// („alles auf einmal“ bis „in acht Portionen“), die Zwischenwerte sucht danach die Feinsuche
    /// des abschließenden Trainings.
    /// </summary>
    private static int[] AutoStufen => BoersenTief.Wahl<int[]>([1, 2, 4, 8], [1, 2, 3, 4, 6, 8]);
    /// <summary>Pause nach dem Ausstieg: keine, oder der aus den Kursen gemessene Vorschlag (-1).</summary>
    private static readonly int[] AutoPause = [0, -1];

    /// <summary>
    /// Die Takte, die bei eingeschalteter Takt-Suche gegeneinander antreten – dieselben sechs, die
    /// auch im Kauftraining zur Auswahl stehen (training.js, TAKTE).
    /// </summary>
    /// <summary>
    /// Die volle Takt-Leiter, die die Automatik durchprobiert – von zehn Minuten bis zum Monat.
    /// Welche davon antreten, entscheidet der Zeitraum: Der Kursdienst gibt Minutenkerzen nur
    /// 55 Tage weit zurück und Stundenkerzen 700 Tage; alles darüber fällt von selbst heraus.
    /// Bei einem Fünfjahreslauf bleiben also die Tagesstufen übrig, bei einem Monatslauf alle.
    /// <para>
    /// Die Zwischenstufen sind der Grund, warum sich die Leiter lohnt: Zwischen Stunde und Tag
    /// lagen vorher nur 4h und 12h, zwischen Tag und Woche nur 2d. Und ein feinerer Takt ist
    /// nach der Monte-Carlo-Probe in <c>benchmarks/03</c> die <b>einzige</b> Stellschraube, die
    /// den Prüfteil wirklich verlässlicher macht – er bringt mehr Takte in den Lernteil, und das
    /// Rauschen fällt mit der Wurzel aus deren Zahl. Dagegen steht die Gebühr: Jeder zusätzliche
    /// Handel kostet, und feine Takte handeln viel. Welche Seite überwiegt, entscheidet die Suche.
    /// </para>
    /// </summary>
    /// <summary>
    /// Die Takt-Leiter der Automatik: <b>jede halbe Stunde von 0,5 bis 18,5</b>, danach die
    /// Tagesstufen bis zum Monat.
    ///
    /// <para>Ganze Stunden stehen als Stundenschlüssel da („3h“), halbe als Minuten („210m“).
    /// Das ist kein Schönheitsfehler, sondern ein Unterschied in den Kursen: Ganze Stunden
    /// bündelt der Dienst aus <b>Stundenkerzen</b> und liefert damit <b>700 Tage</b> Verlauf,
    /// halbe nur aus <b>Viertelstundenkerzen</b> und damit bloß <b>55 Tage</b>. Ein halbstündiger
    /// Takt lässt sich also nur auf kurzen Zeiträumen überhaupt prüfen.</para>
    ///
    /// <para>Welche Stufen antreten, entscheidet deshalb der Zeitraum von selbst: Bei einem
    /// Jahreslauf bleiben die ganzen Stunden und die Tagesstufen übrig, bei einem Monatslauf
    /// alle. Was herausfällt, steht hinterher unter „ausgelassen“ – mit Grund.</para>
    ///
    /// <para>Dass sich die Mühe lohnt, steht in <c>benchmarks/03</c>: Ein feinerer Takt ist die
    /// einzige Stellschraube, die den Prüfteil wirklich verlässlicher macht, weil er mehr Takte
    /// in den Lernteil bringt und das Rauschen mit deren Wurzel fällt. Dagegen steht die Gebühr –
    /// feine Takte handeln viel, und jeder Handel kostet. Welche Seite überwiegt, entscheidet
    /// die Suche, nicht die Vermutung.</para>
    /// </summary>
    private static readonly string[] AutoTakte =
    [
        "30m", "1h", "90m", "2h", "150m", "3h",
        "210m", "4h", "270m", "5h", "330m", "6h",
        "390m", "7h", "450m", "8h", "510m", "9h",
        "570m", "10h", "630m", "11h", "690m", "12h",
        "750m", "13h", "810m", "14h", "870m", "15h",
        "930m", "16h", "990m", "17h", "1050m", "18h",
        "1110m",
        "1d", "2d", "3d", "4d", "5d", "1wk", "10d", "14d", "21d", "1mo",
    ];
    /// <summary>
    /// Nur aus diesem Takt lässt sich eine Einstellung in einen echten Agenten übernehmen – der
    /// schaut im Spiel einmal am Tag nach (training.js, TAKT_UEBERNEHMBAR).
    /// </summary>
    private const string TrainingTaktUebernehmbar = "1d";
    /// <summary>Grobes Raster für Stufe 1 der Takt-Suche: nur die äußeren Werte, 32 statt 96 Zeilen.</summary>
    private static readonly double[] AutoGrobVerkaufAnteil = [100, 60];
    /// <summary>Grobes Raster für Stufe 1 der Takt-Suche.</summary>
    private static readonly double[] AutoGrobKaufFreude = [0, 30];

    /// <summary>Eine Zeile der Takt-Vorrunde: das beste Ergebnis, das dieser Takt grob erreicht hat.</summary>
    private sealed record AutoTaktZeile(
        string Takt, string Name, double Ertrag, int Handel, int Takte, double Tage, int Zeilen);

    /// <summary>Eine Zeile des Rasters.</summary>
    private sealed record AutoZeile(
        double Verlust, double VerkaufAnteil, int PauseEin, int PauseTakte, double KaufFreude,
        double Endwert, double Ertrag, int Handel, string Gedaechtnis, int Stufen = TrainingStufen);

    /// <summary>
    /// Alles, was ein Raster in einem bestimmten Takt braucht: die Kurse, die Kurs-Analyse und die
    /// zwei Gedächtnisse, mit denen jede Rasterzeile läuft.
    /// </summary>
    private sealed record AutoGrundlage(
        BoersenTakt.Info Takt, List<Kerze> Kerzen, BoersenMeta Meta, int Beginn, int Grenze,
        string? Hinweis, BoersenGrundlage Grundzahlen, BoersenKursAnalyse.Ergebnis Analyse,
        List<(string Name, int Lernfenster, int Episoden)> Gedaechtnisse)
    {
        /// <summary>
        /// Die gelernten Tabellen, einmal je Gedächtnis und Einsatzhöhe.
        ///
        /// <para><b>Warum das so viel ausmacht.</b> Das Raster hatte 640 Zeilen, und für jede
        /// einzelne wurde von vorn gelernt – das Lernen ist mit Abstand der teuerste Teil. Dabei
        /// hängen die Tabellen nur an zwei Dingen: am Gedächtnis und an der Gebühr, und die
        /// Gebühr hängt allein am Betrag je Stufe. Notbremse, Verkaufsanteil, Pause und
        /// Kauffreude ändern an der Gebühr <b>nichts</b> – sie greifen erst beim Spielen, auf
        /// fertigen Tabellen.</para>
        ///
        /// <para>Von den 640 Zeilen × 9 Gedächtnissen = 5.760 Lernläufen bleiben damit
        /// 4 Einsatzhöhen × 9 Gedächtnisse = <b>36</b>. Der Rest sind reine Durchläufe. Es fällt
        /// nichts weg und es wird nichts ungenauer; es wird nur nicht mehr 160-mal dasselbe
        /// gerechnet.</para>
        /// </summary>
        private readonly ConcurrentDictionary<(int, int, long), Lazy<(int Ab, BoersenQModell Modell)[]>> _tabellen = new();

        public (int Ab, BoersenQModell Modell)[] Tabellen(BoersenStand s, BoersenQLernen q, double einsatz) =>
            _tabellen.GetOrAdd((q.Lernfenster, q.Episoden, (long)Math.Round(einsatz * 100)), _ => new(() =>
                BoersenQAgent.Mitschieben(Kerzen, Grundzahlen, Beginn, Grenze, q,
                    GebuehrAnteil(s, einsatz),
                    BoersenQAgent.NeuAlle(q.NeuAlle, Grenze - Beginn, Takt.MaxLernen)))).Value;

        /// <summary>Wie viele Tage der handelbare Teil wirklich umfasst – zum Vergleich der Takte.</summary>
        public double Tage => Kerzen.Count > Beginn
            ? (Kerzen[^1].Ts - Kerzen[Beginn].Ts) / 86400.0
            : 0;
    }

    /// <summary>Kurse, Analyse und Gedächtnisse für einen Takt holen.</summary>
    private async Task<AutoGrundlage> AutoGrundlageAsync(
        BoersenStand s, string sym, double jahre, BoersenTakt.Info takt, double einsatz)
    {
        var kandidatenListe = TrainingListe(takt);
        var (kerzen, meta, beginn, grenze, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, kandidatenListe.Max(k => k.Lernfenster));
        var grund = BoersenQAgent.Grundlagen(kerzen, messBis: grenze);
        var analyse = BoersenKursAnalyse.Rechnen(kerzen, beginn, grenze, takt,
            Gebuehr(s, einsatz) / Math.Max(1, einsatz), einsatz, s.Settings.FeeFixed, s.Settings.FeePct);

        // ── Die zwei Gedächtnisse, mit denen das Raster läuft ──
        var mitte = kandidatenListe[kandidatenListe.Length / 2];
        var gedaechtnisse = new List<(string Name, int Lernfenster, int Episoden)>
        {
            (mitte.Name, mitte.Lernfenster, mitte.Episoden),
        };
        if (analyse.Lernfenster > 0)
        {
            var (unten, oben) = takt.Tagesliste ? (80, 500) : (400, 3000);
            var lf = Math.Clamp(analyse.Lernfenster, unten, oben);
            if (lf != mitte.Lernfenster)
                gedaechtnisse.Add(("aus den Kursen abgeleitet", lf, analyse.Episoden));
        }
        return new AutoGrundlage(takt, kerzen, meta, beginn, grenze, hinweis, grund, analyse, gedaechtnisse);
    }

    /// <summary>
    /// Ein Raster durchrechnen – alle Kombinationen der übergebenen Spalten, je Zeile das bessere
    /// der zwei Gedächtnisse. Läuft ausschließlich auf dem Lernteil.
    /// </summary>
    private AutoZeile[] AutoRaster(BoersenStand s, AutoGrundlage g, double start, double einsatz,
        int stufen, double[] verkaufAnteile, double[] kaufFreuden, string grundprofil, int[] stufenZahlen, Action<double>? melden = null)
    {
        // Schlägt die Kurs-Analyse gar keine Pause vor, wären „keine“ und „aus den Kursen“ dasselbe –
        // dann bleibt nur eine der beiden Spalten übrig, statt jede Zeile doppelt zu rechnen.
        var pausen = g.Analyse.PauseTakte > 0 ? AutoPause : [0];
        var raster = (from v in AutoVerlust
                      from va in verkaufAnteile
                      from p in pausen
                      from kf in kaufFreuden
                      from st in stufenZahlen
                      select (Verlust: v, VerkaufAnteil: va, PauseEin: p, KaufFreude: kf,
                              Stufen: st)).ToArray();

        var zeilen = new AutoZeile[raster.Length];
        var getan = 0;
        // Gleiche Deckelung wie überall sonst: Ein Knopfdruck darf nicht den ganzen Server belegen.
        Parallel.For(0, raster.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, idx =>
        {
            var r = raster[idx];
            var pause = r.PauseEin < 0 ? g.Analyse.PauseTakte : r.PauseEin;
            AutoZeile? beste = null;
            foreach (var ged in g.Gedaechtnisse)
            {
                var q = new BoersenQLernen { Lernfenster = ged.Lernfenster, Episoden = ged.Episoden, NeuAlle = 20 };
                // Der Gesamteinsatz bleibt gleich, nur seine Aufteilung ändert sich: Zwei Stufen
                // heißen doppelt so große Stufen. Sonst verglichen wir Beträge statt Aufteilungen.
                var jeStufe = Math.Round(einsatz * stufen / (double)r.Stufen, 2);
                // Die Tabellen kommen aus dem Zwischenspeicher: Sie hängen nur am Gedächtnis und
                // an der Einsatzhöhe, nicht an Notbremse, Verkaufsanteil, Pause oder Kauffreude.
                // Ohne das lernte die Automatik 160-mal dasselbe.
                var lauf = TrainingSpielen(s, g.Kerzen, g.Beginn, g.Grenze, q, start, jeStufe, r.Stufen, r.Verlust,
                    g.Meta.Type ?? "", g.Takt.MaxLernen, r.VerkaufAnteil, g.Grundzahlen, pause,
                    g.Analyse.DipTakte, r.KaufFreude, g.Tabellen(s, q, jeStufe), stufenProfil: grundprofil);
                if (beste is null || lauf.Endwert > beste.Endwert)
                    beste = new AutoZeile(r.Verlust, r.VerkaufAnteil, r.PauseEin, pause, r.KaufFreude,
                        lauf.Endwert, start > 0 ? (lauf.Endwert / start - 1) * 100 : 0,
                        lauf.Kaeufe + lauf.Verkaeufe, ged.Name, r.Stufen);
            }
            zeilen[idx] = beste!;
            melden?.Invoke((double)Interlocked.Increment(ref getan) / raster.Length);
        });
        return zeilen;
    }

    /// <summary>
    /// Automatik: probiert die Stellschrauben des Kauftrainings einmal durch und rechnet dann
    /// mit der besten Einstellung ein gewöhnliches Kauftraining – dessen Prüfteil ist die
    /// ehrliche Zahl. Zeitraum, Takt, Startguthaben und Einsatz kommen unverändert vom Nutzer.
    /// Verändert nichts am Depot.
    /// </summary>
    public async Task<object> TrainingAutomatikAsync(string nutzer, JsonObject d)
    {
        BoersenGrundwissen.Lesen(d);
        BoersenKi.Lesen(d);
        BoersenBremse.Lesen(d);
        EigeneStufen(d);
        var eigen = d["stufenBetraege"] is JsonArray ? Text(d, "stufenEigen") : null;
        // Feste Kauffreude und gewünschte Handelsquote gelten schon im Raster, sonst siegte dort etwas Unpassendes.
        var wunsch = StellungLesen(d);
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));

        // ── Die vier Vorgaben des Nutzers: unverändert übernommen, nur geprüft ──
        var start = Pflicht(d["start"], "Startguthaben");
        if (start is < 100 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
        var gesamt = Pflicht(d["einsatz"], "Einsatz");
        if (gesamt < 4 || gesamt > start)
            throw new BoersenFehler("Der Einsatz muss mindestens 4 betragen und darf das Startguthaben nicht übersteigen");
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        var takteSuchen = d["takte"]?.GetValue<bool>() ?? false;

        // Sofort einen Stand anlegen, noch vor dem ersten Kursabruf. Ohne das meldete die
        // Automatik erst bei „Takte durchprobieren“ etwas – und ohne Takt-Suche über den ganzen
        // Lauf überhaupt nichts, weil Abschnitt() ohne vorhandenen Stand früher ausstieg.
        BoersenFortschritt.Fertig(nutzer);   // ein abgebrochener Lauf davor soll den Balken nicht verschieben
        BoersenFortschritt.Starten(nutzer, 1, "Automatik", "Kurse holen", bis: 1);

        // Bei eigenen Beträgen oder fester Zahl steht sie fest, sonst ist 4 nur der Ausgangspunkt der Suche.
        var stufen = wunsch.StufenFest || wunsch.ZahlFest ? wunsch.Stufen : 4;
        // Das Raster sucht nur mit dem Geld des Lerners; das Abschlusstraining zieht den Grundstock selbst ab.
        var (startGanz, gesamtGanz, frei) = (start, gesamt, 1 - GrundstockLesen(d));
        start *= frei;
        gesamt *= frei;
        var einsatz = Math.Round(gesamt / stufen, 2);
        if (einsatz < 1) throw new BoersenFehler("Der Einsatz ist zu klein – mindestens 4 je Training");

        // ── Stufe 1, nur auf Wunsch: welcher Takt? ──
        // Je Takt ein grobes Raster; verglichen wird der beste Lauf. Der gewählte Takt ist immer
        // dabei, die übrigen nur, wenn der Kursdienst in ihnen den ganzen Zeitraum hergibt.
        var taktZeilen = new List<AutoTaktZeile>();
        // Hinweise aus der Takt-Suche. Eigene Liste, weil die allgemeine erst weiter unten
        // entsteht – sie wird dort angehängt.
        var taktHinweise = new List<string>();
        var ausgelassen = new List<string>();
        AutoGrundlage? grundlage = null;

        if (takteSuchen)
        {
            var kandidaten = new List<BoersenTakt.Info> { takt };
            foreach (var schluessel in AutoTakte)
            {
                // Abgefangen, obwohl die Liste fest im Code steht: Ein einziger Eintrag, den der
                // Taktleser nicht versteht, hat hier schon einmal die ganze Takt-Suche
                // abgebrochen, statt bloß sich selbst auszulassen. Die Liste wächst, der Leser
                // ändert sich – das darf nie wieder den ganzen Lauf kosten.
                BoersenTakt.Info info;
                try { info = BoersenTakt.Lesen(schluessel); }
                catch (BoersenFehler f) { ausgelassen.Add($"{schluessel} ({f.Message})"); continue; }
                if (info.Schluessel == takt.Schluessel) continue;
                // Reicht der Kursdienst in diesem Takt nicht über den ganzen Zeitraum, träte er mit
                // einem kürzeren, jüngeren Prüfteil an. Das wäre kein Vergleich, sondern ein Trick.
                if (jahre * 365 + 30 > info.MaxTageZurueck)
                    ausgelassen.Add(info.Name);
                else
                    kandidaten.Add(info);
            }

            var kandidatenLaeufe = new List<(AutoGrundlage G, double Ertrag, string Schluessel, int Takte, double Quote)>();
            var vorgabeTakt = takt.Schluessel;
            BoersenFortschritt.Starten(nutzer, kandidaten.Count, "Takte durchprobieren", bis: 20);
            foreach (var k in kandidaten)
            {
                if (kandidatenLaeufe.Count > 0 && BoersenFortschritt.SollEnden(nutzer)) { ausgelassen.Add($"{k.Name} (nicht mehr probiert, du wolltest zum Ende kommen)"); continue; }
                AutoGrundlage g;
                try
                {
                    g = await AutoGrundlageAsync(s, sym, jahre, k, einsatz);
                }
                catch (BoersenFehler f)
                {
                    // Zu wenige Kurse in diesem Takt: überspringen, nicht den ganzen Lauf abbrechen.
                    ausgelassen.Add($"{k.Name} ({f.Message})");
                    BoersenFortschritt.Schritt(nutzer, $"Takt {k.Name} ausgelassen");
                    continue;
                }
                var grob = AutoRaster(s, g, start, einsatz, stufen, AutoGrobVerkaufAnteil, wunsch.Freuden(AutoGrobKaufFreude), wunsch.Grundprofil, wunsch.Zahlen(AutoStufen));
                var top = grob.OrderBy(z => wunsch.Fern(TrainingStellung.Quote(z.Handel, g.Grenze - g.Beginn))).ThenByDescending(z => z.Endwert).First();
                taktZeilen.Add(new AutoTaktZeile(k.Schluessel, k.Name, top.Ertrag, top.Handel,
                    g.Kerzen.Count - g.Beginn, Math.Round(g.Tage), grob.Length));
                kandidatenLaeufe.Add((g, top.Ertrag, k.Schluessel, g.Kerzen.Count - g.Beginn, TrainingStellung.Quote(top.Handel, g.Grenze - g.Beginn)));
                BoersenFortschritt.Schritt(nutzer, $"Takt {k.Name} gerechnet");
            }
            if (kandidatenLaeufe.Count == 0)
                throw new BoersenFehler("In keinem der Takte gab es genug Kurse für eine Suche");

            // ── Auch die Takt-Wahl geht durch die Rauschmarge ──
            // Bisher gewann schlicht der höchste Ertrag. Das ist genau die naive Regel, die in
            // benchmarks/02 am schlechtesten abschneidet – und mit zwei Dutzend Takten statt
            // sechs wiegt sie schwerer, nicht leichter.
            //
            // Die Abweichung hat hier zwei Teile. Erstens der eingestellte Takt: Er wurde nicht
            // aus zwei Dutzend gefischt, also gewinnt er bei Gleichstand. Zweitens – und das ist
            // das Eigentliche – wie viele Takte der Lernteil hergibt: Ein Ergebnis aus 3000
            // Takten ist verlässlicher gemessen als eines aus 300, und bei gleichem Ertrag
            // gewinnt die besser gemessene Zahl. Das Rauschen fällt mit ihrer Wurzel.
            // ── Erst die Takte aussortieren, in denen der Stoff nicht reicht ──
            // Der Wurzel-Abzug unten ist ein Abzug und kein Veto, und das genügt hier nicht:
            // BoersenWahl.Waehlen behält nur Kandidaten im Umkreis einer Marge um den BESTEN
            // Ertrag, und die liegt bei rund 1,5 Prozentpunkten. Ein überangepasster Tagestakt mit
            // +90 Prozent Lernteil schlägt damit einen Stundentakt mit +20 Prozent, ehe der Abzug
            // überhaupt zum Zug kommt – der Abzug entscheidet nur noch zwischen Gleichauf-Läufen.
            //
            // Genau das war am 25.12.2026 im DAX-40-Lauf zu sehen: durchweg Tages- bis Wochentakte,
            // Lernteile von +50 bis +93 Prozent, Prüfteile um null, und 34 bis 169 Takte im
            // Prüfteil. Mit 360 Fächern in der Q-Tabelle (BoersenQAgent.Lagen) war das weniger als
            // eine Beobachtung je Fach.
            //
            // Deshalb hier eine harte Untergrenze VOR der Wahl. 1500 Takte im nutzbaren Bereich
            // sind rund 1000 im Lernteil, also etwa drei Beobachtungen je möglichem Fach – ein
            // Faustwert, und bewusst keine genauere Zahl: Wie ungleich der Markt die Fächer
            // besucht, weiß man vorher nicht.
            //
            // Es ist eine VORAUSWAHL, kein Verbot: Gibt kein einziger Kandidat so viel her (etwa
            // fünf Jahre im Tagestakt), wird wie bisher unter allen gewählt. Lieber der am besten
            // belegte von lauter dünnen als gar keiner – die Datenlage-Tafel im Ergebnis sagt dann
            // ohnehin, woran man ist.
            const int StoffUntergrenze = 1500;
            var reichhaltig = kandidatenLaeufe.Where(x => x.Takte >= StoffUntergrenze).ToList();
            var auswahl = reichhaltig.Count > 0 ? reichhaltig : kandidatenLaeufe;
            if (reichhaltig.Count > 0 && reichhaltig.Count < kandidatenLaeufe.Count)
                taktHinweise.Add($"{kandidatenLaeufe.Count - reichhaltig.Count} von "
                    + $"{kandidatenLaeufe.Count} Takten kamen nicht in die engere Wahl: Sie geben "
                    + $"weniger als {StoffUntergrenze} Takte her, und damit hat die Q-Tabelle mit "
                    + $"{BoersenQAgent.LagenMoeglich(BoersenTief.An)} Fächern zu wenig zu lernen. Ein hoher Lernteil wäre "
                    + "dort auswendig gelernt, nicht gelernt.");
            else if (reichhaltig.Count == 0)
                taktHinweise.Add($"Kein Takt gibt {StoffUntergrenze} Takte her – bei "
                    + $"{BoersenQAgent.LagenMoeglich(BoersenTief.An)} Fächern in der Q-Tabelle ist das für alle zu wenig. "
                    + "Gewählt wurde trotzdem der beste; nimm einen längeren Zeitraum oder einen "
                    + "feineren Takt. Achtung: Ab zwei Jahren fallen die feinen Takte heraus, weil "
                    + "der Kursdienst sie nicht so weit zurück liefert.");

            var meisteTakte = auswahl.Max(x => x.Takte);
            var gewinnerTakt = BoersenWahl.Waehlen(wunsch.Nah(auswahl, x => x.Quote), x => x.Ertrag, x =>
                (x.Schluessel == vorgabeTakt ? 0 : 1)
                + (meisteTakte > 0 ? 1 - Math.Sqrt((double)x.Takte / meisteTakte) : 0));
            grundlage = gewinnerTakt.G;
            takt = grundlage.Takt;
            taktZeilen = [.. taktZeilen.OrderByDescending(z => z.Ertrag)];
        }

        // ── Stufe 2: das volle Raster auf dem gewählten (oder gefundenen) Takt ──
        BoersenFortschritt.Abschnitt(nutzer, 2, "Raster rechnen", bis: 25);
        grundlage ??= await AutoGrundlageAsync(s, sym, jahre, takt, einsatz);
        BoersenFortschritt.Schritt(nutzer, "Kurse und Gedächtnisse geladen");
        var analyse = grundlage.Analyse;
        var gedaechtnisse = grundlage.Gedaechtnisse;
        var hinweis = grundlage.Hinweis;

        var zeilen = AutoRaster(s, grundlage, start, einsatz, stufen, AutoVerkaufAnteil, wunsch.Freuden(AutoKaufFreude), wunsch.Grundprofil, wunsch.Zahlen(AutoStufen),
            x => BoersenFortschritt.Teil(nutzer, x, "Raster rechnen"));
        BoersenFortschritt.Schritt(nutzer, "Raster durchgerechnet – jetzt das Kauftraining");

        var sortiert = zeilen.OrderBy(z => wunsch.Fern(TrainingStellung.Quote(z.Handel, grundlage.Grenze - grundlage.Beginn))).ThenByDescending(z => z.Endwert).ToArray();
        var sieger = sortiert[0];

        // ── Das abschließende Kauftraining: dieselbe Rechnung wie von Hand ──
        // Es sucht sich sein Gedächtnis selbst (charakter „auto“) und fasst den Prüfteil genau
        // einmal an. Dessen Zahl ist die einzige, die hier etwas über die Zukunft sagt.
        var dNeu = new JsonObject
        {
            ["symbol"] = sym,
            ["start"] = startGanz,
            ["einsatz"] = gesamtGanz,
            ["jahre"] = jahre,
            ["takt"] = takt.Schluessel,
            ["charakter"] = "auto",
            ["verlust"] = sieger.Verlust,
            ["verkaufAnteil"] = sieger.VerkaufAnteil,
            ["pause"] = (double)sieger.PauseEin,   // Zahl() liest nur double, eine int-Zahl gälte als „keine Zahl“
            ["kauffreude"] = sieger.KaufFreude,
            // Auch die gefundene Stufenzahl – sonst rechnete das Abschlusstraining mit vier,
            // obwohl das Raster eine andere Aufteilung vorn sah.
            ["stufen"] = (double)sieger.Stufen,
        };
        FreudeUndQuoteWeiter(d, dNeu);
        if (eigen is not null) dNeu["stufenBetraege"] = d["stufenBetraege"]!.DeepClone();
        var training = await TrainingAsync(nutzer, dNeu);

        // ── Wie weit liegt der Sieger überhaupt vorn? ──
        var mittelfeld = sortiert[sortiert.Length / 2].Ertrag;
        var schlechtester = sortiert[^1].Ertrag;
        var abstand = sieger.Ertrag - mittelfeld;
        var ohneHandel = sortiert.Count(z => z.Handel == 0);

        // Die Hinweise aus der Takt-Suche stehen voran: Welcher Takt gewählt wurde und warum
        // welche ausgeschieden sind, gehört vor alles, was danach auf diesem Takt gerechnet wurde.
        var hinweise = new List<string>(taktHinweise);
        if (hinweis is not null) hinweise.Add(hinweis);
        hinweise.Add($"Durchprobiert wurden {zeilen.Length} Einstellungen auf dem Lernteil – Notbremse, "
            + "Verkaufsanteil, Pause und Kauffreude in allen Kombinationen. Zeitraum, Startguthaben "
            + "und Einsatz blieben, wie du sie eingestellt hast: Die ließe man besser nicht suchen, weil "
            + "dabei immer dasselbe herauskäme – der Zeitraum, in dem der Kurs am besten lief, und der "
            + "volle Einsatz.");

        if (takteSuchen)
        {
            var grobZeilen = taktZeilen.Count > 0 ? taktZeilen[0].Zeilen : 0;
            hinweise.Add($"Der Takt wurde mitgesucht: {taktZeilen.Count} Takte traten zuerst mit je "
                + $"{grobZeilen} groben Einstellungen gegeneinander an, und auf dem Sieger „{takt.Name}“ "
                + $"lief danach das volle Raster mit {zeilen.Length} Einstellungen.");
            if (ausgelassen.Count > 0)
                hinweise.Add($"Nicht angetreten sind: {string.Join(", ", ausgelassen)}. Im Stunden-Bereich "
                    + "reicht der Kursdienst nur rund zwei Jahre zurück – diese Takte hätten einen kürzeren, "
                    + "jüngeren Prüfteil gehabt als die übrigen und wären damit nicht vergleichbar gewesen. "
                    + "Wer sie mitsuchen lassen will, stellt den Zeitraum auf zwei Jahre oder weniger.");
            if (taktZeilen.Count > 1)
            {
                var vorn = taktZeilen[0];
                var dahinter = taktZeilen[1];
                hinweise.Add(Math.Abs(vorn.Ertrag - dahinter.Ertrag) < 0.5
                    ? $"„{vorn.Name}“ liegt nur {Fmt(vorn.Ertrag - dahinter.Ertrag, 1)} Prozentpunkte vor "
                      + $"„{dahinter.Name}“. Der Takt war an diesem Papier also kaum entscheidend – nimm "
                      + "ruhig den, der dir lieber ist."
                    : $"„{vorn.Name}“ liegt {Fmt(vorn.Ertrag - dahinter.Ertrag, 1)} Prozentpunkte vor "
                      + $"„{dahinter.Name}“ – in der groben Vorrunde, auf dem Lernteil.");
            }
            if (takt.Schluessel != TrainingTaktUebernehmbar)
                hinweise.Add($"Vorsicht beim Übernehmen: Ein echter Agent im Spiel schaut einmal am Tag "
                    + $"nach. Eine im Takt „{takt.Name}“ gefundene Einstellung lässt sich deshalb nicht "
                    + "eins zu eins in einen Agenten übernehmen – sie sagt nur, wie dieses Papier auf "
                    + "diesem Takt zu handeln wäre.");
        }
        if (ohneHandel == zeilen.Length)
            hinweise.Add("In keiner einzigen dieser Einstellungen wurde gehandelt. Dann sagt der Sieger "
                + "nichts – alle Zahlen sind dasselbe unangetastete Startguthaben. Nimm einen gröberen "
                + "Takt oder einen größeren Einsatz, damit die Gebühr nicht jeden Handel auffrisst.");
        else if (ohneHandel > zeilen.Length / 2)
            hinweise.Add($"In {ohneHandel} der {zeilen.Length} Einstellungen wurde gar nicht gehandelt – "
                + "die Gebühr ist für diesen Takt und diesen Einsatz zu groß. Die übrigen entscheiden "
                + "das Rennen also unter sich.");
        if (Math.Abs(abstand) < 0.5)
            hinweise.Add($"Der Sieger liegt nur {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld. An "
                + "diesem Papier ist die Einstellung also fast gleichgültig, und welche vorn steht, ist "
                + "eher Glück als Können – nimm ruhig die einfachste.");
        else
            hinweise.Add($"Der Sieger liegt {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld und "
                + $"{Fmt(sieger.Ertrag - schlechtester, 1)} vor dem schlechtesten Lauf.");
        hinweise.Add($"Gesucht wurde allein auf dem Lernteil. Wer {zeilen.Length} Einstellungen auf denselben Kursen "
            + "misst, findet auch dann eine beste, wenn keine taugt – deshalb zählt unten nur der "
            + "Prüfteil, und der wurde genau einmal angefasst.");

        return new
        {
            art = "automatik",
            automatik = new
            {
                versuche = zeilen.Length,
                gedaechtnisse = gedaechtnisse.Count,
                takteGesucht = takteSuchen,
                takt = takt.Schluessel,
                taktName = takt.Name,
                takte = taktZeilen.Select(z => new
                {
                    takt = z.Takt, name = z.Name, ertrag = z.Ertrag,
                    handel = z.Handel, takteZahl = z.Takte, tage = z.Tage,
                }),
                ausgelassen,
                ohneHandel,
                mittelfeld,
                schlechtester,
                pauseVorschlag = analyse.PauseTakte,
                gewaehlt = new
                {
                    verlust = sieger.Verlust,
                    verkaufAnteil = sieger.VerkaufAnteil,
                    pause = sieger.PauseEin,
                    pauseTakte = sieger.PauseTakte,
                    kauffreude = sieger.KaufFreude,
                    ertrag = sieger.Ertrag,
                    handel = sieger.Handel,
                    gedaechtnis = sieger.Gedaechtnis,
                },
                liste = sortiert.Select(z => new
                {
                    verlust = z.Verlust,
                    verkaufAnteil = z.VerkaufAnteil,
                    pause = z.PauseEin,
                    pauseTakte = z.PauseTakte,
                    kauffreude = z.KaufFreude,
                    ertrag = z.Ertrag,
                    handel = z.Handel,
                    gedaechtnis = z.Gedaechtnis,
                }),
                hinweise,
            },
            training,
        };
    }

    /// <summary>Eine Zeile des Korb-Rasters – wie <see cref="AutoZeile"/>, dazu die Umschichtung.</summary>
    private sealed record AutoKorbZeile(
        double Verlust, double VerkaufAnteil, int PauseEin, int PauseTakte, double KaufFreude,
        double Endwert, double Ertrag, int Handel, string Umschichtung, string UmschichtungId,
        int Stufen = TrainingStufen);

    /// <summary>
    /// Automatik für den Korb: dasselbe Raster wie beim einzelnen Wertpapier, nur dass in jeder
    /// Zeile zusätzlich die vier Umschichtungen gegeneinander antreten und die beste zählt.
    ///
    /// <para><b>Warum das überhaupt bezahlbar ist.</b> Das Teure am Korb sind die Q-Tabellen, und
    /// die hängen von keiner einzigen Stellschraube ab – nur vom Papier und vom Gedächtnis.
    /// Deshalb werden sie <b>einmal</b> gelernt (<see cref="KorbLernen"/>) und danach von allen
    /// Rasterzeilen mitbenutzt; jede Zeile ist dann nur noch Durchspielen. Zusätzlich läuft das
    /// Raster mit zwei Gedächtnissen je Papier statt mit allen (<c>knapp</c>). Trotzdem ist es ein
    /// Mehrfaches des einzelnen Papiers – der Hinweis daneben sagt das auch.</para>
    ///
    /// <para>Gesucht werden wie beim einzelnen Papier <b>nur</b> Notbremse, Verkaufsanteil, Pause
    /// und Kauffreude. Zeitraum, Takt, Startguthaben und Einsatz kommen unverändert vom Nutzer.
    /// Verändert nichts am Depot.</para>
    /// </summary>
    public async Task<object> KorbAutomatikAsync(string nutzer, JsonObject d)
    {
        BoersenGrundwissen.Lesen(d);
        EigeneStufen(d);
        var eigen = d["stufenBetraege"] is JsonArray ? Text(d, "stufenEigen") : null;
        // Feste Kauffreude und gewünschte Handelsquote gelten schon im Raster, sonst siegte dort etwas Unpassendes.
        var wunsch = StellungLesen(d);
        BoersenFortschritt.Fertig(nutzer);
        BoersenFortschritt.Starten(nutzer, 3, "Automatik", "Kurse holen", bis: 30);
        var g = await KorbLadenAsync(nutzer, d);
        BoersenFortschritt.Schritt(nutzer, "Gedächtnisse lernen");

        // Einmal lernen, für genau die Gedächtnisse, die das Raster danach benutzt.
        KorbLernen(g, "ausgewogen", knapp: true);

        // Die Pause schlägt die Kurs-Analyse je Papier vor; für den Korb zählt der größte
        // Vorschlag – er gilt dann für alle, so wie beim Training von Hand auch.
        var pauseVorschlag = g.Papiere.Max(x => x.Analyse.PauseTakte);
        var pausen = pauseVorschlag > 0 ? AutoPause : [0];

        // Jede Rasterzeile kostet beim Korb so viel wie Papiere darin sind – bei sechs Papieren wäre
        // das volle Raster das Sechsfache des einzelnen Wertpapiers, und der Knopfdruck liefe in die
        // Zeitüberschreitung, statt ein Ergebnis zu liefern. Deshalb wird das Raster mit jedem Papier
        // dünner: zuerst fällt die Kauffreude auf zwei Stufen, dann der Verkaufsanteil. Beides sind
        // die Stellschrauben, die in der Messung am wenigsten ausmachen; Notbremse und Pause bleiben
        // vollständig. So bleibt die Rechenzeit ungefähr die eines einzelnen Papiers.
        // ── Die Kauffreude wird wieder vollständig durchprobiert ──
        // Sie war ab drei Papieren auf 0 und 30 gekürzt, weil das Raster damals noch zusätzlich
        // über vier Verlustgrenzen und zwei Verkaufsanteile lief – das waren 32 Zeilen, jede mit
        // allen Papieren und allen vier Umschichtungen. Seit Verlustgrenze und Verkaufsanteil in
        // der Feinsuche stecken, besteht das Raster nur noch aus Pause und Kauffreude; vollständig
        // sind das acht Zeilen statt zweiunddreißig. Es ist also nicht nur wieder bezahlbar,
        // sondern billiger als vorher.
        var kaufFreuden = wunsch.Freuden(AutoKaufFreude);

        // ── Die Feinsuche läuft jetzt in jeder Rasterzeile mit ──
        // Damit sucht jede Zeile ihre eigene Notbremse (sieben Weiten, beide Formen), ihren
        // Verkaufsanteil, ihr Stufenprofil und ihre Einsatzhöhe. Erst das macht den Vergleich
        // zwischen den Zeilen fair: Vorher konnte eine Pause schon deshalb gewinnen, weil ihr
        // zufällig die passendere Bremse zugeteilt war.
        //
        // Die Folge: Verlustgrenze und Verkaufsanteil dürfen nicht mehr im äußeren Raster stehen.
        // Die Feinsuche überschreibt beide – alle vier Verlustgrenzen einer Pause kämen auf
        // dasselbe Ergebnis, das Raster wäre achtmal so lang und seine Spalten sagten nichts mehr.
        // Übrig bleiben die beiden Stellschrauben, die die Feinsuche NICHT anfasst: Pause und
        // Kauffreude. Was in den Spalten „Notbremse“ und „Verkaufsanteil“ steht, ist deshalb das
        // Gefundene, nicht das Eingestellte.
        var startVerlust = Zahl(d["verlust"], "Verlustgrenze", pflicht: false) ?? 15;
        var startAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100;
        var raster = (from p in pausen
                      from kf in kaufFreuden
                      from st in wunsch.Zahlen(AutoStufen)
                      select (Verlust: startVerlust, VerkaufAnteil: startAnteil,
                              PauseEin: p, KaufFreude: kf, Stufen: st)).ToArray();

        var zeilen = new AutoKorbZeile[raster.Length];
        BoersenFortschritt.Schritt(nutzer, "Raster rechnen");
        // Die Zeilen laufen gleichzeitig und werden fast zusammen fertig; deshalb zählt schon jede Einstellung darin.
        long getan = 0;
        g.Melden = zahl => BoersenFortschritt.Teil(nutzer, Math.Min(.99, (double)Interlocked.Increment(ref getan) / ((long)zahl * raster.Length)), "Raster rechnen");
        Parallel.For(0, raster.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, idx =>
        {
            var r = raster[idx];
            // Voll = false: Diese Probe ist eine von rund hundert und schärft nicht nach.
            // Verdichtet wird erst die abschließende Suche mit dem Sieger.
            var stellung = new TrainingStellung(r.Verlust, r.VerkaufAnteil, r.PauseEin, r.KaufFreude,
                "ausgewogen", false, Stufen: r.Stufen, Eigen: eigen ?? "",
                FreudeFest: wunsch.FreudeFest, QuoteVon: wunsch.QuoteVon, QuoteBis: wunsch.QuoteBis, ZahlFest: wunsch.ZahlFest, Kurs: wunsch.Kurs ?? 0);
            var wahl = KorbWaehlen(g, stellung, knapp: true);
            var lauf = wahl.Laeufe[wahl.Beste];
            var strat = wahl.Strategien[wahl.Beste];
            // Die Pause ist je Papier gemessen; für die Anzeige zählt die des ersten Papiers,
            // denn „aus den Kursen“ heißt beim Korb ohnehin „jedes nach seinen eigenen Kursen“.
            var pauseTakte = r.PauseEin < 0 ? wahl.Papiere[0].Pause : r.PauseEin;
            // Gefunden, nicht eingestellt – siehe den Kommentar am Raster.
            zeilen[idx] = new AutoKorbZeile(wahl.Fein.Verlust, wahl.Fein.VerkaufAnteil, r.PauseEin, pauseTakte, r.KaufFreude,
                lauf.Endwert, g.LernerStart > 0 ? (lauf.Endwert / g.LernerStart - 1) * 100 : 0,
                lauf.Kaeufe + lauf.Verkaeufe, strat.Name, strat.Id, wahl.Fein.Stufen);
        });

        g.Melden = null;

        var sortiert = zeilen.OrderBy(z => wunsch.Fern(TrainingStellung.Quote(z.Handel, g.Grenze - g.Beginn))).ThenByDescending(z => z.Endwert).ToArray();
        var sieger = sortiert[0];

        // ── Das abschließende Korb-Training: dieselbe Rechnung wie von Hand ──
        // Es sucht sich die Gedächtnisse selbst (Charakter „auto“, also alle) und fasst den
        // Prüfteil genau einmal an. Dessen Zahl ist die einzige, die etwas über die Zukunft sagt.
        var dNeu = new JsonObject
        {
            ["symbole"] = new JsonArray([.. g.Papiere.Select(x => JsonValue.Create(x.Symbol))]),
            ["start"] = g.Start,
            ["einsatz"] = Math.Min(g.Start, Math.Round(g.Gesamt / (1 - g.Grundstock), 2)),   // das Training zieht den Grundstock selbst ab
            ["jahre"] = Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2,
            ["takt"] = g.Takt.Schluessel,
            ["charakter"] = "auto",
            // ── Deine eigene Verlustgrenze, nicht die gefundene ──
            // Hier stand vorher sieger.Verlust, und das war eine Abwärtsspirale: Die Automatik
            // fand eine enge Bremse, gab sie als „Vorgabe“ an das Training weiter, das suchte
            // davon wieder 0,6× und gab noch enger heraus. So kamen 1,1 Prozent zustande, die nie
            // jemand eingestellt hat. Die Vorgabe ist außerdem der Anker der Sparsamkeitsregel
            // (BoersenWahl) – steht dort schon ein gefundener Wert, schützt die Regel den falschen.
            // Das Training sucht die Bremse ohnehin selbst, mit allen Gedächtnissen.
            ["verlust"] = startVerlust,
            ["verkaufAnteil"] = startAnteil,
            ["pause"] = (double)sieger.PauseEin,   // Zahl() liest nur double, eine int-Zahl gälte als „keine Zahl“
            ["kauffreude"] = sieger.KaufFreude,
            // Auch die gefundene Stufenzahl – sonst rechnete das Abschlusstraining mit vier,
            // obwohl das Raster eine andere Aufteilung vorn sah.
            ["stufen"] = (double)sieger.Stufen,
        };
        FreudeUndQuoteWeiter(d, dNeu);
        if (eigen is not null) dNeu["stufenBetraege"] = d["stufenBetraege"]!.DeepClone();
        var training = await KorbTrainingAsync(nutzer, dNeu);

        // ── Wie weit liegt der Sieger überhaupt vorn? ──
        var mittelfeld = sortiert[sortiert.Length / 2].Ertrag;
        var schlechtester = sortiert[^1].Ertrag;
        var abstand = sieger.Ertrag - mittelfeld;
        var ohneHandel = sortiert.Count(z => z.Handel == 0);

        var hinweise = new List<string>(g.Hinweise)
        {
            $"Durchprobiert wurden {zeilen.Length} Rasterzeilen auf dem Lernteil, jede mit allen vier "
            + "Umschichtungen und jede mit der vollen Feinsuche – also zusätzlich sieben Bremsweiten in "
            + "beiden Formen, sechs Verkaufsanteile, sechs Stufenprofile. Zeitraum, "
            + "Takt, Startguthaben und Einsatz blieben, wie du sie eingestellt hast: Die ließe man besser "
            + "nicht suchen, weil dabei immer dasselbe herauskäme – der Zeitraum, in dem der Kurs am besten "
            + "lief, und der volle Einsatz.",
            "Im Raster stehen nur noch Pause und Kauffreude, nicht mehr Verlustgrenze und Verkaufsanteil: "
            + "Die sucht seit der Freigabe der Feinsuche jede Zeile selbst, und zwar gründlicher. Stünden "
            + "sie weiter außen, käme jede Verlustgrenze derselben Pause auf dasselbe Ergebnis – das Raster "
            + "wäre achtmal so lang und seine Spalten sagten nichts. Was in den Spalten „Notbremse“ und "
            + "„Verkaufsanteil“ steht, ist deshalb das Gefundene.",
            "Die Kauffreude wird vollständig durchprobiert (von 0 bis 100), auch bei vielen Papieren, "
            + "und im abschließenden Training läuft das ganze Grobraster einmal je Kauffreude – kreuz und "
            + "quer mit allem anderen. Das kostet Laufzeit, aber kein zusätzliches Lernen: Die Kauffreude "
            + "ändert die Gebühr nicht, also auch nicht die Q-Tabellen. "
            + "Sie war früher ab drei Papieren auf 0 und 30 gekürzt – damals lief das Raster aber noch "
            + "zusätzlich über vier Verlustgrenzen und zwei Verkaufsanteile. Seit die in der Feinsuche "
            + "stecken, ist das vollständige Raster kürzer als das gekürzte von früher.",
            "Zusätzlich probiert das abschließende Korb-Training unten die Kauffreude noch einmal selbst, "
            + "mit allen Gedächtnissen und der gefundenen Notbremse. Dabei gilt: Sie muss sich gegen „aus“ "
            + "beweisen. Liegt sie gleichauf mit 0, gewinnt die 0 – sie ist eine Übersteuerung des Lerners, "
            + "und jeder Handel, den sie zusätzlich auslöst, kostet Gebühr.",
            "Das Raster lief mit zwei Gedächtnissen je Papier statt mit allen, sonst dauerte es ein "
            + "Vielfaches. Das richtige Gedächtnis sucht das Korb-Training unten, mit der gefundenen "
            + "Einstellung und allen Gedächtnissen.",
        };
        if (ohneHandel == zeilen.Length)
            hinweise.Add("In keiner einzigen dieser Einstellungen wurde gehandelt. Dann sagt der Sieger "
                + "nichts – alle Zahlen sind dasselbe unangetastete Startguthaben. Nimm einen gröberen "
                + "Takt oder einen größeren Einsatz, damit die Gebühr nicht jeden Handel auffrisst.");
        else if (ohneHandel > zeilen.Length / 2)
            hinweise.Add($"In {ohneHandel} der {zeilen.Length} Einstellungen wurde gar nicht gehandelt – "
                + "die Gebühr ist für diesen Takt und diesen Einsatz zu groß. Die übrigen entscheiden "
                + "das Rennen also unter sich.");
        if (Math.Abs(abstand) < 0.5)
            hinweise.Add($"Der Sieger liegt nur {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld. An "
                + "diesem Korb ist die Einstellung also fast gleichgültig, und welche vorn steht, ist "
                + "eher Glück als Können – nimm ruhig die einfachste.");
        else
            hinweise.Add($"Der Sieger liegt {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld und "
                + $"{Fmt(sieger.Ertrag - schlechtester, 1)} vor dem schlechtesten Lauf.");
        hinweise.Add($"Gesucht wurde allein auf dem Lernteil. Wer {zeilen.Length} Einstellungen auf denselben "
            + "Kursen misst, findet auch dann eine beste, wenn keine taugt – deshalb zählt unten nur der "
            + "Prüfteil, und der wurde genau einmal angefasst.");

        return new
        {
            art = "automatik",
            automatik = new
            {
                korb = true,
                papiere = g.Papiere.Length,
                versuche = zeilen.Length,
                gedaechtnisse = 2,
                ohneHandel,
                mittelfeld,
                schlechtester,
                pauseVorschlag,
                gewaehlt = new
                {
                    verlust = sieger.Verlust,
                    verkaufAnteil = sieger.VerkaufAnteil,
                    pause = sieger.PauseEin,
                    pauseTakte = sieger.PauseTakte,
                    kauffreude = sieger.KaufFreude,
                    ertrag = sieger.Ertrag,
                    handel = sieger.Handel,
                    gedaechtnis = "je Papier gewählt",
                    umschichtung = sieger.Umschichtung,
                },
                liste = sortiert.Select(z => new
                {
                    verlust = z.Verlust,
                    verkaufAnteil = z.VerkaufAnteil,
                    pause = z.PauseEin,
                    pauseTakte = z.PauseTakte,
                    kauffreude = z.KaufFreude,
                    ertrag = z.Ertrag,
                    handel = z.Handel,
                    gedaechtnis = z.Umschichtung,
                }),
                hinweise,
            },
            training,
        };
    }
}
