using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Korb-Training: mehrere Wertpapiere gleichzeitig, ein gemeinsames Geld – und die Frage, nach
// welcher Regel zwischen ihnen umgeschichtet wird. Gegenstück in der Oberfläche: Reiter
// „Schnell-Training“ (wwwroot/boerse/spiel/training.js), sobald dort mehr als ein Papier steht.
//
// ───── Was hier anders ist als beim Training mit einem Papier ─────
// Bei einem Papier gibt es nur eine Frage: kaufen oder nicht. Bei mehreren kommt die zweite dazu:
// *wohin* das Geld geht, wenn mehrere gleichzeitig kaufen wollen – und ob Geld, das beim Verkauf
// eines Papiers frei wird, bei diesem liegen bleibt oder einem anderen zugutekommt. Genau das ist
// die Umschichtung, und genau sie wird hier ausprobiert: Jedes Papier behält seinen eigenen
// Q-Lerner (der entscheidet *wann*), die Strategie entscheidet nur *wie viel wohin*.
//
// ───── Reihenfolge ─────
//   1. Kurse aller Papiere holen und auf eine gemeinsame Zeitachse bringen (Schnittmenge der
//      Zeitpunkte – nur Takte, zu denen es für jedes Papier einen Kurs gibt).
//   2. Je Papier den Kurs ausmessen (BoersenKursAnalyse) und auf dem Lernteil die beste
//      Q-Einstellung suchen – wie im Einzel-Training, nur mit dem Teilbudget.
//   3. Je Papier die gelernten Tabellen einmal entlang der Zeitachse mitschieben und als
//      Schnappschüsse aufheben. Sie hängen nur an den Kursen, nicht an der Strategie – deshalb
//      lernt keine Strategie noch einmal, was eine andere schon gelernt hat.
//   4. Die Umschichtungs-Strategien auf dem Lernteil durchspielen, die beste nehmen.
//   5. Diese eine Strategie einmal über den Prüfteil, den die Auswahl nie gesehen hat.
//
// ───── Ehrlich bleiben ─────
// Verglichen wird immer mit „alles gleich verteilt kaufen und liegen lassen“ – dem Korb selbst.
// Wer den nicht schlägt, hat nur Gebühren erzeugt. Und wie überall gilt: Nur die Zahl aus dem
// Prüfteil zählt.
public sealed partial class BoersenSpiel
{
    // ───────────────────────────── Die Schnittstelle ─────────────────────────────

