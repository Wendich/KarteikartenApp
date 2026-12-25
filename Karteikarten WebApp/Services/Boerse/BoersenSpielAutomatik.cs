using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Automatik im Schnell-Training: alle Stellschrauben einmal durchprobieren.
//
// ───── Was hier gesucht wird und was nicht ─────
// Nicht gesucht wird, was der Mensch entscheiden muss, weil es keine Frage des besseren Ertrags
// ist, sondern seiner Lage: **Zeitraum, Takt, Startguthaben und Einsatz**. Wer die suchen lässt,
// bekommt immer dieselbe Antwort – den Zeitraum, in dem der Kurs am besten lief, und den vollen
// Einsatz. Das ist keine Einstellung, das ist Rückspiegel.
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
// vom gewöhnlichen Schnell-Training, das ohnehin alle Gedächtnisse durchprobiert. Im Raster läuft
// jede Einstellung mit zwei festen Gedächtnissen, dem mittleren und dem aus den Kursen
// abgeleiteten, und es zählt das bessere der beiden. So kostet eine Rasterzeile einen Lauf statt
// zwölf, und das Gedächtnis des Siegers wird trotzdem richtig gewählt.
//
// ───── Warum der Prüfteil ehrlich bleibt ─────
// Das ganze Raster läuft **nur auf dem Lernteil**. Der Prüfteil wird genau einmal angefasst: vom
// abschließenden Schnell-Training mit der gefundenen Einstellung. Würde stattdessen nach dem
// besten Prüfteil gesucht, wäre dessen Zahl nichts mehr wert – man hätte 96-mal gewürfelt und die
// höchste Augenzahl als Können ausgegeben.
//
// ───── Was die Automatik trotzdem nicht aus der Welt schafft ─────
// Wer 96 Einstellungen auf demselben Lernteil misst, findet auch dann die beste, wenn keine davon
// etwas taugt – irgendeine ist immer vorn. Deshalb stehen im Ergebnis der Abstand zum Mittelfeld
// und zum schlechtesten Lauf. Liegen alle dicht beieinander, war die Einstellung an diesem Papier
// gleichgültig, und der Sieger ist Glück. Das steht dann auch so da.
public partial class BoersenSpiel
{
    /// <summary>Notbremse in Prozent – von eng bis weit, in Schritten, die man auch erklären kann.</summary>
    private static readonly double[] AutoVerlust = [8, 15, 25, 40];
    /// <summary>Wie viel Prozent des Bestands ein Verkauf umfasst: alles, gut die Hälfte, ein Drittel.</summary>
    private static readonly double[] AutoVerkaufAnteil = [100, 60, 30];
    /// <summary>Kauffreude (BoersenQAgent.Beste): aus, wenig, mittel, hoch.</summary>
    private static readonly double[] AutoKaufFreude = [0, 15, 30, 50];
    /// <summary>Pause nach dem Ausstieg: keine, oder der aus den Kursen gemessene Vorschlag (-1).</summary>
    private static readonly int[] AutoPause = [0, -1];

    /// <summary>Eine Zeile des Rasters.</summary>
    private sealed record AutoZeile(
        double Verlust, double VerkaufAnteil, int PauseEin, int PauseTakte, double KaufFreude,
        double Endwert, double Ertrag, int Handel, string Gedaechtnis);

