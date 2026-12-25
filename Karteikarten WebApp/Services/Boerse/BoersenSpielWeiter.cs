using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Weitertraining: denselben Zeitraum mehrmals rückwirkend durchgehen statt nur einmal.
//
// ───── Warum ─────
// Das gewöhnliche Schnell-Training teilt den Zeitraum einmal: zwei Drittel suchen, ein Drittel
// prüfen. Dieses eine Drittel ist *eine* Stichprobe. Ob eine Einstellung etwas taugt oder ob sie
// im letzten Drittel zufällig Glück hatte, lässt sich daran nicht unterscheiden – genau da wird
// man zu Recht stutzig.
//
// Hier wird der Zeitraum deshalb in mehrere aufeinanderfolgende Fenster geschnitten und Fenster
// für Fenster so vorgegangen, wie man es in Wirklichkeit auch müsste:
//   Für Fenster 2 wird nur auf Fenster 1 gesucht und dann auf Fenster 2 geprüft.
//   Für Fenster 3 wird auf Fenster 1+2 gesucht und auf Fenster 3 geprüft.
//   … und so weiter.
// Jede Prüfzahl stammt damit aus einem Abschnitt, den die Auswahl nicht gesehen hat – aber es
// gibt mehrere davon. Erst daraus wird ein Urteil: „in drei von vier Fenstern besser als Halten“
// sagt etwas, „im letzten Drittel besser“ sagt wenig.
//
// ───── Die Runden ─────
// In jedem Fenster darf mehrmals nachgesucht werden: Runde 1 probiert die Nachbarschaft der
// mitgegebenen Werte, jede weitere Runde sucht enger um den bisherigen Sieger. Abgebrochen wird,
// sobald der Sieger auf dem **Suchteil** das bloße Halten schlägt.
//
// ───── Was hier mit Absicht NICHT passiert ─────
// Es wird nicht so lange gesucht, bis das *Prüffenster* besser aussieht als Halten. Das wäre
// dasselbe wie würfeln, bis die Sechs kommt, und die Sechs dann als Können auszugeben: Jede
// Auswahl, die eine Zahl ansieht, verbraucht sie. Deshalb entscheidet der Suchteil, und das
// Fenster bekommt nur mitgeteilt, was dabei herauskam – auch wenn das heißt, dass am Ende
// „schlechter als Halten“ dasteht. Das ist dann die Antwort und kein Grund, weiterzusuchen.
public sealed partial class BoersenSpiel
{
    /// <summary>Wie viele Runden Nachsuchen höchstens – mehr Runden heißt vor allem mehr Rechenzeit.</summary>
    private const int MaxRunden = 4;

    /// <summary>Ein rückwirkendes Fenster und was in ihm herauskam.</summary>
    private readonly record struct WeiterFenster(
        int Von, int Bis, int SuchVon, int SuchBis, int Lernfenster, int Episoden, int Runden,
        double SuchErtrag, double SuchHalten, TrainingLauf Lauf);

    /// <summary>
    /// Nachbarschaft einer Einstellung: Lernfenster und Durchgänge rundherum. Runde 1 greift weit
    /// aus, spätere Runden enger – so landet man nicht im ersten Ausreißer, sucht aber auch nicht
    /// ewig im selben Bereich.
    /// </summary>
    private static List<(int Lernfenster, int Episoden)> WeiterNachbarn(int lf, int ep, int runde, BoersenTakt.Info takt)
    {
        var (unten, oben) = takt.Tagesliste ? (80, 500) : (400, 3000);
        double[] lfFaktor = runde <= 1 ? [0.6, 0.8, 1, 1.3, 1.7] : [0.85, 1, 1.2];
        double[] epFaktor = runde <= 1 ? [0.5, 1, 2] : [0.75, 1, 1.4];
        var aus = new List<(int, int)>();
        foreach (var a in lfFaktor)
            foreach (var b in epFaktor)
            {
                var l = Math.Clamp((int)Math.Round(lf * a / 10) * 10, unten, oben);
                var e = Math.Clamp((int)Math.Round(ep * b / 5) * 5, 10, 300);
                if (!aus.Contains((l, e))) aus.Add((l, e));
            }
        return aus;
    }

