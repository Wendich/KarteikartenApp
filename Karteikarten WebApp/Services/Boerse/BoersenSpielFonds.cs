using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Fonds: das im Kauftraining antrainierte Kaufverhalten, aufgehoben und durchnummeriert.
//
// ───── Warum es das gibt ─────
// Ein Training rechnet eine halbe Minute und wirft Zahlen aus, die beim nächsten Klick weg sind.
// Wer mehrere Wertpapiere, Zeiträume und Umschichtungen durchprobiert, hat nach einer Stunde
// nichts in der Hand, womit sich vergleichen ließe. Ein Fonds hält genau das fest: welche Papiere
// zusammen trainiert wurden, welche Einstellung jeder Lerner bekam, nach welcher Regel
// umgeschichtet wurde – und was im Prüfteil dabei herauskam.
//
// ───── Was ein Fonds ist und was nicht ─────
// Der Fonds selbst handelt nicht: Im Motor taucht er nirgends auf, er besitzt keine Stücke und
// gibt keine Order. Er ist die Klammer um eine Gruppe von Agenten.
//
// „Fonds kaufen“ heißt deshalb: Für jedes seiner Wertpapiere wird ein Agent angelegt, mit genau
// der Einstellung, die im Kauftraining für dieses Papier herauskam – Lernfenster, Durchgänge,
// Notbremse, Verkaufsanteil und Pause nach dem Ausstieg. Diese Agenten handeln ab dann wie jeder
// andere Agent im Spiel, und das eingesetzte Geld fließt wie bei jedem Kauf aus dem Guthaben.
// Anhalten entfernt die Agenten wieder; die gekauften Stücke bleiben im Depot liegen, denn sie
// gehören dem Spieler und nicht dem Fonds.
//
// Warum Agenten und nicht ein eigenes Gebilde im Motor: Jede Order, jede Gebühr, jede Notbremse
// läuft damit durch denselben geprüften Weg wie der Rest des Spiels. Ein zweiter Handelspfad
// neben dem bestehenden wäre die Sorte Abkürzung, die man ein Jahr später bereut.
//
// ───── Woher die Zahlen kommen ─────
// Sie kommen aus dem Trainingsergebnis, das die Oberfläche zurückschickt. Das ist Absicht: Der
// Fonds soll genau das festhalten, was der Nutzer gesehen hat, und ein zweiter Lauf auf dem Server
// würde dieselbe halbe Minute noch einmal kosten und könnte sogar leicht abweichen. Gerechnet wird
// mit diesen Zahlen nichts – sie werden nur angezeigt. Trotzdem wird alles geprüft und begrenzt,
// damit kein verbogener Aufruf den Spielstand verschmutzt.
//
// Gegenstück in der Oberfläche: wwwroot/boerse/spiel/fonds.js (eigener Reiter „Fonds“).
public sealed partial class BoersenSpiel
{
    private const int MaxFonds = 40;