    /// <summary>
    /// Automatik: probiert die Stellschrauben des Schnell-Trainings einmal durch und rechnet dann
    /// mit der besten Einstellung ein gewöhnliches Schnell-Training – dessen Prüfteil ist die
    /// ehrliche Zahl. Zeitraum, Takt, Startguthaben und Einsatz kommen unverändert vom Nutzer.
    /// Verändert nichts am Depot.
    /// </summary>
    public async Task<object> TrainingAutomatikAsync(string nutzer, JsonObject d)
    {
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
        var kandidatenListe = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;

        const int stufen = 4;
        var einsatz = Math.Round(gesamt / stufen, 2);
        if (einsatz < 1) throw new BoersenFehler("Der Einsatz ist zu klein – mindestens 4 je Training");

        var (kerzen, meta, beginn, grenze, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, kandidatenListe.Max(k => k.Lernfenster));
        var grund = BoersenQAgent.Grundlagen(kerzen);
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

        // ── Das Raster aufspannen ──
        // Schlägt die Kurs-Analyse gar keine Pause vor, wären „keine“ und „aus den Kursen“ dasselbe –
        // dann bleibt nur eine der beiden Spalten übrig, statt jede Zeile doppelt zu rechnen.
        var pausen = analyse.PauseTakte > 0 ? AutoPause : [0];
        var raster = (from v in AutoVerlust
                      from va in AutoVerkaufAnteil
                      from p in pausen
                      from kf in AutoKaufFreude
                      select (Verlust: v, VerkaufAnteil: va, PauseEin: p, KaufFreude: kf)).ToArray();

        var zeilen = new AutoZeile[raster.Length];
        // Gleiche Deckelung wie überall sonst: Ein Knopfdruck darf nicht den ganzen Server belegen.
        Parallel.For(0, raster.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, idx =>
        {
            var r = raster[idx];
            var pause = r.PauseEin < 0 ? analyse.PauseTakte : r.PauseEin;
            AutoZeile? beste = null;
            foreach (var g in gedaechtnisse)
            {
                var q = new BoersenQLernen { Lernfenster = g.Lernfenster, Episoden = g.Episoden, NeuAlle = 20 };
                var lauf = TrainingSpielen(s, kerzen, beginn, grenze, q, start, einsatz, stufen, r.Verlust,
                    meta.Type ?? "", takt.MaxLernen, r.VerkaufAnteil, grund, pause, analyse.DipTakte, r.KaufFreude);
                if (beste is null || lauf.Endwert > beste.Endwert)
                    beste = new AutoZeile(r.Verlust, r.VerkaufAnteil, r.PauseEin, pause, r.KaufFreude,
                        lauf.Endwert, start > 0 ? (lauf.Endwert / start - 1) * 100 : 0,
                        lauf.Kaeufe + lauf.Verkaeufe, g.Name);
            }
            zeilen[idx] = beste!;
        });

        var sortiert = zeilen.OrderByDescending(z => z.Endwert).ToArray();
        var sieger = sortiert[0];

        // ── Das abschließende Schnell-Training: dieselbe Rechnung wie von Hand ──
        // Es sucht sich sein Gedächtnis selbst (charakter „auto“) und fasst den Prüfteil genau
        // einmal an. Dessen Zahl ist die einzige, die hier etwas über die Zukunft sagt.
        var dNeu = new JsonObject
        {
            ["symbol"] = sym,
            ["start"] = start,
            ["einsatz"] = gesamt,
            ["jahre"] = jahre,
            ["takt"] = takt.Schluessel,
            ["charakter"] = "auto",
            ["verlust"] = sieger.Verlust,
            ["verkaufAnteil"] = sieger.VerkaufAnteil,
            ["pause"] = (double)sieger.PauseEin,   // Zahl() liest nur double, eine int-Zahl gälte als „keine Zahl“
            ["kauffreude"] = sieger.KaufFreude,
        };
        var training = await TrainingAsync(nutzer, dNeu);

        // ── Wie weit liegt der Sieger überhaupt vorn? ──
        var mittelfeld = sortiert[sortiert.Length / 2].Ertrag;
        var schlechtester = sortiert[^1].Ertrag;
        var abstand = sieger.Ertrag - mittelfeld;
        var ohneHandel = sortiert.Count(z => z.Handel == 0);

        var hinweise = new List<string>();
        if (hinweis is not null) hinweise.Add(hinweis);
        hinweise.Add($"Durchprobiert wurden {raster.Length} Einstellungen auf dem Lernteil – Notbremse, "
            + "Verkaufsanteil, Pause und Kauffreude in allen Kombinationen. Zeitraum, Takt, Startguthaben "
            + "und Einsatz blieben, wie du sie eingestellt hast: Die ließe man besser nicht suchen, weil "
            + "dabei immer dasselbe herauskäme – der Zeitraum, in dem der Kurs am besten lief, und der "
            + "volle Einsatz.");
        if (ohneHandel == raster.Length)
            hinweise.Add("In keiner einzigen dieser Einstellungen wurde gehandelt. Dann sagt der Sieger "
                + "nichts – alle Zahlen sind dasselbe unangetastete Startguthaben. Nimm einen gröberen "
                + "Takt oder einen größeren Einsatz, damit die Gebühr nicht jeden Handel auffrisst.");
        else if (ohneHandel > raster.Length / 2)
            hinweise.Add($"In {ohneHandel} der {raster.Length} Einstellungen wurde gar nicht gehandelt – "
                + "die Gebühr ist für diesen Takt und diesen Einsatz zu groß. Die übrigen entscheiden "
                + "das Rennen also unter sich.");
        if (Math.Abs(abstand) < 0.5)
            hinweise.Add($"Der Sieger liegt nur {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld. An "
                + "diesem Papier ist die Einstellung also fast gleichgültig, und welche vorn steht, ist "
                + "eher Glück als Können – nimm ruhig die einfachste.");
        else
            hinweise.Add($"Der Sieger liegt {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld und "
                + $"{Fmt(sieger.Ertrag - schlechtester, 1)} vor dem schlechtesten Lauf.");
        hinweise.Add($"Gesucht wurde allein auf dem Lernteil. Wer {raster.Length} Einstellungen auf denselben Kursen "
            + "misst, findet auch dann eine beste, wenn keine taugt – deshalb zählt unten nur der "
            + "Prüfteil, und der wurde genau einmal angefasst.");

        return new
        {
            art = "automatik",
            automatik = new
            {
                versuche = raster.Length,
                gedaechtnisse = gedaechtnisse.Count,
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
        double Endwert, double Ertrag, int Handel, string Umschichtung, string UmschichtungId);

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
        var g = await KorbLadenAsync(nutzer, d);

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
        var n = g.Papiere.Length;
        var kaufFreuden = n <= 2 ? AutoKaufFreude : [0, 30];
        var verkaufAnteile = n <= 4 ? AutoVerkaufAnteil : [100, 60];
        var ausgeduennt = kaufFreuden.Length < AutoKaufFreude.Length
            || verkaufAnteile.Length < AutoVerkaufAnteil.Length;

        var raster = (from v in AutoVerlust
                      from va in verkaufAnteile
                      from p in pausen
                      from kf in kaufFreuden
                      select (Verlust: v, VerkaufAnteil: va, PauseEin: p, KaufFreude: kf)).ToArray();

        var zeilen = new AutoKorbZeile[raster.Length];
        Parallel.For(0, raster.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, idx =>
        {
            var r = raster[idx];
            var stellung = new TrainingStellung(r.Verlust, r.VerkaufAnteil, r.PauseEin, r.KaufFreude, "ausgewogen");
            var wahl = KorbWaehlen(g, stellung, knapp: true);
            var lauf = wahl.Laeufe[wahl.Beste];
            var strat = wahl.Strategien[wahl.Beste];
            // Die Pause ist je Papier gemessen; für die Anzeige zählt die des ersten Papiers,
            // denn „aus den Kursen“ heißt beim Korb ohnehin „jedes nach seinen eigenen Kursen“.
            var pauseTakte = r.PauseEin < 0 ? wahl.Papiere[0].Pause : r.PauseEin;
            zeilen[idx] = new AutoKorbZeile(r.Verlust, r.VerkaufAnteil, r.PauseEin, pauseTakte, r.KaufFreude,
                lauf.Endwert, g.Start > 0 ? (lauf.Endwert / g.Start - 1) * 100 : 0,
                lauf.Kaeufe + lauf.Verkaeufe, strat.Name, strat.Id);
        });

        var sortiert = zeilen.OrderByDescending(z => z.Endwert).ToArray();
        var sieger = sortiert[0];

        // ── Das abschließende Korb-Training: dieselbe Rechnung wie von Hand ──
        // Es sucht sich die Gedächtnisse selbst (Charakter „auto“, also alle) und fasst den
        // Prüfteil genau einmal an. Dessen Zahl ist die einzige, die etwas über die Zukunft sagt.
        var dNeu = new JsonObject
        {
            ["symbole"] = new JsonArray([.. g.Papiere.Select(x => JsonValue.Create(x.Symbol))]),
            ["start"] = g.Start,
            ["einsatz"] = g.Gesamt,
            ["jahre"] = Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2,
            ["takt"] = g.Takt.Schluessel,
            ["charakter"] = "auto",
            ["verlust"] = sieger.Verlust,
            ["verkaufAnteil"] = sieger.VerkaufAnteil,
            ["pause"] = (double)sieger.PauseEin,   // Zahl() liest nur double, eine int-Zahl gälte als „keine Zahl“
            ["kauffreude"] = sieger.KaufFreude,
        };
        var training = await KorbTrainingAsync(nutzer, dNeu);

        // ── Wie weit liegt der Sieger überhaupt vorn? ──
        var mittelfeld = sortiert[sortiert.Length / 2].Ertrag;
        var schlechtester = sortiert[^1].Ertrag;
        var abstand = sieger.Ertrag - mittelfeld;
        var ohneHandel = sortiert.Count(z => z.Handel == 0);

        var hinweise = new List<string>(g.Hinweise)
        {
            $"Durchprobiert wurden {raster.Length} Einstellungen auf dem Lernteil, jede mit allen vier "
            + "Umschichtungen – es zählte je Zeile die beste. Zeitraum, Takt, Startguthaben und Einsatz "
            + "blieben, wie du sie eingestellt hast: Die ließe man besser nicht suchen, weil dabei immer "
            + "dasselbe herauskäme – der Zeitraum, in dem der Kurs am besten lief, und der volle Einsatz.",
            "Das Raster lief mit zwei Gedächtnissen je Papier statt mit allen, sonst dauerte es ein "
            + "Vielfaches. Das richtige Gedächtnis sucht das Korb-Training unten, mit der gefundenen "
            + "Einstellung und allen Gedächtnissen.",
        };
        if (ausgeduennt)
            hinweise.Add($"Weil dieser Korb {n} Wertpapiere hat und jede Rasterzeile sie alle durchrechnet, "
                + "wurde das Raster ausgedünnt: "
                + (kaufFreuden.Length < AutoKaufFreude.Length ? "Kauffreude nur 0 und 30" : "")
                + (kaufFreuden.Length < AutoKaufFreude.Length && verkaufAnteile.Length < AutoVerkaufAnteil.Length
                    ? ", " : "")
                + (verkaufAnteile.Length < AutoVerkaufAnteil.Length ? "Verkaufsanteil nur 100 und 60 Prozent" : "")
                + ". Notbremse und Pause wurden vollständig durchprobiert. Willst du die ausgelassenen Werte "
                + "auch sehen, trag sie oben von Hand ein und drück auf „Korb-Training starten“.");
        if (ohneHandel == raster.Length)
            hinweise.Add("In keiner einzigen dieser Einstellungen wurde gehandelt. Dann sagt der Sieger "
                + "nichts – alle Zahlen sind dasselbe unangetastete Startguthaben. Nimm einen gröberen "
                + "Takt oder einen größeren Einsatz, damit die Gebühr nicht jeden Handel auffrisst.");
        else if (ohneHandel > raster.Length / 2)
            hinweise.Add($"In {ohneHandel} der {raster.Length} Einstellungen wurde gar nicht gehandelt – "
                + "die Gebühr ist für diesen Takt und diesen Einsatz zu groß. Die übrigen entscheiden "
                + "das Rennen also unter sich.");
        if (Math.Abs(abstand) < 0.5)
            hinweise.Add($"Der Sieger liegt nur {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld. An "
                + "diesem Korb ist die Einstellung also fast gleichgültig, und welche vorn steht, ist "
                + "eher Glück als Können – nimm ruhig die einfachste.");
        else
            hinweise.Add($"Der Sieger liegt {Fmt(abstand, 1)} Prozentpunkte vor dem Mittelfeld und "
                + $"{Fmt(sieger.Ertrag - schlechtester, 1)} vor dem schlechtesten Lauf.");
        hinweise.Add($"Gesucht wurde allein auf dem Lernteil. Wer {raster.Length} Einstellungen auf denselben "
            + "Kursen misst, findet auch dann eine beste, wenn keine taugt – deshalb zählt unten nur der "
            + "Prüfteil, und der wurde genau einmal angefasst.");

        return new
        {
            art = "automatik",
            automatik = new
            {
                korb = true,
                papiere = g.Papiere.Length,
                versuche = raster.Length,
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