    /// <summary>
    /// Mehrmals rückwirkend trainieren: den Zeitraum in Fenster schneiden, für jedes Fenster nur
    /// auf der Zeit davor suchen und dann im Fenster prüfen. Verändert nichts am Depot.
    /// </summary>
    public async Task<object> WeiterTrainingAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);

        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var start = Pflicht(d["start"], "Startguthaben");
        if (start is < 100 or > 1e9)
            throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
        var gesamt = Pflicht(d["einsatz"], "Einsatz");
        if (gesamt < 4 || gesamt > start)
            throw new BoersenFehler("Der Einsatz muss mindestens 4 betragen und darf das Startguthaben nicht übersteigen");
        var verlust = Zahl(d["verlust"], "Verlustgrenze", pflicht: false) ?? 15;
        if (verlust is < 1 or > 90) throw new BoersenFehler("Die Verlustgrenze muss zwischen 1 und 90 Prozent liegen");
        var verkaufAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100;
        if (verkaufAnteil is < 1 or > 100)
            throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        var runden = Math.Clamp((int)(Zahl(d["runden"], "Runden", pflicht: false) ?? 2), 1, MaxRunden);
        var anzahlFenster = Math.Clamp((int)(Zahl(d["fenster"], "Fenster", pflicht: false) ?? 4), 2, 6);

        // ── Der Agent, der geprüft werden soll ──
        //
        // Hier stand bis zum 25.12.2026 nur Notbremse und Verkaufsanteil, dazu „const int
        // stufen = 4“. Alles andere, was das Schnell-Training findet – Kauffreude, Rasterweite,
        // Stufenzahl und -profil, Gewinnmitnahme, Mindesthaltedauer, Sturmwarnung, Pause –, fiel
        // unter den Tisch und lief hier auf dem Vorgabewert. Die Kauffreude schickte die
        // Oberfläche sogar mit, und der Server las sie nicht.
        //
        // Damit prüfte die rückwirkende Prüfung einen ANDEREN Agenten als den gefundenen, und
        // ihr Urteil galt nicht für das, was oben im Bericht stand. Das war der eigentliche
        // Grund, warum sie wenig brachte.
        var stufen = (int)Math.Clamp(Zahl(d["stufen"], "Stufenzahl", pflicht: false) ?? 4, 1, 8);
        var kaufFreude = Math.Clamp(
            Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) ?? 0, 0, 100);
        var rasterWeite = Math.Clamp(
            Zahl(d["rasterWeite"], "Rasterweite", pflicht: false, positiv: false) ?? 1, 0.1, 6);
        if (rasterWeite <= 0) rasterWeite = 1;
        var stufenProfil = BoersenStufen.ProfilOder(Text(d, "stufenProfil")).Id;
        var mitnahmePct = Math.Clamp(
            Zahl(d["mitnahmeProzent"], "Gewinnmitnahme", pflicht: false, positiv: false) ?? 0, 0, 500);
        var mitnahmeAnteil = Math.Clamp(
            Zahl(d["mitnahmeAnteil"], "Mitnahmeanteil", pflicht: false, positiv: false) ?? 100, 1, 100);
        var mindestHalten = (int)Math.Clamp(
            Zahl(d["mindestHalten"], "Mindesthaltedauer", pflicht: false, positiv: false) ?? 0, 0, 2000);
        var sturmFaktor = Math.Clamp(
            Zahl(d["sturmFaktor"], "Sturmwarnung", pflicht: false, positiv: false) ?? 0, 0, 10);
        var sturmRaus = d["sturmRaus"]?.GetValue<bool>() ?? false;
        var bremsBezug = Text(d, "bremsBezug") is "hoch" ? "hoch" : "einstand";
        var pause = (int)Math.Clamp(
            Zahl(d["pause"], "Pause", pflicht: false, positiv: false) ?? 0, 0, 500);
        var einsatz = Math.Max(1, Math.Round(gesamt / stufen, 2));

        // Startpunkt der Suche: die mitgegebenen Werte (aus einem vorangegangenen Training) oder,
        // wenn keine kommen, die Mitte der festen Liste.
        var kandidatenListe = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;
        var startLf = (int)(Zahl(d["lernfenster"], "Lernfenster", pflicht: false)
            ?? kandidatenListe[kandidatenListe.Length / 2].Lernfenster);
        var startEp = (int)(Zahl(d["episoden"], "Durchgänge", pflicht: false)
            ?? kandidatenListe[kandidatenListe.Length / 2].Episoden);

        var (kerzen, meta, beginn, _, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, kandidatenListe.Max(k => k.Lernfenster));
        var grund = BoersenQAgent.Grundlagen(kerzen);
        // Mit der gefundenen Rasterweite – liefe die Prüfung auf einem anderen Raster, prüfte sie
        // einen anderen Agenten. Dieselbe Regel wie im Schnell-Training.
        var raster = BoersenQAgent.Grundlagen(kerzen, rasterWeite);
        var handelbar = kerzen.Count - beginn;
        // Jedes Fenster braucht genug Takte, um überhaupt etwas zu zeigen, und davor muss Suchzeit
        // liegen. Deshalb: ein Suchteil plus die Fenster, alle gleich lang.
        var teile = anzahlFenster + 1;
        if (handelbar / teile < 40)
        {
            anzahlFenster = Math.Max(2, handelbar / 40 - 1);
            teile = anzahlFenster + 1;
        }
        if (handelbar / teile < 40)
            throw new BoersenFehler("Für mehrere rückwirkende Fenster reichen die Kurse nicht – längeren Zeitraum "
                + "oder feineren Takt wählen");
        var laenge = handelbar / teile;

        var fenster = new List<WeiterFenster>();
        var lf = startLf;
        var ep = startEp;
        for (var f = 1; f <= anzahlFenster; f++)
        {
            var suchVon = beginn;
            var suchBis = beginn + laenge * f;
            var fVon = suchBis;
            var fBis = f == anzahlFenster ? kerzen.Count : suchBis + laenge;

            // ── Suchen, in bis zu „runden“ Runden, nur auf dem Suchteil ──
            var besteLf = lf;
            var besteEp = ep;
            double besterWert = double.MinValue, suchHalten = 0;
            var gebraucht = 0;
            for (var runde = 1; runde <= runden; runde++)
            {
                gebraucht = runde;
                var kandidaten = WeiterNachbarn(besteLf, besteEp, runde, takt);
                var werte = new TrainingLauf[kandidaten.Count];
                Parallel.For(0, kandidaten.Count,
                    new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
                    {
                        var q = new BoersenQLernen
                        {
                            Lernfenster = kandidaten[i].Lernfenster, Episoden = kandidaten[i].Episoden, NeuAlle = 20,
                        };
                        werte[i] = TrainingSpielen(s, kerzen, suchVon, suchBis, q, start, einsatz, stufen, verlust,
                            meta.Type ?? "", takt.MaxLernen, verkaufAnteil, raster, pause, 10, kaufFreude, null,
                            bremsBezug, stufenProfil, mitnahmePct, mitnahmeAnteil, mindestHalten,
                            sturmFaktor, sturmRaus);
                    });
                for (var i = 0; i < kandidaten.Count; i++)
                    if (werte[i].Endwert > besterWert)
                    {
                        besterWert = werte[i].Endwert;
                        besteLf = kandidaten[i].Lernfenster;
                        besteEp = kandidaten[i].Episoden;
                        suchHalten = werte[i].Halten;
                    }
                // Abgebrochen wird am Suchteil, nie am Fenster: Sonst wäre die Zahl des Fensters
                // keine Prüfung mehr, sondern das Ergebnis des Suchens.
                if (besterWert > suchHalten) break;
            }

            // ── Einmal durch das Fenster, mit der gefundenen Einstellung ──
            var qF = new BoersenQLernen { Lernfenster = besteLf, Episoden = besteEp, NeuAlle = 20 };
            var lauf = TrainingSpielen(s, kerzen, fVon, fBis, qF, start, einsatz, stufen, verlust,
                meta.Type ?? "", takt.MaxLernen, verkaufAnteil, raster, pause, 10, kaufFreude, null,
                bremsBezug, stufenProfil, mitnahmePct, mitnahmeAnteil, mindestHalten,
                sturmFaktor, sturmRaus);
            fenster.Add(new WeiterFenster(fVon, fBis, suchVon, suchBis, besteLf, besteEp, gebraucht,
                besterWert, suchHalten, lauf));
            // Die nächste Runde fängt dort an, wo diese aufgehört hat – das ist das „Weitertrainieren“.
            lf = besteLf;
            ep = besteEp;
        }

        static double Proz(double wert, double basis) => basis > 0 ? (wert / basis - 1) * 100 : 0;
        var besser = fenster.Count(x => x.Lauf.Endwert > x.Lauf.Halten);

        // ── Das Urteil steht auf dem Mittelwert, nicht auf dem Abzählen ──
        //
        // Bis zum 25.12.2026 hieß es „in b von k Fenstern besser als Halten“. Nach
        // benchmarks/06-rueckwirkend.py ist das Zählen das schwache Glied: Bei gleicher
        // Fehlalarmquote erkennt der Mittelwert des Mehrertrags anderthalb- bis dreimal so viele
        // brauchbare Einstellungen, und mit mehr Fenstern wird er besser, während das Zählen
        // zerfällt. Der Grund ist einfach – das Zählen wirft weg, um WIE VIEL ein Fenster besser
        // war, und bei kurzen Fenstern ist das fast die ganze Information.
        //
        // Die Streuung über die Fenster liefert zugleich den Messfehler: Bei k Fenstern ist der
        // Fehler des Mittelwerts die Streuung geteilt durch Wurzel k. Erst damit lässt sich sagen,
        // ob ein Vorsprung mehr ist als das Rauschen.
        var ueber = fenster.Select(x => Proz(x.Lauf.Endwert, start) - Proz(x.Lauf.Halten, start)).ToArray();
        var mittel = ueber.Average();
        // Die Streuung der Stichprobe (n−1), und daraus der Fehler des Mittelwerts. Bei nur zwei
        // Fenstern ist das selbst eine grobe Schätzung – darum sagt der Text es auch dazu.
        var streuung = ueber.Length > 1
            ? Math.Sqrt(ueber.Sum(x => (x - mittel) * (x - mittel)) / (ueber.Length - 1)) : 0;
        var fehler = ueber.Length > 1 ? streuung / Math.Sqrt(ueber.Length) : 0;
        // Wie viele Messfehler weit liegt der Mittelwert von null weg? Unter 1 ist nichts, ab 2
        // fängt es an, etwas zu heißen. Das ist dieselbe Faustregel wie überall in der Messtechnik.
        var sicherheit = fehler > 0 ? mittel / fehler : 0;

        var zaehlsatz = $" Abgezählt lag er in {besser} von {fenster.Count} Fenstern vorn – diese Zahl steht hier "
            + "nur noch zur Einordnung, entschieden wird über den Mittelwert.";
        var urteil = (Math.Abs(sicherheit) < 1 || fehler <= 0
                ? $"Im Mittel lag der Lerner {Fmt(Math.Abs(mittel))} Prozentpunkte "
                    + (mittel >= 0 ? "vor" : "hinter") + $" dem bloßen Halten, bei einem Messfehler von "
                    + $"±{Fmt(fehler)} Punkten. Das ist kein Unterschied – der Vorsprung ist kleiner als die "
                    + "Ungenauigkeit der Messung selbst. Für dieses Wertpapier in diesem Takt ist der Lerner von "
                    + "Kaufen und Liegenlassen nicht zu unterscheiden."
                : sicherheit >= 2
                    ? $"Im Mittel lag der Lerner {Fmt(mittel)} Prozentpunkte vor dem bloßen Halten, bei einem "
                        + $"Messfehler von ±{Fmt(fehler)} Punkten – also rund das {Fmt(Math.Abs(sicherheit))}-Fache "
                        + "des Fehlers. Das ist das beste Zeugnis, das dieses Programm ausstellen kann. Über die "
                        + "Zukunft ist damit trotzdem nichts gesagt: Gemessen wurde Vergangenheit."
                    : sicherheit > 0
                        ? $"Im Mittel lag der Lerner {Fmt(mittel)} Prozentpunkte vor dem bloßen Halten, bei einem "
                            + $"Messfehler von ±{Fmt(fehler)} Punkten. Das ist ein Hinweis, mehr nicht: Der "
                            + "Vorsprung ist größer als der Fehler, aber nicht groß genug, um Zufall auszuschließen."
                        : sicherheit <= -2
                            ? $"Im Mittel lag der Lerner {Fmt(Math.Abs(mittel))} Prozentpunkte klar hinter dem bloßen "
                                + $"Halten, bei einem Messfehler von ±{Fmt(fehler)} Punkten. Das ist deutlich und "
                                + "die Antwort auf die Frage: Bei diesem Wertpapier, in diesem Takt und in diesem "
                                + "Zeitraum war Kaufen und Liegenlassen besser – und das ist kein Grund, "
                                + "weiterzusuchen. Wer lange genug sucht, findet immer eine Einstellung, die in der "
                                + "Vergangenheit gut aussah."
                            : $"Im Mittel lag der Lerner {Fmt(Math.Abs(mittel))} Prozentpunkte hinter dem bloßen "
                                + $"Halten, bei einem Messfehler von ±{Fmt(fehler)} Punkten. Das spricht gegen den "
                                + "Lerner, ist aber noch nicht eindeutig.")
            + zaehlsatz
            + (fenster.Count < 4
                ? $" Achtung: Bei nur {fenster.Count} Fenstern ist der Messfehler selbst grob geschätzt."
                : "");

        return new
        {
            symbol = sym, name = meta.Name, waehrung = s.Settings.Currency,
            takt = takt.Schluessel, taktName = takt.Name, taktTag = takt.Schluessel == "1d",
            von = kerzen[beginn].Ts, bis = kerzen[^1].Ts, hinweis,
            start, einsatz, stufen, verlust, verkaufAnteil,
            satz = $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem Einstand liegt",
            startLernfenster = startLf, startEpisoden = startEp, runden, fenster = anzahlFenster,
            besser, mittel, urteil,
            // Für die Anzeige und für das Gesamturteil über mehrere Einteilungen.
            streuung = Math.Round(streuung, 2), fehler = Math.Round(fehler, 2),
            sicherheit = Math.Round(sicherheit, 2),
            ueberschuesse = ueber.Select(x => Math.Round(x, 2)),
            // Die Einstellung, mit der das letzte Fenster gerechnet wurde – sie hat die meiste
            // Vergangenheit gesehen und ist deshalb die, mit der man weiterarbeiten würde.
            gewaehlt = new
            {
                name = "mehrmals rückwirkend gesucht",
                lernfenster = fenster[^1].Lernfenster, episoden = fenster[^1].Episoden, neuAlle = 20,
            },
            ergebnisse = fenster.Select((x, i) => new
            {
                nummer = i + 1,
                von = kerzen[x.Von].Ts, bis = kerzen[Math.Min(x.Bis, kerzen.Count) - 1].Ts, takte = x.Bis - x.Von,
                suchVon = kerzen[x.SuchVon].Ts, suchBis = kerzen[x.SuchBis - 1].Ts, suchTakte = x.SuchBis - x.SuchVon,
                lernfenster = x.Lernfenster, episoden = x.Episoden, runden = x.Runden,
                suchErtrag = Proz(x.SuchErtrag, start), suchHalten = Proz(x.SuchHalten, start),
                suchBesser = x.SuchErtrag > x.SuchHalten,
                endwert = x.Lauf.Endwert, ertrag = Proz(x.Lauf.Endwert, start),
                halten = x.Lauf.Halten, haltenErtrag = Proz(x.Lauf.Halten, start),
                besser = x.Lauf.Endwert > x.Lauf.Halten,
                rueckschlag = x.Lauf.Rueckschlag,
                kaeufe = x.Lauf.Kaeufe, verkaeufe = x.Lauf.Verkaeufe, notbremsen = x.Lauf.Notbremsen,
            }).ToList(),
        };
    }
}