    /// <summary>
    /// Korb-Training: mehrere Wertpapiere, ein gemeinsames Geld, und die Frage nach der richtigen
    /// Umschichtung. Verändert nichts am Depot.
    /// </summary>
    public async Task<object> KorbTrainingAsync(string nutzer, JsonObject d)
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
        if (gesamt < 4 * symbole.Length || gesamt > start)
            throw new BoersenFehler($"Der Einsatz muss mindestens {4 * symbole.Length} betragen und darf das "
                + "Startguthaben nicht übersteigen");
        var verlust = Zahl(d["verlust"], "Verlustgrenze", pflicht: false) ?? 15;
        if (verlust is < 1 or > 90) throw new BoersenFehler("Die Verlustgrenze muss zwischen 1 und 90 Prozent liegen");
        var verkaufAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100;
        // Kauffreude: ein Daumen auf der Waagschale von „kaufen“, wenn der Lerner sonst gar nicht
        // handeln würde (BoersenQAgent.Beste). 0 = unverändert.
        var kaufFreude = Math.Clamp(Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) ?? 0, 0, 100);
        // Pause nach einem Ausstieg, in Takten. -1 heißt: je Papier das nehmen, was seine eigene
        // Kurs-Analyse gemessen hat – die Papiere fallen schließlich verschieden lang.
        var pauseEin = (int)Math.Clamp(Zahl(d["pause"], "Pause", pflicht: false, positiv: false) ?? 0, -1, 500);
        if (verkaufAnteil is < 1 or > 100)
            throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var charakter = Text(d, "charakter") ?? "auto";
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        var kandidatenListe = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;
        const int stufen = 4;

        // ── 1. Kurse holen ──
        var roh = new (List<Kerze> Kerzen, BoersenMeta Meta, int Beginn, string? Hinweis)[symbole.Length];
        var hinweise = new List<string>();
        for (var p = 0; p < symbole.Length; p++)
        {
            // TrainingKurseAsync bündelt auf den Takt, rechnet in die Spielwährung um und sagt, ab
            // welchem Takt gehandelt werden darf (davor liegt der Vorlauf fürs Lernen).
            var kurse = await TrainingKurseAsync(s, symbole[p], jahre, takt,
                kandidatenListe.Max(k => k.Lernfenster));
            roh[p] = (kurse.Kerzen, kurse.Meta, kurse.Beginn, kurse.Hinweis);
            if (kurse.Hinweis is not null && !hinweise.Contains(kurse.Hinweis)) hinweise.Add(kurse.Hinweis);
        }

        // ── 2. Gemeinsame Zeitachse ──
        // Verglichen wird der *Zeitabschnitt*, nicht der Zeitstempel auf die Sekunde. Jeder Markt
        // hat seine eigene Uhrzeit: Die Tageskerze einer deutschen Aktie trägt 07:00 UTC, die einer
        // amerikanischen 13:30, die einer Kryptowährung 00:00. Auf die Sekunde genau schneiden sich
        // solche Reihen **nie** – vorher blieb dann „zu wenige gemeinsame Handelstage“ stehen,
        // obwohl beide Papiere an genau denselben Tagen gehandelt wurden. Mit Tagesfächern bleibt
        // nur liegen, was wirklich auseinanderliegt: Wochenenden bei Kryptowährung neben Aktie und
        // die paar Feiertage, an denen eine Börse zu hat und die andere offen.
        var fachSek = takt.Fein
            ? Math.Max(60.0, takt.KalenderSek)
            : Math.Max(86400.0, takt.KalenderSek);
        long Fach(double ts) => (long)Math.Floor(ts / fachSek);

        var nachFach = new Dictionary<long, Kerze>[roh.Length];
        for (var p = 0; p < roh.Length; p++)
        {
            nachFach[p] = [];
            // Liegen mehrere Kerzen im selben Fach (etwa eine Pseudo-Kerze mit dem aktuellen Kurs),
            // gilt die letzte – dieselbe Regel wie früher beim Nachschlagen nach Zeitstempel.
            foreach (var k in roh[p].Kerzen) nachFach[p][Fach(k.Ts)] = k;
        }
        var gemeinsam = new HashSet<long>(nachFach[0].Keys);
        for (var p = 1; p < roh.Length; p++) gemeinsam.IntersectWith(nachFach[p].Keys);
        var faecher = gemeinsam.OrderBy(x => x).ToArray();
        if (faecher.Length < 120)
        {
            // Sagen, *welches* Papier die Schnittmenge klein hält – sonst probiert der Nutzer blind
            // herum. Gemeint ist das mit den wenigsten eigenen Abschnitten.
            var knapp = 0;
            for (var p = 1; p < roh.Length; p++) if (nachFach[p].Count < nachFach[knapp].Count) knapp = p;
            throw new BoersenFehler($"Diese Wertpapiere haben nur {faecher.Length} gemeinsame Takte – "
                + $"zu wenige zum Rechnen. Die kürzeste Reihe ist {roh[knapp].Meta.Name} "
                + $"({symbole[knapp]}) mit {nachFach[knapp].Count} Takten; vermutlich reicht sie nicht so "
                + "weit zurück wie die anderen. Nimm einen kürzeren Zeitraum, einen gröberen Takt oder "
                + "ein anderes Papier.");
        }
        var achse = faecher.Select(f => nachFach[0][f].Ts).ToArray();
        var verloren = roh.Max(x => x.Kerzen.Count) - achse.Length;
        if (verloren > achse.Length / 10)
            hinweise.Add($"Die Papiere haben unterschiedliche Handelstage (etwa Kryptowährung neben Aktie). "
                + $"Gerechnet wird nur auf den {achse.Length} Takten, die alle gemeinsam haben – "
                + $"{verloren} fielen weg.");

        var papiere = new BoersenKorbLauf.KorbPapier[symbole.Length];
        double vonFach = 0;
        for (var p = 0; p < roh.Length; p++)
        {
            var reihe = faecher.Select(f => nachFach[p][f]).ToList();
            papiere[p] = new BoersenKorbLauf.KorbPapier
            {
                Symbol = symbole[p], Name = roh[p].Meta.Name, Typ = roh[p].Meta.Type ?? "",
                Kerzen = reihe, Grund = BoersenQAgent.Grundlagen(reihe),
            };
            // Auch hier in Fächern rechnen: Ein Vergleich roher Zeitstempel verschöbe den Beginn
            // je nach Börsenzeit um Stunden.
            vonFach = Math.Max(vonFach,
                Fach(roh[p].Kerzen[Math.Clamp(roh[p].Beginn, 0, roh[p].Kerzen.Count - 1)].Ts));
        }

        var beginn = Array.FindIndex(faecher, f => f >= vonFach);
        if (beginn < 0) beginn = 0;
        if (beginn < BoersenQAgent.Vorlauf) beginn = Math.Min(BoersenQAgent.Vorlauf, achse.Length - 1);
        var handelbar = achse.Length - beginn;
        if (handelbar < 60)
            throw new BoersenFehler("Für diese Papiere bleiben im gewählten Takt zu wenige gemeinsame Kurse – "
                + "längeren Zeitraum oder gröberen Takt wählen");
        var grenze = beginn + handelbar * 2 / 3;

        // ── 3. Je Papier ausmessen und die beste Q-Einstellung auf dem Lernteil suchen ──
        var teilEinsatz = Math.Max(1, Math.Round(gesamt / symbole.Length / stufen, 2));
        var teilStart = start / symbole.Length;
        for (var p = 0; p < papiere.Length; p++)
        {
            papiere[p].Analyse = BoersenKursAnalyse.Rechnen(papiere[p].Kerzen, beginn, grenze, takt,
                Gebuehr(s, teilEinsatz) / teilEinsatz, teilEinsatz, s.Settings.FeeFixed, s.Settings.FeePct);
            papiere[p].Pause = pauseEin < 0 ? papiere[p].Analyse.PauseTakte : pauseEin;
        }

        // Alle (Papier, Kandidat)-Paare auf einmal – das füllt die 16 Kerne besser als Papier für Papier.
        var aufgaben = new List<(int P, string Name, int Lernfenster, int Episoden, bool Abgeleitet)>();
        for (var p = 0; p < papiere.Length; p++)
            foreach (var k in KorbKandidaten(papiere[p].Analyse, takt, kandidatenListe, charakter))
                aufgaben.Add((p, k.Name, k.Lernfenster, k.Episoden, k.Abgeleitet));
        var werte = new double[aufgaben.Count];
        Parallel.For(0, aufgaben.Count, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, idx =>
        {
            var (p, _, lf, ep, _) = aufgaben[idx];
            var q = new BoersenQLernen { Lernfenster = lf, Episoden = ep, NeuAlle = 20 };
            werte[idx] = TrainingSpielen(s, papiere[p].Kerzen, beginn, grenze, q, teilStart, teilEinsatz, stufen,
                verlust, papiere[p].Typ, takt.MaxLernen, verkaufAnteil, papiere[p].Grund,
                kaufFreude: kaufFreude).Endwert;
        });
        for (var p = 0; p < papiere.Length; p++)
        {
            var besteIdx = -1;
            for (var i = 0; i < aufgaben.Count; i++)
                if (aufgaben[i].P == p && (besteIdx < 0 || werte[i] > werte[besteIdx])) besteIdx = i;
            if (besteIdx < 0) continue;
            var b = aufgaben[besteIdx];
            papiere[p].Q = new BoersenQLernen { Lernfenster = b.Lernfenster, Episoden = b.Episoden, NeuAlle = 20 };
            papiere[p].EinstellungName = b.Name;
            papiere[p].Abgeleitet = b.Abgeleitet;
            papiere[p].LernErtrag = teilStart > 0 ? (werte[besteIdx] / teilStart - 1) * 100 : 0;
        }

        // ── 4. Die Tabellen einmal entlang der Zeitachse mitschieben und aufheben ──
        // Sie hängen nur an den Kursen. Jede Strategie greift danach auf dieselben Schnappschüsse zu –
        // sonst würde jede Strategie alles noch einmal lernen.
        var gebuehrAnteil = GebuehrAnteil(s, teilEinsatz);
        Parallel.For(0, papiere.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, p =>
        {
            var takte = achse.Length - beginn;
            var neuAlle = Math.Clamp(papiere[p].Q.NeuAlle, 1, 250);
            if (takte / neuAlle > takt.MaxLernen) neuAlle = (int)Math.Ceiling((double)takte / takt.MaxLernen);
            var liste = new List<(int, BoersenQModell)>();
            BoersenQModell? vorig = null;
            for (var i = beginn; i < achse.Length; i += neuAlle)
            {
                var neu = BoersenQAgent.Lernen(papiere[p].Kerzen, i, papiere[p].Q, gebuehrAnteil,
                    papiere[p].Kerzen[i].Ts, weiter: vorig,
                    episodenUeberschreiben: vorig is null ? null : Math.Max(5, papiere[p].Q.Episoden / 8),
                    grund: papiere[p].Grund);
                if (neu is not null) { vorig = neu; liste.Add((i, neu)); }
            }
            papiere[p].Modelle = [.. liste];
        });

        // ── 5. Die Strategien auf dem Lernteil ──
        var strategien = BoersenKorbLauf.Strategien(papiere.Length);
        var laeufe = new BoersenKorbLauf.KorbLauf[strategien.Length];
        Parallel.For(0, strategien.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            laeufe[i] = BoersenKorbLauf.Spielen(b => Gebuehr(s, b), papiere, beginn, grenze, strategien[i],
                start, gesamt, stufen, verlust, verkaufAnteil, kurve: false, kaufFreude: kaufFreude));

        var besteStrat = 0;
        for (var i = 1; i < laeufe.Length; i++) if (laeufe[i].Endwert > laeufe[besteStrat].Endwert) besteStrat = i;

        // ── 6. Die Gewinnerin einmal über den Prüfteil ──
        var pruef = BoersenKorbLauf.Spielen(b => Gebuehr(s, b), papiere, grenze, achse.Length,
            strategien[besteStrat], start, gesamt, stufen, verlust, verkaufAnteil, kurve: true,
            kaufFreude: kaufFreude);

        static double Proz(double wert, double basis) => basis > 0 ? (wert / basis - 1) * 100 : 0;
        var lernErtrag = Proz(laeufe[besteStrat].Endwert, start);
        var pruefErtrag = Proz(pruef.Endwert, start);
        var pruefHalten = Proz(pruef.Halten, start);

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

        if (lernHandel > 0 && laeufe[besteStrat].ImMarkt < 25)
            warnung = $"Diese Regel lag im Lernteil nur {Fmt(laeufe[besteStrat].ImMarkt, 0)} Prozent der Zeit "
                + "überhaupt im Markt – den Rest der Zeit lag das Geld in bar. In einem fallenden Abschnitt gewinnt "
                + "Nichtstun fast immer, über die Regel selbst sagt das dann wenig. Schau in der Tabelle unten auf "
                + "die Spalte „im Markt“: Liegen alle Regeln niedrig, wollten die Lerner schlicht kaum kaufen – "
                + "dann hilft kein Umschichten, sondern ein gröberer Takt oder ein anderes Wertpapier. ";
        if (lernHandel == 0) { /* steht oben schon, nicht noch einmal deuten */ }
        else if (pruefErtrag < 0 && lernErtrag > 0)
            warnung += "Im geprüften Teil hat diese Umschichtung Geld verloren, obwohl sie im Lernteil vorn lag. "
                + "Das ist das übliche Zeichen dafür, dass sie zur Vergangenheit passt und nicht zur Zukunft.";
        else if (lernErtrag - pruefErtrag > 30)
            warnung += "Der geprüfte Teil fällt deutlich schwächer aus als der Lernteil – mit Vorsicht genießen.";
        else if (pruefErtrag < pruefHalten)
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
            waehrung = s.Settings.Currency,
            von = achse[beginn], grenze = achse[Math.Min(grenze, achse.Length - 1)], bis = achse[^1],
            takteLernen = grenze - beginn, taktePruefen = achse.Length - grenze,
            start, einsatz = gesamt, stufen, verlust, verkaufAnteil, kaufFreude, hinweis,
            satz = $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem Einstand liegt",
            pause = pauseEin,
            pausiert = pruef.Pausiert,
            papiere = papiere.Select((x, i) => new
            {
                symbol = x.Symbol, name = x.Name, typ = x.Typ,
                einstellung = new
                {
                    name = x.EinstellungName, lernfenster = x.Q.Lernfenster, episoden = x.Q.Episoden,
                    neuAlle = x.Q.NeuAlle, abgeleitet = x.Abgeleitet, pause = x.Pause,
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
                ertrag = Proz(laeufe[i].Endwert, start),
                rueckschlag = laeufe[i].Rueckschlag,
                handel = laeufe[i].Kaeufe + laeufe[i].Verkaeufe,
                umschichtungen = laeufe[i].Umschichtungen,
                umgeschichtet = laeufe[i].Umgeschichtet,
                abgeschmolzen = laeufe[i].Abgeschmolzen,
                imMarkt = laeufe[i].ImMarkt,
                gewaehlt = i == besteStrat,
            }).OrderByDescending(x => x.ertrag).ToList(),
            gewaehlt = new
            {
                id = strategien[besteStrat].Id, name = strategien[besteStrat].Name,
                erklaerung = strategien[besteStrat].Erklaerung,
            },
            lern = new
            {
                endwert = laeufe[besteStrat].Endwert, ertrag = lernErtrag,
                halten = laeufe[besteStrat].Halten, haltenErtrag = Proz(laeufe[besteStrat].Halten, start),
                rueckschlag = laeufe[besteStrat].Rueckschlag, kaeufe = laeufe[besteStrat].Kaeufe,
                verkaeufe = laeufe[besteStrat].Verkaeufe, notbremsen = laeufe[besteStrat].Notbremsen,
                umschichtungen = laeufe[besteStrat].Umschichtungen,
                umgeschichtet = laeufe[besteStrat].Umgeschichtet,
                abgeschmolzen = laeufe[besteStrat].Abgeschmolzen,
                imMarkt = laeufe[besteStrat].ImMarkt,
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
            },
            punkte = pruef.Punkte,
            warnung,
        };
    }

    /// <summary>
    /// Die Kandidaten für ein Papier: die festen aus der Liste (nach Charakter eingeschränkt) plus
    /// die aus dem Kursverlauf abgeleiteten – dieselbe Regel wie im Einzel-Training.
    /// </summary>
    private static List<(string Name, int Lernfenster, int Episoden, bool Abgeleitet)> KorbKandidaten(
        BoersenKursAnalyse.Ergebnis analyse, BoersenTakt.Info takt,
        (string Name, int Lernfenster, int Episoden)[] liste, string charakter)
    {
        var mitte = liste[liste.Length / 2].Lernfenster;
        var fest = charakter switch
        {
            "vorsichtig" => liste.Where(k => k.Lernfenster > mitte).ToArray(),
            "ausgewogen" => liste.Where(k => k.Lernfenster == mitte).ToArray(),
            "mutig" => liste.Where(k => k.Lernfenster < mitte).ToArray(),
            _ => liste,
        };
        if (fest.Length == 0) fest = liste;
        var aus = fest.Select(k => (k.Name, k.Lernfenster, k.Episoden, Abgeleitet: false)).ToList();
        if (analyse.Lernfenster > 0)
        {
            var (unten, oben) = takt.Tagesliste ? (80, 500) : (400, 3000);
            foreach (var (name, lf) in new (string, int)[]
            {
                ("aus den Kursen abgeleitet", analyse.Lernfenster),
                ("abgeleitet, kürzeres Gedächtnis", (int)Math.Round(analyse.Lernfenster * 0.6)),
                ("abgeleitet, längeres Gedächtnis", (int)Math.Round(analyse.Lernfenster * 1.6)),
            })
            {
                var fenster = Math.Clamp(lf, unten, oben);
                if (aus.Any(x => x.Lernfenster == fenster && x.Episoden == analyse.Episoden)) continue;
                aus.Insert(0, (name, fenster, analyse.Episoden, true));
            }
        }
        return aus;
    }
}