    /// <summary>Einen Fonds aus einem Trainingsergebnis anlegen. Die Nummer zählt eins hoch.</summary>
    public async Task<object> FondsAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        return await FondsAufnehmenAsync(nutzer, e, s, FondsLesen(d, s.Settings.Currency));
    }

    private const int ZusammenHoechstens = 20;

    /// <summary>
    /// Mehrere fertige Ergebnisse zu einem Fonds zusammenstellen: d.teile = die Fonds-Daten der einzelnen Ergebnisse. Jedes Papier behält seine
    /// eigenen Regeln (<see cref="BoersenFondsPapier.Regeln"/>), das Geld wird beim Kauf gleich verteilt. Die Zahlen sind der Durchschnitt der Einzelergebnisse.
    /// </summary>
    public async Task<object> FondsZusammenAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var teile = (d["teile"] as JsonArray ?? []).OfType<JsonObject>().Take(ZusammenHoechstens).Select(x => FondsLesen(x, s.Settings.Currency)).ToList();
        if (teile.Count == 0) throw new BoersenFehler("Ohne Ergebnis gibt es nichts aufzuheben");
        if (teile.Count == 1) return await FondsAufnehmenAsync(nutzer, e, s, teile[0]);
        var papiere = new List<BoersenFondsPapier>();
        foreach (var t in teile)
        {
            var seine = t.Papiere.Where(p => papiere.All(x => x.Symbol != p.Symbol)).ToList();
            t.Papiere = [];
            foreach (var p in seine) p.Regeln = t;
            papiere.AddRange(seine);
        }
        if (papiere.Count > ZusammenHoechstens) throw new BoersenFehler($"Höchstens {ZusammenHoechstens} Wertpapiere in einem Fonds");
        if (papiere.Count < 2) throw new BoersenFehler("Ein zusammengestellter Fonds braucht mindestens zwei verschiedene Wertpapiere");
        var takte = papiere.GroupBy(p => p.Regeln!.TaktName).OrderByDescending(g => g.Count()).ToArray();
        const double start = 10000;
        BoersenFondsZahlen? Schnitt(Func<BoersenFonds, BoersenFondsZahlen?> was)
        {
            var z = papiere.Select(p => was(p.Regeln!)).OfType<BoersenFondsZahlen>().ToArray();
            if (z.Length < papiere.Count) return null;
            var einzeln = papiere.Select(p => p.Regeln!).Distinct().Select(was).OfType<BoersenFondsZahlen>().ToArray();
            var (ertrag, halten) = (Math.Round(z.Average(x => x.Ertrag), 4), Math.Round(z.Average(x => x.HaltenErtrag), 4));
            return new()
            {
                Ertrag = ertrag, HaltenErtrag = halten, Endwert = Math.Round(start * (1 + ertrag / 100), 2), Halten = Math.Round(start * (1 + halten / 100), 2),
                Rueckschlag = z.Max(x => x.Rueckschlag), Kaeufe = einzeln.Sum(x => x.Kaeufe), Verkaeufe = einzeln.Sum(x => x.Verkaeufe), Notbremsen = einzeln.Sum(x => x.Notbremsen),
            };
        }
        return await FondsAufnehmenAsync(nutzer, e, s, new BoersenFonds
        {
            Art = "korb", Takt = takte[0].First().Regeln!.Takt, TaktName = takte.Length == 1 ? takte[0].Key : "je Papier eigener",
            Von = papiere.Min(p => p.Regeln!.Von), Bis = papiere.Max(p => p.Regeln!.Bis),
            TakteLernen = papiere[0].Regeln!.TakteLernen, TaktePruefen = papiere[0].Regeln!.TaktePruefen, Waehrung = s.Settings.Currency,
            Start = start, Stufen = 4, Einsatz = Math.Round(start / papiere.Count / 4, 2), VerkaufAnteil = 100, Stufenprofil = papiere[0].Regeln!.Stufenprofil,
            Papiere = papiere, Lern = Schnitt(f => f.Lern), Pruefung = Schnitt(f => f.Pruefung),
            Notiz = Kurz(Text(d, "notiz"), 300),
        });
    }

    private async Task<object> FondsAufnehmenAsync(string nutzer, Eintrag e, BoersenStand s, BoersenFonds fonds)
    {
        (string, long) auftrag;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            FondsAblegen(e, s, fonds);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = fonds.Id, nummer = fonds.Nummer, name = fonds.Name };
    }

    /// <summary>Die Sätze eines festen Handelsplans. Anders als die Zahlen eines Fonds müssen sie stimmen: Nach ihnen wird gehandelt.</summary>
    private static List<string> SatzPlan(JsonNode? n)
    {
        var aus = (n as JsonArray ?? []).Select(x => x is JsonValue v && v.TryGetValue<string>(out var t) ? t.Trim() : "").Where(t => t.Length > 0).ToList();
        if (aus.Count > 6 || aus.Any(t => t.Length > 200)) throw new BoersenFehler("Der Handelsplan ist zu lang");
        if (aus.Count > 0) BoersenAgentSatz.LesenAlle(aus);
        return aus;
    }

    private static BoersenFonds FondsLesen(JsonObject d, string waehrung)
    {
        var art = Text(d, "art") == "korb" ? "korb" : "einzel";
        var takt = BoersenTakt.Lesen(Text(d, "takt"));

        var papiere = (d["papiere"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(x => new BoersenFondsPapier
            {
                Symbol = BoersenKurse.SymbolPruefen(Text(x, "symbol")),
                Name = Kurz(Text(x, "name"), 80) ?? "",
                Einstellung = Kurz(Text(x, "einstellung"), 80) ?? "",
                Abgeleitet = Wahr(x, "abgeleitet") ?? false,
                Lernfenster = Ganz(x["lernfenster"], 60, 4000),
                Episoden = Ganz(x["episoden"], 1, 1000),
                Weitblick = Ganz(x["weitblick"], 0, 200),
                Fein = x["fein"] is JsonValue fv && fv.TryGetValue<bool>(out var fein) && fein,
                Wissen = Wahr(x, "wissen") ?? false,
                NeuAlle = Ganz(x["neuAlle"], 1, 250),
                KaufSatz = BoersenKaufSatz.Pruefen(Text(x, "kaufSatz")),
                Beitrag = Begrenzt(x["beitrag"], -1e12, 1e12),
                HaltAnteil = Begrenzt(x["haltAnteil"], 0, 100),
                Schwankung = Begrenzt(x["schwankung"], 0, 100000),
                VerlustVorschlag = Begrenzt(x["verlustVorschlag"], 0, 100),
                Pause = Ganz(x["pause"], 0, 500),
                Saetze = SatzPlan(x["saetze"]),
            })
            .Where(x => x.Symbol.Length > 0)
            .DistinctBy(x => x.Symbol)
            .Take(BoersenKorbLauf.MaxKorb)
            .ToList();
        if (papiere.Count == 0) throw new BoersenFehler("Ohne Wertpapier gibt es nichts aufzuheben");
        if (art == "korb" && papiere.Count < 2)
            throw new BoersenFehler("Ein Korb braucht mindestens zwei Wertpapiere");

        return new BoersenFonds
        {
            Art = art,
            Takt = takt.Schluessel,
            TaktName = takt.Name,
            Von = Begrenzt(d["von"], 0, 4e9),
            Bis = Begrenzt(d["bis"], 0, 4e9),
            TakteLernen = Ganz(d["takteLernen"], 0, 1_000_000),
            TaktePruefen = Ganz(d["taktePruefen"], 0, 1_000_000),
            Waehrung = waehrung,
            Start = Begrenzt(d["start"], 0, 1e12),
            Einsatz = Begrenzt(d["einsatz"], 0, 1e12),
            Stufen = Ganz(d["stufen"], 1, 10),
            Verlust = Begrenzt(d["verlust"], 0, 100),
            VerkaufAnteil = Begrenzt(d["verkaufAnteil"], 1, 100),
            Satz = Kurz(Text(d, "satz"), 200) ?? "",
            Satz2 = Kurz(Text(d, "satz2"), 200) ?? "",
            Stufenprofil = BoersenStufen.ProfilOder(Text(d, "stufenprofil")).Id,
            RasterWeite = Zahl(d["rasterWeite"], "Rasterweite", pflicht: false, positiv: false) is double rw
                ? Math.Clamp(rw, 0.3, 3.0) : 1,
            // positiv: false bei allen dreien – 0 ist hier ein gültiger Wert und heißt „aus“, kein
            // Tippfehler. Ohne das wirft Zahl() „muss größer 0 sein“, und das Aufheben scheitert
            // genau dann, wenn die Suche keine Haltedauer und keine Sturmwarnung gefunden hat –
            // also im Normalfall.
            MindestHalten = Zahl(d["mindestHalten"], "Mindesthaltedauer", pflicht: false, positiv: false) is double mh
                ? (int)Math.Clamp(mh, 0, 2000) : 0,
            SturmFaktor = Zahl(d["sturmFaktor"], "Sturmwarnung", pflicht: false, positiv: false) is double sf && sf > 0
                ? Math.Clamp(sf, 1.2, 5.0) : 0,
            SturmRaus = d["sturmRaus"] is JsonValue sr && sr.TryGetValue<bool>(out var srb) && srb,
            KaufFreude = Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) is double kf
                ? Math.Clamp(kf, 0, 100) : 0,
            Umschichtung = Kurz(Text(d, "umschichtung"), 40),
            UmschichtungName = Kurz(Text(d, "umschichtungName"), 80),
            UmschichtungErklaerung = Kurz(Text(d, "umschichtungErklaerung"), 400),
            Papiere = papiere,
            Lern = ZahlenLesen(d["lern"]),
            Pruefung = ZahlenLesen(d["pruefung"]),
            Notiz = Kurz(Text(d, "notiz"), 300),
        };
    }

    /// <summary>Nummer und Name vergeben und in den Spielstand legen. Aufruf immer unter lock(e).</summary>
    private static void FondsAblegen(Eintrag e, BoersenStand s, BoersenFonds fonds)
    {
        if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
        if (s.Fonds.Count >= MaxFonds)
            throw new BoersenFehler($"Höchstens {MaxFonds} Fonds – lösche zuerst einen alten");
        // Der Zähler steht im Spielstand und wird nicht aus der Liste errechnet: So bekommt
        // auch nach dem Löschen kein zweiter Fonds dieselbe Nummer.
        s.FondsZaehler = Math.Max(s.FondsZaehler, s.Fonds.Count == 0 ? 0 : s.Fonds.Max(f => f.Nummer)) + 1;
        fonds.Nummer = s.FondsZaehler;
        fonds.Name = $"Fonds {fonds.Nummer}";
        fonds.Id = NeueId();
        fonds.Created = BoersenKurse.Jetzt();
        s.Fonds.Add(fonds);
    }

    public async Task FondsLoeschenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            // Einen laufenden Fonds zu löschen würde seine Agenten als Waisen zurücklassen: Sie
            // handelten weiter, gehörten aber zu nichts mehr und tauchten in keiner Übersicht auf.
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            if (f.Laeuft || s.Agents.Any(a => a.FondsId == f.Id))
                throw new BoersenFehler($"{f.Name} läuft noch. Halte ihn erst an – dann sind auch seine "
                    + "Agenten weg und du kannst ihn löschen.");
            s.Fonds.Remove(f);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    /// <summary>
    /// Einen Fonds nachträglich ändern – vor dem Kauf alles Sinnvolle, im Betrieb die Regeln.
    ///
    /// <para><b>Was sich NICHT ändern lässt, und warum.</b> Die Wertpapiere selbst nicht. An ihnen
    /// hängen die gelernten Zahlen aus dem Training (Lernteil, Prüfteil, Lernfenster je Papier) –
    /// tauscht man ein Papier aus, stünden darüber weiter die Zahlen eines Laufs, der dieses
    /// Papier nie gesehen hat. Dann log der Fonds über sich selbst. Für eine andere Mischung
    /// gehört ein neuer Lauf gerechnet; das Kauftraining trägt einen vorhandenen Fonds dafür
    /// mit einem Klick ins Formular ein.</para>
    ///
    /// <para><b>Im Betrieb</b> ändern sich nur Dinge, die der Agent von Takt zu Takt neu liest:
    /// Notbremse, Verkaufsanteil, Kauffreude, Mindesthaltedauer, Sturmwarnung, Modus und Name.
    /// Sie werden in einem Zug auch in die laufenden Agenten geschrieben – sonst stünde im Fonds
    /// etwas anderes als das, wonach seine Agenten handeln, und das wäre schlimmer als gar keine
    /// Änderung. Einsatz, Stufenzahl, Rasterweite und Stufenprofil bleiben dagegen gesperrt: Die
    /// erste Hälfte steckt schon in offenen Positionen, die zweite in den gelernten Tabellen.</para>
    /// </summary>
    public async Task<object> FondsBearbeitenAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");
        (string, long) auftrag;
        object antwort;
        lock (e)
        {
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            if (f.Gemeinsam is not null)
                throw new BoersenFehler($"{f.Name} ist eingefroren. Geändert wäre sein Mitlauf kein ehrlicher Test mehr.");
            var agenten = s.Agents.Where(a => a.FondsId == f.Id).ToList();
            var laeuft = f.Laeuft || agenten.Count > 0;

            // ── Die Regeln, die immer gelten ──
            if (Text(d, "name") is { Length: > 0 } nm) f.Name = Kurz(nm, 60) ?? f.Name;
            if (d.ContainsKey("notiz")) f.Notiz = Kurz(Text(d, "notiz"), 400);
            // Zusammengestellt: Jedes Papier hat seine eigenen Regeln, ein gemeinsamer Wert würde sie alle überschreiben.
            if (f.Papiere.Any(p => p.Regeln is not null || p.Saetze.Count > 0 || p.Paket is not null))
            {
                auftrag = Vormerken(e);
                antwort = new { ok = true, id = f.Id, name = f.Name, laeuft, agenten = agenten.Count, hinweis = "Name und Notiz geändert. Die Regeln gehören hier den einzelnen Papieren." };
                goto fertig;
            }
            if (Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) is double va)
            {
                if (va is < 1 or > 100) throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");
                f.VerkaufAnteil = Math.Round(va, 1);
            }
            if (Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) is double kf)
                f.KaufFreude = Math.Clamp(kf, 0, 100);
            if (Zahl(d["mindestHalten"], "Mindesthaltedauer", pflicht: false, positiv: false) is double mh)
                f.MindestHalten = (int)Math.Clamp(mh, 0, 2000);
            if (Zahl(d["sturmFaktor"], "Sturmwarnung", pflicht: false, positiv: false) is double sf)
                f.SturmFaktor = Math.Clamp(sf, 0, 10);
            if (d["sturmRaus"] is not null) f.SturmRaus = d["sturmRaus"]!.GetValue<bool>();
            if (Text(d, "modus") is "auto" or "ask") f.Modus = Text(d, "modus")!;

            // ── Nur vor dem Kauf ──
            // Die Verlustgrenze steht hier bewusst mit dabei, obwohl der Agent sie von Takt zu Takt
            // liest: Bei ihm ist sie keine Zahl, sondern eine REGEL (BoersenAgentSatz, aus f.Satz
            // gelesen). Diese Regeln zählen ihre Treffer mit und können im Reiter „KI-Agent“ von
            // Hand geändert worden sein. Sie hier zu überschreiben würfe beides weg; sie NICHT zu
            // überschreiben ließe den Fonds über seine eigenen Agenten lügen. Beides ist schlechter
            // als ein klares Nein – wer die Notbremse eines laufenden Agenten ändern will, tut das
            // bei ihm.
            foreach (var feld in new[] { "verlust", "start", "einsatz", "stufen", "rasterWeite", "stufenprofil" })
                if (d.ContainsKey(feld) && laeuft)
                    throw new BoersenFehler($"{f.Name} läuft bereits. Verlustgrenze, Einsatz, Stufenzahl, "
                        + "Rasterweite und Stufenprofil lassen sich dann nicht mehr über den Fonds ändern – "
                        + "der Einsatz steckt in offenen Positionen, das Raster in den gelernten Tabellen, und "
                        + "die Verlustgrenze ist bei jedem Agenten eine eigene Regel mit eigener Trefferzahl. "
                        + "Die Verkaufssätze änderst du unter „Wie soll er handeln?“, den Rest nach dem Anhalten.");
            if (!laeuft)
            {
                if (Zahl(d["verlust"], "Verlustgrenze", pflicht: false, positiv: false) is double vl)
                {
                    if (vl is < 0 or > 90)
                        throw new BoersenFehler("Die Verlustgrenze muss zwischen 0 und 90 Prozent liegen (0 = aus)");
                    f.Verlust = Math.Round(vl, 2);
                    // Der Satz ist das, was beim Kauf zur Agentenregel wird – er muss mitwandern.
                    f.Satz = vl > 0
                        ? $"Verkaufen, wenn der Kurs {Fmt(vl)} Prozent unter dem Einstand liegt" : "";
                }
                if (Zahl(d["start"], "Startguthaben", pflicht: false) is double st)
                {
                    if (st is < 100 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
                    f.Start = Math.Round(st, 2);
                }
                if (Zahl(d["einsatz"], "Einsatz", pflicht: false) is double ei)
                {
                    if (ei < 1) throw new BoersenFehler("Der Einsatz je Stufe muss mindestens 1 betragen");
                    f.Einsatz = Math.Round(ei, 2);
                }
                if (Zahl(d["stufen"], "Stufenzahl", pflicht: false) is double stz)
                    f.Stufen = (int)Math.Clamp(stz, 1, 8);
                if (Zahl(d["rasterWeite"], "Rasterweite", pflicht: false, positiv: false) is double rw)
                    f.RasterWeite = rw > 0 ? Math.Clamp(rw, 0.1, 6) : 1;
                if (Text(d, "stufenprofil") is { Length: > 0 } sp)
                    f.Stufenprofil = BoersenStufen.ProfilOder(sp).Id;
            }

            // ── Die laufenden Agenten mitziehen ──
            // Ohne das stünde im Fonds etwas anderes als das, wonach gehandelt wird.
            foreach (var a in agenten)
            {
                a.VerkaufAnteil = Math.Clamp(f.VerkaufAnteil <= 0 ? 100 : f.VerkaufAnteil, 1, 100);
                a.KaufFreude = f.KaufFreude;
                a.MindestHalten = f.MindestHalten;
                a.SturmFaktor = f.SturmFaktor;
                a.SturmRaus = f.SturmRaus;
                a.Mode = f.Modus;
                // Nur nennen, was hier wirklich geändert wurde. Die Notbremse steht absichtlich
                // nicht dabei – sie ist eine eigene Regel und bleibt unangetastet.
                AgentNotiz(a, "info", $"Über den Fonds geändert: Verkauf von je {Fmt(f.VerkaufAnteil, 1)} %, "
                    + $"Kauffreude {Fmt(f.KaufFreude, 0)}, Mindesthaltedauer {f.MindestHalten} Takte, "
                    + $"Sturmwarnung {Fmt(f.SturmFaktor)}. Die Notbremse blieb unverändert.");
            }
            antwort = new
            {
                ok = true, id = f.Id, name = f.Name, laeuft,
                agenten = agenten.Count,
                hinweis = laeuft
                    ? $"Geändert – und in {agenten.Count} laufende Agenten übernommen."
                    : "Geändert.",
            };
            auftrag = Vormerken(e);
            fertig: ;
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return antwort;
    }

    /// <summary>
    /// Merkt sich, dass aus einem Fonds Agenten angelegt wurden. Die Agenten selbst legt die
    /// Oberfläche über den gewöhnlichen Weg an (/boerse/api/agent), einen je Wertpapier – damit für
    /// sie dieselben Prüfungen gelten wie für jeden anderen Agenten und diese Prüfungen nicht an
    /// zwei Stellen stehen.
    /// </summary>
    public async Task<object> FondsAngelegtAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        int wievielmal;
        lock (e)
        {
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            f.Angelegt++;
            wievielmal = f.Angelegt;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { angelegt = wievielmal };
    }

    /// <summary>
    /// Einen Fonds kaufen: für jedes seiner Wertpapiere einen Agenten mit der antrainierten
    /// Einstellung anlegen. Entweder alle oder keiner – ein halb gestarteter Fonds wäre schlimmer
    /// als gar keiner, weil das Umschichten dann auf Papiere zeigt, die es nicht gibt.
    /// </summary>
    public async Task<object> FondsKaufenAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");
        var modus = Text(d, "modus") == "auto" ? "auto" : "ask";

        // Erst lesen, was gebraucht wird – Kurse holen geht nicht unter dem Schloss.
        BoersenFonds vorlage;
        lock (e) vorlage = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
        if (vorlage.Gemeinsam is not null)
            throw new BoersenFehler($"{vorlage.Name} läuft auf neuen Kursen mit und lässt sich nicht kaufen");
        if (vorlage.Laeuft) throw new BoersenFehler($"{vorlage.Name} läuft schon. Halte ihn erst an.");
        if (vorlage.Papiere.Count == 0) throw new BoersenFehler("Dieser Fonds hat keine Wertpapiere");
        // Aus „Kaufsätze Bruteforce“: andere Agenten, kein Raster, keine Stufen, keine Kaufspanne (BoersenSpielPaket.cs)
        if (vorlage.Papiere.All(p => p.Paket is not null)) return await PaketFondsKaufenAsync(nutzer, e, s, vorlage, Pflicht(d["betrag"], "Betrag"), modus);

        // ── Die Kaufspanne ──
        // Eingegeben wird sie in Prozent, nicht als Kurs: Ein Fonds hat bis zu sechs Wertpapiere
        // mit ganz verschiedenen Kursen, ein gemeinsamer Euro-Betrag wäre dort sinnlos. Gerechnet
        // wird sie gleich unten je Papier auf einen festen Kurs um – gemessen am Einpegel-Kurs,
        // also dem Kurs in dem Augenblick, in dem der Fonds gekauft wird. Das ist derselbe Bezug,
        // den der Agent ohnehin als RefPrice festhält, und er steht danach im Tagebuch, sodass
        // nachher nachzulesen ist, welche zwei Kurse wirklich gelten.
        // positiv: false bei beiden – 0 heißt hier „keine Kaufspanne“ und ist ausdrücklich gültig,
        // wie die Fehlertexte zwei Zeilen tiefer selbst sagen („0 = aus“). Ohne das warf Zahl()
        // schon vorher „Kaufspanne nach unten muss größer 0 sein“, und der Fondskauf scheiterte im
        // Normalfall – genau derselbe Fehler wie am 25.12.2026 bei Mindesthaltedauer, Sturmwarnung
        // und Rasterweite.
        //
        // DIE REGEL, an der man es erkennt: Steht hinter dem Aufruf ein „?? 0“, dann ist 0 ein
        // gültiger Wert, und dann MUSS positiv: false dabeistehen. Zahl() prüft „positiv“ nämlich
        // vor jeder eigenen Bereichsprüfung, die danach im Code folgt.
        var kaufAbProz = Zahl(d["kaufAbProz"], "Kaufspanne nach unten", pflicht: false, positiv: false) ?? 0;
        var kaufBisProz = Zahl(d["kaufBisProz"], "Kaufspanne nach oben", pflicht: false, positiv: false) ?? 0;
        if (kaufAbProz is < 0 or > 90)
            throw new BoersenFehler("Die untere Kaufspanne muss zwischen 0 und 90 Prozent liegen (0 = aus)");
        if (kaufBisProz is < 0 or > 500)
            throw new BoersenFehler("Die obere Kaufspanne muss zwischen 0 und 500 Prozent liegen (0 = aus)");

        var betrag = Pflicht(d["betrag"], "Betrag");
        if (betrag < 4 * vorlage.Papiere.Count)
            throw new BoersenFehler($"Für {vorlage.Papiere.Count} Wertpapiere braucht es mindestens "
                + $"{Fmt(4.0 * vorlage.Papiere.Count, 0)} {s.Settings.Currency}");
        if (betrag > 1e9) throw new BoersenFehler("Der Betrag ist zu groß");
        if (betrag > s.Cash + 0.005)
            throw new BoersenFehler($"So viel Geld ist nicht da: verfügbar sind {Fmt(s.Cash)} {s.Settings.Currency}. "
                + "Der Fonds kauft nicht alles auf einmal, aber er soll nicht mehr einplanen, als du hast.");

        // Ein zusammengestellter Fonds hat je Papier eigene Regeln, sonst gelten die des Fonds.
        BoersenFonds Regeln(BoersenFondsPapier p) => p.Regeln ?? vorlage;
        int Stufen(BoersenFonds r) => Math.Clamp(r.Stufen <= 0 ? 4 : r.Stufen, 1, 10);
        double JeStufe(BoersenFonds r) => Math.Round(betrag / vorlage.Papiere.Count / Stufen(r), 2);
        if (vorlage.Papiere.Any(p => JeStufe(Regeln(p)) < 1))
            throw new BoersenFehler("Der Betrag reicht nicht: Auf alle Papiere und Stufen verteilt bliebe "
                + "weniger als 1 je Kauf übrig");

        // Die Notbremse aus dem Fonds – derselbe Satz, den das Training angezeigt hat.
        // Hat der Nutzer unter „Wie soll er handeln?“ eigene Sätze geschrieben, gelten die (BoersenSpielFondsHandeln.cs).
        // Einmal lesen, um einen falschen Satz sofort zu melden; je Agent wird gleich neu gelesen,
        // damit nicht sechs Agenten dieselben Regel-Objekte teilen (sie zählen ihre Treffer mit).
        // Die Gewinnmitnahme, falls das Training eine gefunden hat – ein zweiter Satz neben der
        // Notbremse, nicht an ihrer Stelle.
        string[] Plan(BoersenFondsPapier p) => Handelsweise(vorlage, p).Saetze;
        foreach (var p in vorlage.Papiere) BoersenAgentSatz.LesenAlle(Plan(p), pflicht: false);

        // Kurse und Namen für alle Papiere holen (einpegeln), bevor irgendetwas angelegt wird.
        var vorbereitet = new List<(BoersenFondsPapier P, string Name, string Waehrung, double Bezug)>();
        var ohneKurs = new List<string>();
        foreach (var p in vorlage.Papiere)
        {
            var meta = await BoersenKurse.MetaAsync(p.Symbol);
            var q = await BoersenKurse.KursAsync(p.Symbol, s.Settings.Currency);
            if (q.PriceBase is not double pb || pb <= 0) { ohneKurs.Add(p.Symbol); continue; }
            vorbereitet.Add((p, meta.Name ?? p.Name, q.Currency ?? s.Settings.Currency, pb));
        }
        if (ohneKurs.Count > 0)
            throw new BoersenFehler($"Für {string.Join(", ", ohneKurs)} ist gerade kein Kurs zu bekommen – "
                + "versuch es später noch einmal.");

        (string, long) auftrag;
        int angelegt;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            if (f.Laeuft) throw new BoersenFehler($"{f.Name} läuft schon");

            // Früher stand hier: Je Wertpapier nur ein Agent. Das war ein Geländer, keine
            // Notwendigkeit – der Motor rechnet längst je Agent. Beim Verkauf gilt
            // Math.Min(eigene Stücke, frei im Depot): Ein Agent kann die Stücke eines anderen gar
            // nicht anfassen, weil seine eigene HeldQty die Obergrenze ist. Zwei Fonds dürfen sich
            // deshalb dasselbe Papier teilen, und derselbe Fonds darf zweimal laufen.
            if (s.Agents.Count + vorbereitet.Count > MaxAgenten)
                throw new BoersenFehler($"Das würden {s.Agents.Count + vorbereitet.Count} Agenten – "
                    + $"erlaubt sind {MaxAgenten}. Halte einen anderen Fonds an oder lösche Agenten.");

            var jetzt = BoersenKurse.Jetzt();
            f.AgentIds.Clear();
            foreach (var (p, name, waehrung, bezug) in vorbereitet)
            {
                var r = Regeln(p);
                var fest = Handelsweise(vorlage, p).Art == "saetze";   // Sätze statt Lerner
                var (stufen, jeStufe, satz) = (Stufen(r), JeStufe(r), fest ? "" : string.Join(" / ", Plan(p)));
                var a = new BoersenAgent
                {
                    Id = NeueId(),
                    Symbol = p.Symbol,
                    Name = $"{f.Name}: {name}",
                    Currency = waehrung,
                    Created = jetzt,
                    RefPrice = bezug,
                    RefAt = jetzt,
                    Art = fest ? "saetze" : "q",
                    TaktPause = SchrittPause(vorlage, p),
                    // Der Agent denkt im Takt seines Fonds. Vorher lernte jeder Agent auf
                    // Tageskerzen, und ein Fonds aus einem feineren Takt war deshalb gar nicht
                    // kaufbar: Ein Lernfenster von 2400 Stunden-Takten hätte dort 2400 Börsentage
                    // geheißen – zehn Jahre statt vier Monaten.
                    // Auch bei eigenen Sätzen bleibt der Takt stehen, denn in ihm zählt die Pause nach dem Ausstieg.
                    Takt = p.Saetze.Count > 0 ? "" : r.Takt,
                    // Dasselbe Stufenprofil wie im Training: Sonst setzte der Agent gleichmäßig,
                    // obwohl die Zahl im Fonds mit einer ganz anderen Verteilung erzielt wurde.
                    Stufenprofil = r.Stufenprofil,
                    // Dieselbe Lageeinteilung wie im Training – sonst befragt der Agent eine
                    // Tabelle, die eine andere Marktlage meint.
                    RasterWeite = r.RasterWeite > 0 ? r.RasterWeite : 1,
                    MindestHalten = r.MindestHalten,
                    SturmFaktor = r.SturmFaktor,
                    SturmRaus = r.SturmRaus,
                    KaufFreude = r.KaufFreude,
                    KaufSatz = p.KaufSatz,
                    Amount = jeStufe,
                    MaxSteps = stufen,
                    VerkaufAnteil = Math.Clamp(r.VerkaufAnteil <= 0 ? 100 : r.VerkaufAnteil, 1, 100),
                    PauseTage = Math.Clamp(p.Pause, 0, 250),
                    // Aus Prozent wird hier ein fester Kurs: unten der um kaufAbProz gefallene,
                    // oben der um kaufBisProz gestiegene Einpegel-Kurs. 0 heißt aus.
                    KaufAb = kaufAbProz > 0 ? Math.Round(bezug * (1 - kaufAbProz / 100), 4) : 0,
                    KaufBis = kaufBisProz > 0 ? Math.Round(bezug * (1 + kaufBisProz / 100), 4) : 0,
                    Mode = modus,
                    Active = true,
                    FondsId = f.Id,
                    Regeln = BoersenAgentSatz.LesenAlle(Plan(p), pflicht: false),
                    Q = new BoersenQLernen
                    {
                        Lernfenster = Math.Clamp(p.Lernfenster, 60, 4000),
                        Episoden = Math.Clamp(p.Episoden, 1, 1000),
                        NeuAlle = Math.Clamp(p.NeuAlle <= 0 ? 20 : p.NeuAlle, 1, 250),
                        // 0 bleibt 0: Das heißt „die alte feste Abzinsung“, nicht „ungültig“.
                        Weitblick = p.Weitblick > 0 ? Math.Clamp(p.Weitblick, 3, 200) : 0,
                        Fein = p.Fein, Wissen = p.Wissen,
                    },
                };
                AgentNotiz(a, "info", $"Aus {f.Name} angelegt und bei {Fmt(bezug)} {s.Settings.Currency} eingepegelt: "
                    + $"{Fmt(jeStufe)} je Stufe, {stufen} Stufen, "
                    + (fest ? (p.Eigen is null ? $"fester Handelsplan, höchstens ein Schritt je Takt ({BoersenTakt.Lesen(r.Takt).Name})" : "deine eigenen Sätze") : $"Lernfenster {a.Q.Lernfenster}, {a.Q.Episoden} Durchgänge")
                    + (a.PauseTage > 0 ? $", Pause {a.PauseTage} {(a.Takt is "" or "1d" ? "Börsentage" : "Takte")} nach dem Ausstieg" : "")
                    + (modus == "auto" ? " – handelt selbst" : " – macht nur Vorschläge"));
                if (fest) AgentNotiz(a, "info", "Sätze: " + string.Join(" / ", Plan(p)));
                if (satz.Length > 0) AgentNotiz(a, "info", "Verkaufssätze: " + satz);
                if (a.KaufSatz.Length > 0 && !fest) AgentNotiz(a, "info", (BoersenKaufSatz.Nur(a.KaufSatz) ? "Kaufsatz als Bedingung: " : "Kaufsatz neben dem Lerner: ") + BoersenKaufSatz.Text(a.KaufSatz, [], 0));
                if (a.KaufAb > 0 || a.KaufBis > 0)
                    AgentNotiz(a, "info", "Kaufspanne: Gekauft wird nur "
                        + (a.KaufAb > 0 && a.KaufBis > 0
                            ? $"zwischen {Fmt(a.KaufAb)} und {Fmt(a.KaufBis)} {s.Settings.Currency}"
                            : a.KaufAb > 0 ? $"ab {Fmt(a.KaufAb)} {s.Settings.Currency} aufwärts"
                            : $"bis {Fmt(a.KaufBis)} {s.Settings.Currency}")
                        + $" (Einpegel-Kurs {Fmt(bezug)}"
                        + (kaufAbProz > 0 ? $", {Fmt(kaufAbProz, 0)} % nach unten" : "")
                        + (kaufBisProz > 0 ? $", {Fmt(kaufBisProz, 0)} % nach oben" : "")
                        + "). Verkaufen bleibt außerhalb der Spanne erlaubt – die Notbremse darf nie "
                        + "an einer Kaufregel hängen bleiben.");
                s.Agents.Add(a);
                f.AgentIds.Add(a.Id);
            }
            f.Laeuft = true;
            f.Gestartet = jetzt;
            f.EinsatzLive = Math.Round(vorbereitet.Sum(x => JeStufe(Regeln(x.P)) * Stufen(Regeln(x.P))), 2);
            f.Modus = modus;
            f.Angelegt++;
            angelegt = vorbereitet.Count;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new
        {
            id = vorlage.Id, name = vorlage.Name, agenten = angelegt, jeStufe = JeStufe(Regeln(vorlage.Papiere[0])), stufen = Stufen(Regeln(vorlage.Papiere[0])), modus,
            eingeplant = Math.Round(vorlage.Papiere.Sum(p => JeStufe(Regeln(p)) * Stufen(Regeln(p))), 2),
            kaufAbProz, kaufBisProz,
        };
    }

    /// <summary>
    /// Einen laufenden Fonds anhalten: Seine Agenten werden entfernt, die gekauften Stücke bleiben
    /// liegen. Sie gehören dem Spieler, nicht dem Fonds – sie einfach zu verkaufen wäre ein
    /// Eingriff ins Depot, den niemand verlangt hat.
    /// </summary>
    public async Task<object> FondsStoppenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        int weg;
        double offen;
        lock (e)
        {
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            var seine = s.Agents.Where(a => a.FondsId == f.Id).ToList();
            offen = seine.Sum(a => a.HeldQty * a.RefPrice);
            foreach (var a in seine) AgentOrdersStreichen(s, a, "Fonds angehalten");
            weg = s.Agents.RemoveAll(a => a.FondsId == f.Id);
            f.Laeuft = false;
            f.AgentIds.Clear();
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { entfernt = weg, offen = Math.Round(offen, 2) };
    }

    private static BoersenFondsZahlen? ZahlenLesen(JsonNode? n) => n is not JsonObject o ? null : new BoersenFondsZahlen
    {
        Endwert = Begrenzt(o["endwert"], -1e12, 1e12),
        Ertrag = Begrenzt(o["ertrag"], -1e6, 1e6),
        Halten = Begrenzt(o["halten"], -1e12, 1e12),
        HaltenErtrag = Begrenzt(o["haltenErtrag"], -1e6, 1e6),
        Rueckschlag = Begrenzt(o["rueckschlag"], 0, 100),
        Kaeufe = Ganz(o["kaeufe"], 0, 1_000_000),
        Verkaeufe = Ganz(o["verkaeufe"], 0, 1_000_000),
        Notbremsen = Ganz(o["notbremsen"], 0, 1_000_000),
        Umschichtungen = Ganz(o["umschichtungen"], 0, 1_000_000),
    };

    /// <summary>
    /// Eine Zahl aus der Oberfläche, auf einen Bereich gestutzt. Was keine Zahl ist, wird zu 0
    /// statt zu einem Fehler: Ein Fonds ist eine Aufzeichnung, da soll ein fehlendes Feld nicht das
    /// Speichern verhindern, nachdem das Training eine halbe Minute gerechnet hat.
    /// </summary>
    private static double Begrenzt(JsonNode? n, double von, double bis)
    {
        if (n is not JsonValue v || !v.TryGetValue<double>(out var x)) return 0;
        if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
        return Math.Round(Math.Clamp(x, von, bis), 4);
    }

    private static int Ganz(JsonNode? n, int von, int bis) => (int)Begrenzt(n, von, bis);
}
