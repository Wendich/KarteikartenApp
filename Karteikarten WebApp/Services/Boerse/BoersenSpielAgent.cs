using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// KI-Agent des Börsenspiels (Reiter „KI-Agent“, wwwroot/boerse/spiel/agent.js).
//
// Der Agent ist kein Sprachmodell, sondern eine Handvoll Sätze, die der Nutzer selbst schreibt:
//
//     „Wenn der Kurs aktuell über 5 Prozent plus steht, verkaufen“
//     „Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt“
//
// BoersenAgentSatz.Lesen übersetzt jeden Satz in eine Regel und schreibt zurück, wie er ihn
// verstanden hat; der Nutzer liest gegen, bevor der Agent loslegt. Alle 20 Sekunden – einmal je
// Motordurchlauf – holt der Agent den Kurs und geht seine Sätze durch. Verkaufssätze haben Vorrang
// vor Kaufsätzen, innerhalb einer Seite gilt der erste Satz, der greift. Jede Entscheidung steht
// mitsamt dem auslösenden Satz und den Zahlen im Tagebuch.
//
// Gemessen wird je nach Satz am eigenen Einstand, am Bezugskurs, am letzten eigenen Kauf, an der
// Tagesveränderung, am 52-Wochen-Hoch/-Tief oder an einem festen Kurs. „Stufen“ begrenzt weiterhin,
// wie oft der Agent in einer Runde nachkauft; nach dem vollständigen Verkauf wird der Bezugskurs
// auf den Verkaufskurs neu eingepegelt und die nächste Runde beginnt.
//
// Betriebsart „ask“ (Vorgabe): Der Agent handelt nicht selbst, sondern legt einen Vorschlag vor,
// den der Nutzer im Reiter bestätigt oder verwirft. Betriebsart „auto“: Er legt die Order selbst an.
//
// Der Agent führt eigene Buchhaltung (HeldQty/HeldCost) und verkauft nie mehr Stücke, als er
// selbst gekauft hat – eine von Hand aufgebaute Position im selben Wertpapier bleibt unangetastet.
//
// Den Probelauf auf alte Kurse (ohne Blick in die Zukunft) hat BoersenSpielProbelauf.cs.

public sealed partial class BoersenSpiel
{
    /// <summary>
    /// Die gelernten Modelle der Lern-Agenten. Sie stehen bewusst nicht im Spielstand: Ein Modell
    /// ist aus dem Kursverlauf jederzeit neu zu lernen, und so kann es nie veralten oder einen
    /// alten Spielstand aufblähen. Schlüssel ist Agent + Einstellungen, damit eine geänderte
    /// Einstellung sofort ein neues Modell erzwingt.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BoersenLernModell> LernModelle = new();

    /// <summary>Dasselbe für die Gewohnheitstabellen des Q-Lerners.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BoersenQModell> QModelle = new();

    /// <summary>Die längste Haltbarkeit eines gelernten Modells – siehe <see cref="Haltbar"/>.</summary>
    private const double ModellGueltig = 3600;

    /// <summary>
    /// Wie lange ein gelerntes Modell im Speicher gilt. Beim Tagestakt eine Stunde wie bisher; in
    /// feinen Takten kürzer, denn dort ist nach einer Stunde schon eine neue Kerze fertig und das
    /// Modell kennt die Lage von vorhin. Nie unter zehn Minuten – Lernen kostet Rechenzeit, und
    /// der Motor läuft alle 20 Sekunden.
    /// </summary>
    private static double Haltbar(BoersenTakt.Info takt) =>
        Math.Clamp(takt.KalenderSek, 600, ModellGueltig);

    /// <summary>
    /// Den Takt eines Agenten lesen, ohne daran zu scheitern. Steht dort Unsinn – etwa weil ein
    /// Spielstand von Hand bearbeitet wurde –, gilt der Tagestakt. Ein einzelner kaputter Agent
    /// darf den Motor nicht für alle anhalten.
    /// </summary>
    private static BoersenTakt.Info TaktOder(string? schluessel)
    {
        try { return BoersenTakt.Lesen(schluessel); }
        catch (BoersenFehler) { return BoersenTakt.Lesen("1d"); }
    }

    // Seit mehrere Agenten dasselbe Papier haben dürfen, wird die Grenze schneller erreicht: Ein
    // Korb aus fünf Papieren zweimal gekauft sind schon zehn. Das Lernen kostet je Agent rund eine
    // halbe Sekunde pro Stunde, und die Kurse kommen gesammelt (20 je Anfrage). Hundert sind also keine
    // Last – aber eine Grenze muss es geben, sonst legt ein Fehlklick in einer Schleife beliebig viele an.
    private const int MaxAgenten = 100;
    private const int MaxAgentLog = 40;
    /// <summary>So lange gilt ein Vorschlag, danach ist der Kurs ein anderer.</summary>
    private const double VorschlagGueltig = 30 * 60;

    /// <summary>
    /// Zeile ins Tagebuch. Wiederholt sich dieselbe Zeile unmittelbar (der Motor läuft alle 20 s und
    /// meldet z. B. „Nicht genug Guthaben“ sonst dauernd), wird sie nicht noch einmal geschrieben –
    /// damit bleibt auch der Spielstand unverändert und muss nicht gespeichert werden.
    /// </summary>
    private static void AgentNotiz(BoersenAgent a, string art, string text)
    {
        a.LastNote = text;
        if (a.Log.Count > 0 && a.Log[^1].Kind == art && a.Log[^1].Text == text) return;
        a.Log.Add(new BoersenAgentNotiz { Ts = Uhr(), Kind = art, Text = text });
        if (a.Log.Count > MaxAgentLog) a.Log.RemoveRange(0, a.Log.Count - MaxAgentLog);
    }

    /// <summary>
    /// Liest die Einstellungen des Lern-Agenten aus der Anfrage. null, wenn kein Feld „lernen“
    /// geschickt wurde – dann bleibt alles, wie es ist.
    /// </summary>
    public static BoersenLernen? LernenLesen(JsonNode? knoten)
    {
        if (knoten is not JsonObject d) return null;
        var e = new BoersenLernen { Aktiv = Wahr(d, "aktiv") ?? false };
        var verfahren = Text(d, "verfahren");
        e.Verfahren = verfahren == "nachbarn" ? "nachbarn" : "regression";
        e.Horizont = (int)(Zahl(d["horizont"], "Horizont", pflicht: false) ?? 5);
        if (e.Horizont is < 1 or > 60) throw new BoersenFehler("Horizont: 1 bis 60 Takte");
        e.Ziel = Zahl(d["ziel"], "Ziel", pflicht: false) ?? 2;
        if (e.Ziel is < 0.1 or > 100) throw new BoersenFehler("Ziel: 0,1 bis 100 Prozent");
        e.Lernfenster = (int)(Zahl(d["lernfenster"], "Lernfenster", pflicht: false) ?? 500);
        if (e.Lernfenster is < 60 or > 4000) throw new BoersenFehler("Lernfenster: 60 bis 4000 Takte");
        e.Nachbarn = (int)(Zahl(d["nachbarn"], "Nachbarn", pflicht: false) ?? 25);
        if (e.Nachbarn is < 3 or > 100) throw new BoersenFehler("Nachbarn: 3 bis 100");
        e.NeuAlle = (int)(Zahl(d["neuAlle"], "Neu lernen", pflicht: false) ?? 20);
        if (e.NeuAlle is < 1 or > 250) throw new BoersenFehler("Neu lernen: alle 1 bis 250 Takte");
        return e;
    }

    /// <summary>Liest die Einstellungen des Q-Lerners. null, wenn kein Feld „q“ geschickt wurde.</summary>
    public static BoersenQLernen? QLesen(JsonNode? knoten)
    {
        if (knoten is not JsonObject d) return null;
        var e = new BoersenQLernen
        {
            Lernfenster = (int)(Zahl(d["lernfenster"], "Lernfenster", pflicht: false) ?? 500),
            Episoden = (int)(Zahl(d["episoden"], "Episoden", pflicht: false) ?? 150),
            NeuAlle = (int)(Zahl(d["neuAlle"], "Neu lernen", pflicht: false) ?? 20),
            // Wie weit er vorausplant. 0 heißt: die alte feste Abzinsung 0,95 – so bleiben
            // bestehende Agenten bei dem, was sie gelernt haben, bis sie neu trainiert werden.
            Weitblick = (int)(Zahl(d["weitblick"], "Weitblick", pflicht: false, positiv: false) ?? 0),
            Fein = Wahr(d, "fein") ?? false, Wissen = Wahr(d, "wissen") ?? false,
        };
        if (e.Lernfenster is < 60 or > 4000) throw new BoersenFehler("Lernfenster: 60 bis 4000 Takte");
        if (e.Episoden is < 10 or > 1000) throw new BoersenFehler("Durchgänge: 10 bis 1000");
        if (e.Weitblick != 0 && e.Weitblick is < 3 or > 200)
            throw new BoersenFehler("Weitblick: 3 bis 200 Takte (oder 0 für die alte feste Abzinsung)");
        if (e.NeuAlle is < 1 or > 250) throw new BoersenFehler("Neu lernen: alle 1 bis 250 Takte");
        return e;
    }

    /// <summary>Die Gebühr als Anteil eines Handels – so lernt der Q-Lerner mit deinen Gebühren.</summary>
    /// <summary>
    /// Die Gebühr als Anteil eines Handels – mit dieser Zahl lernt der Q-Lerner, dass Hin und Her
    /// Geld kostet.
    ///
    /// <paramref name="betrag"/> muss der <b>wirkliche Einsatz je Stufe</b> sein. Vorher stand hier
    /// ein fester Probebetrag von 1000: Bei einem Korb aus fünf Papieren mit 10.000 Einsatz sind die
    /// Stufen aber nur 500 groß, eine feste Gebühr von 1 kostet dort also 0,2 statt 0,1 Prozent. Der
    /// Lerner hielt Handeln damit für halb so teuer, wie es ist, und handelte gemessen doppelt so
    /// oft – bei einer festen Gebühr je Handel ist das genau der Unterschied zwischen Plus und
    /// Minus. Der Anteil wird bei 5 Prozent gekappt, damit eine winzige Stufe nicht dazu führt,
    /// dass der Lerner das Handeln ganz verlernt.
    /// </summary>
    private static double GebuehrAnteil(BoersenStand s, double betrag)
    {
        var probe = betrag > 0 ? betrag : 1000;
        return Math.Clamp(Gebuehr(s, probe) / probe, 0, 0.05);
    }

    /// <summary>
    /// Lernt (oder holt aus dem Speicher) die Gewohnheitstabelle und entscheidet für jetzt.
    /// Gelernt wird im Takt des Agenten; ein Takt ist beim Tagestakt ein Börsentag, bei „1 Stunde“
    /// eine Börsenstunde. Der Takt muss derselbe sein wie im Training, sonst bedeutet das
    /// Lernfenster etwas anderes als dort.
    /// </summary>
    /// <param name="rasterWeite">
    /// Wie weit die Lageklassen gezogen werden – aus <see cref="BoersenAgent.RasterWeite"/>.
    /// </param>
    private async Task<(BoersenQModell? Modell, List<Kerze>? Kerzen, string? Hinweis)> QModellAsync(
        string agentId, string sym, BoersenQLernen e, double gebuehrAnteil, BoersenTakt.Info takt,
        double rasterWeite = 1)
    {
        List<Kerze> kerzen;
        try { kerzen = await BoersenKurse.TaktkerzenAsync(sym, takt); }
        catch (KursdienstPause) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Börsenspiel: Kurse im Takt {Takt} für Q-Lerner {Symbol} nicht verfügbar.",
                takt.Schluessel, sym);
            return (null, null, $"Kurse im Takt „{takt.Name}“ gerade nicht verfügbar");
        }
        if (kerzen.Count < BoersenQAgent.Vorlauf + 60)
            return (null, null, $"Zu wenig Kursverlauf zum Lernen ({kerzen.Count} Takte à {takt.Name})");

        // Die Rasterweite gehört in den Schlüssel: Eine Tabelle mit anderen Lagegrenzen bedeutet
        // etwas anderes, und ohne sie im Schlüssel bekäme ein umgestellter Agent die Tabelle
        // seines alten Rasters zurück – ohne jede Fehlermeldung.
        var weite = rasterWeite > 0 ? rasterWeite : 1;
        // Der Weitblick gehört in den Schlüssel: Eine Tabelle, die mit anderer Abzinsung gelernt
        // wurde, ist eine andere Tabelle. Ohne ihn bekäme ein umgestellter Agent still die alte.
        var schluessel = $"q|{agentId}|{takt.Schluessel}|{e.Lernfenster}|{e.Episoden}|r{weite:0.###}"
            + $"|w{(e.Weitblick > 0 ? e.Weitblick : BoersenQAgent.WeitblickFest)}{(e.Fein ? "|fein" : "")}{(e.Wissen ? "|wissen" : "")}";
        var jetzt = BoersenKurse.Jetzt();
        if (!QModelle.TryGetValue(schluessel, out var modell) || jetzt - modell.Gelernt > Haltbar(takt))
        {
            var grund = BoersenQAgent.Grundlagen(kerzen, weite, e.Fein, wissenWunsch: e.Wissen);
            modell = BoersenQAgent.Lernen(kerzen, kerzen.Count - 1, e, gebuehrAnteil, jetzt, grund: grund);
            if (modell is null) return (null, kerzen, "Zu wenige Lernschritte möglich");
            modell = BoersenGrundwissen.Mischen(modell, BoersenGrundwissen.Fuer(kerzen, grund, kerzen.Count - 1, e, gebuehrAnteil));
            QModelle[schluessel] = modell;
            if (QModelle.Count > 1000) QModelle.Clear();
        }
        return (modell, kerzen, null);
    }

    /// <summary>Eine eigene Abschrift der Lerneinstellungen, um außerhalb der Sperre damit zu rechnen.</summary>
    private static BoersenLernen LernAbschrift(BoersenLernen e) => new()
    {
        Aktiv = e.Aktiv, Verfahren = e.Verfahren, Horizont = e.Horizont, Ziel = e.Ziel,
        Lernfenster = e.Lernfenster, Nachbarn = e.Nachbarn,
    };

    /// <summary>
    /// Dasselbe für den Q-Lerner. Der Weitblick muss mit: Bis zum 25.12.2026 fehlte er hier, und
    /// jeder laufende Agent plante 20 Takte voraus, egal was im Training gewonnen hatte.
    /// </summary>
    private static BoersenQLernen QAbschrift(BoersenQLernen q) => new()
    {
        Lernfenster = q.Lernfenster, Episoden = q.Episoden, NeuAlle = q.NeuAlle, Weitblick = q.Weitblick, Fein = q.Fein, Wissen = q.Wissen,
    };

    private static string LernSchluessel(string agentId, BoersenLernen e) =>
        $"{agentId}|{e.Verfahren}|{e.Horizont}|{e.Ziel}|{e.Lernfenster}|{e.Nachbarn}";

    /// <summary>
    /// Lernt (oder holt aus dem Speicher) das Modell und schätzt die Zuversicht für jetzt.
    /// Gelernt wird im Takt des Agenten; der Horizont zählt also in dessen Takten.
    /// </summary>
    private async Task<(double? Zuversicht, BoersenLernModell? Modell, string? Hinweis)> ZuversichtAsync(
        string agentId, string sym, BoersenLernen e, BoersenTakt.Info takt)
    {
        List<Kerze> kerzen;
        try { kerzen = await BoersenKurse.TaktkerzenAsync(sym, takt); }
        catch (KursdienstPause) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Börsenspiel: Kurse im Takt {Takt} für Lern-Agent {Symbol} nicht verfügbar.",
                takt.Schluessel, sym);
            return (null, null, $"Kurse im Takt „{takt.Name}“ gerade nicht verfügbar");
        }
        if (kerzen.Count < BoersenLernAgent.Vorlauf + 60)
            return (null, null, $"Zu wenig Kursverlauf zum Lernen ({kerzen.Count} Takte à {takt.Name}, "
                + $"nötig sind rund {BoersenLernAgent.Vorlauf + 60})");

        var schluessel = LernSchluessel(agentId, e) + "|" + takt.Schluessel;
        var jetzt = BoersenKurse.Jetzt();
        if (!LernModelle.TryGetValue(schluessel, out var modell) || jetzt - modell.Gelernt > Haltbar(takt))
        {
            modell = BoersenLernAgent.Lernen(kerzen, kerzen.Count - 1, e, jetzt);
            if (modell is null) return (null, null, "Zu wenige Proben mit bekanntem Ausgang zum Lernen");
            LernModelle[schluessel] = modell;
            if (LernModelle.Count > 200) LernModelle.Clear();
        }
        return (BoersenLernAgent.Schaetzen(modell, kerzen, kerzen.Count - 1), modell, null);
    }

    /// <summary>
    /// Der Einsatz für einen Kauf nach dieser Regel, in der Spielwährung. Ein Satz kann einen festen
    /// Betrag nennen („für 200 Euro kaufen“) oder einen Anteil des eigenen Bestands, zum aktuellen
    /// Kurs bewertet („nachkaufen von 50 Prozent des Bestands“). Hält der Agent noch nichts, gilt
    /// der Einsatz je Stufe – sonst käme die erste Stufe nie zustande.
    /// </summary>
    private static double AgentEinsatz(BoersenAgent a, BoersenAgentRegel? r, double kurs)
    {
        var einsatz = AgentWunsch(a, r, kurs);
        if (a.TaktPause <= 0) return einsatz;
        // Nie mehr als das, was vom Anteil dieser Aktie am Fonds übrig ist, Gewinne und Verluste eingerechnet
        var frei = a.Amount * a.MaxSteps + a.Realized - a.HeldCost;
        return frei >= einsatz ? einsatz : frei >= einsatz / 2 && frei >= 1 ? Math.Round(frei, 2) : 0;
    }

    private static double AgentWunsch(BoersenAgent a, BoersenAgentRegel? r, double kurs)
    {
        if (a.Art is "risiko" or "paket") return a.Amount;       // von RisikoSchritt oder PaketSchritt ausgerechnet
        if (r?.EinsatzAnteil is double anteil && a.HeldQty > Eps && kurs > 0)
        {
            var wert = a.HeldQty * kurs * anteil / 100.0;
            if (wert >= 1) return Math.Round(wert, 2);
        }
        // Nennt der Satz keinen eigenen Betrag, entscheidet das Stufenprofil: Dieselbe Summe über
        // vier Stufen, nur anders verteilt. a.Steps ist die Zahl der schon gezogenen Stufen und
        // damit genau der Index der nächsten.
        return r?.Einsatz ?? BoersenStufen.Einsatz(a.Stufenprofil, a.Steps, a.Amount, a.MaxSteps, a.KursAbstand, a.HeldCost);
    }

    /// <summary>Durchschnittlicher Einstand des Agenten je Stück (Gebühr eingeschlossen).</summary>
    private static double? AgentEinstand(BoersenAgent a) =>
        a.HeldQty > Eps ? a.HeldCost / a.HeldQty : null;

    /// <summary>
    /// Stückzahl für eine Kaufstufe. <paramref name="kursBasis"/> ist der Kurs in der Spielwährung
    /// (Kurs.PriceBase), nicht in der Handelswährung – deshalb hier KEIN zweites Mal mit Fx rechnen.
    /// </summary>
    private static double AgentStueck(BoersenStand s, double betrag, double kursBasis, string typ)
    {
        var netto = betrag - Gebuehr(s, betrag);
        if (netto <= 0 || kursBasis <= 0) return 0;
        var bruch = s.Settings.Fractional || typ == "CRYPTOCURRENCY";
        // kleiner Puffer (0,5 %) für die Kursbewegung bis zur Ausführung
        var stueck = netto / (kursBasis * 1.005);
        return bruch ? Math.Floor(stueck * 1e6) / 1e6 : Math.Floor(stueck);
    }

    /// <summary>
    /// Liest die Sätze aus dem Anfragekörper – als Liste oder als ein Textfeld mit Zeilenumbrüchen.
    /// Gibt null zurück, wenn gar kein Feld „saetze“ geschickt wurde (dann bleibt alles, wie es ist).
    /// </summary>
    private static List<BoersenAgentRegel>? SaetzeLesen(JsonNode? knoten, bool pflicht = true)
    {
        var zeilen = knoten switch
        {
            JsonArray arr => arr.Select(x => x?.GetValue<string>() ?? "").ToList(),
            JsonValue v when v.TryGetValue<string>(out var text) => text.Split('\n').ToList(),
            _ => null,
        };
        return zeilen is null ? null : BoersenAgentSatz.LesenAlle(zeilen, pflicht);
    }

    /// <summary>
    /// Sätze nur prüfen und zurückerklären, ohne etwas zu ändern – dahinter steht das Feld
    /// „So verstehe ich das“ im Reiter.
    /// </summary>
    public static object SaetzePruefen(JsonObject d)
    {
        var zeilen = d["saetze"] switch
        {
            JsonArray arr => arr.Select(x => x?.GetValue<string>() ?? "").ToList(),
            JsonValue v when v.TryGetValue<string>(out var text) => text.Split('\n').ToList(),
            _ => new List<string>(),
        };
        var aus = new List<object>();
        var verkauf = false;
        var fehler = false;
        foreach (var z in zeilen)
        {
            if (string.IsNullOrWhiteSpace(z)) continue;
            try
            {
                var r = BoersenAgentSatz.Lesen(z);
                if (r.Side == "sell") verkauf = true;
                aus.Add(new
                {
                    satz = r.Satz, ok = true, klartext = r.Klartext, side = r.Side, mass = r.Mass,
                    massName = BoersenAgentSatz.MassName(r.Mass), hoch = r.Hoch, wert = r.Wert,
                    absolut = r.Absolut, anteil = r.Anteil, einsatz = r.Einsatz,
                    einsatzAnteil = r.EinsatzAnteil,
                });
            }
            catch (BoersenFehler f)
            {
                fehler = true;
                aus.Add(new { satz = z.Trim(), ok = false, fehler = f.Message });
            }
        }
        var hinweis = aus.Count == 0 ? "Noch kein Satz geschrieben."
            : fehler ? null
            : !verkauf ? "Es fehlt ein Satz zum Verkaufen – sonst kauft der Agent nur und steigt nie aus."
            : null;
        return new { regeln = aus, hinweis, beispiele = BoersenAgentSatz.Beispiele };
    }

    // ───────────────────────────── Einstellen („einpegeln“) ─────────────────────────────

    /// <summary>Agent anlegen oder ändern. Ohne „id“ wird ein neuer angelegt.</summary>
    public async Task<object> AgentAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");

        var betrag = Pflicht(d["amount"], "Einsatz je Stufe");
        if (betrag < 1) throw new BoersenFehler("Der Einsatz je Stufe muss mindestens 1 betragen");
        if (betrag > 1e9) throw new BoersenFehler("Der Einsatz ist zu groß");

        // Die Sätze. Fehlen sie, bleiben die bisherigen stehen (die Tabelle schickt beim Pausieren
        // nur die Felder, nicht die Sätze mit).
        // Betriebsart: „saetze“ (Vorgabe) oder „q“. Fehlt das Feld, bleibt sie, wie sie ist.
        var artWunsch = Text(d, "art") switch { "q" => "q", "saetze" => "saetze", "risiko" => "risiko", _ => null };
        // Bestand nach Risiko: Topf und verkraftbarer Einbruch (BoersenRisiko.cs)
        var topfWunsch = Zahl(d["topf"], "Topf", pflicht: artWunsch == "risiko" && id is null);
        var einbruchWunsch = Zahl(d["einbruch"], "Verkraftbarer Einbruch", pflicht: artWunsch == "risiko" && id is null);
        if (topfWunsch is < 100 or > 1e9) throw new BoersenFehler("Der Topf muss mindestens 100 betragen");
        if (einbruchWunsch is < 3 or > 80) throw new BoersenFehler("Der verkraftbare Einbruch muss zwischen 3 und 80 Prozent liegen");
        // Der Takt, in dem der Lerner denken soll. Fehlt er, bleibt es beim Tagestakt – und bei
        // einem Agenten, den es schon gibt, bleibt sein bisheriger Takt unangetastet.
        var taktWunsch = Text(d, "takt") is { Length: > 0 } tw ? BoersenTakt.Lesen(tw).Schluessel : null;
        // Das Stufenprofil aus dem Training. Ein unbekannter Name wird zu „gleich“ – lieber die
        // alte Verteilung als ein Agent, der sich wegen eines Tippfehlers nicht anlegen lässt.
        var profilWunsch = Text(d, "stufenprofil") is { Length: > 0 } pw
            ? BoersenStufen.ProfilOder(pw).Id : null;
        // Die Lageeinteilung aus dem Training. Geklammert, damit kein unsinniger Wert einen
        // Agenten blind macht: 0,2 wäre ein Raster, in dem fast jede Lage einmalig ist.
        var rasterWunsch = Zahl(d["rasterWeite"], "Rasterweite", pflicht: false, positiv: false) is double rw
            ? Math.Clamp(rw, 0.3, 3.0) : (double?)null;
        // Die Mindesthaltedauer aus dem Training. Nach oben begrenzt, damit ein Tippfehler den
        // Agenten nicht für Jahre festnagelt: 400 Takte sind im Stundentakt gut zwei Monate.
        var haltenWunsch = Zahl(d["mindestHalten"], "Mindesthaltedauer", pflicht: false, positiv: false) is double mh
            ? (int)Math.Clamp(mh, 0, 2000) : (int?)null;
        // Die Sturmwarnung aus dem Training. Geklammert: unter 1,2 wäre fast jeder Takt ein
        // Sturm, über 5 praktisch keiner.
        var sturmWunsch = Zahl(d["sturmFaktor"], "Sturmwarnung", pflicht: false, positiv: false) is double sf
            ? (sf <= 0 ? 0 : Math.Clamp(sf, 1.2, 5.0)) : (double?)null;
        var kaufSatzWunsch = BoersenKaufSatz.Pruefen(Text(d, "kaufSatz"));
        var sturmRausWunsch = d["sturmRaus"] is JsonValue sr
            && (sr.TryGetValue<bool>(out var srb) ? srb
                : sr.TryGetValue<string>(out var srs) && srs is "true" or "1" or "ja");
        var regeln = SaetzeLesen(d["saetze"], pflicht: artWunsch is not ("q" or "risiko"));
        var lernen = LernenLesen(d["lernen"]);
        var qEin = QLesen(d["q"]);
        if (id is null && regeln is null && artWunsch is not ("q" or "risiko"))
            throw new BoersenFehler("Schreibe dem Agenten mindestens einen Satz, zum Beispiel: " + BoersenAgentSatz.Beispiele[0]);
        var stufen = (int)(Zahl(d["maxSteps"], "Stufen", pflicht: false) ?? 3);
        if (stufen is < 1 or > 10) throw new BoersenFehler("Stufen: 1 bis 10");
        var verkaufAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false);
        // Kauffreude des Q-Lerners (0–100). Fehlt das Feld, bleibt sie, wie sie ist.
        var kaufFreude = Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false);
        if (kaufFreude is < 0 or > 100) throw new BoersenFehler("Die Kauffreude muss zwischen 0 und 100 liegen");
        var pauseTage = Zahl(d["pause"], "Pause", pflicht: false, positiv: false) is double pz
            ? (int)Math.Clamp(pz, 0, 250) : (int?)null;
        if (verkaufAnteil is < 1 or > 100)
            throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");
        var art = Text(d, "mode") == "auto" ? "auto" : "ask";
        var aktiv = Wahr(d, "active") ?? true;

        // Beim Anlegen das Wertpapier prüfen und gleich einpegeln
        string? sym = null, name = null, waehrung = null;
        double bezug = 0;
        if (id is null)
        {
            sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
            var meta = await BoersenKurse.MetaAsync(sym);
            name = meta.Name;
            var q = await BoersenKurse.KursAsync(sym, s.Settings.Currency);
            if (q.PriceBase is not double pb || pb <= 0)
                throw new BoersenFehler("Für dieses Wertpapier ist gerade kein Kurs verfügbar – bitte später einpegeln");
            bezug = pb;
            waehrung = q.Currency;
        }

        (string, long) auftrag;
        BoersenAgent agent;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var jetzt = BoersenKurse.Jetzt();
            if (id is null)
            {
                if (s.Agents.Count >= MaxAgenten) throw new BoersenFehler($"Höchstens {MaxAgenten} Agenten");
                // Mehrere Agenten auf demselben Papier sind erlaubt (seit 25.12.2026). Jeder führt
                // seinen eigenen Bestand, und verkaufen darf er höchstens die eigenen Stücke –
                // siehe die Verkaufsbuchung weiter unten. Gesagt wird es trotzdem, damit niemand
                // aus Versehen einen zweiten anlegt, wo er den ersten ändern wollte.
                var schon = s.Agents.Count(x => x.Symbol == sym);
                agent = new BoersenAgent
                {
                    Id = NeueId(), Symbol = sym!, Name = name!, Currency = waehrung,
                    Created = jetzt, RefPrice = bezug, RefAt = jetzt, Art = artWunsch ?? "saetze",
                    Takt = taktWunsch ?? "",
                    Stufenprofil = profilWunsch ?? "",
                    RasterWeite = rasterWunsch ?? 1,
                    MindestHalten = haltenWunsch ?? 0,
                    SturmFaktor = sturmWunsch ?? 0,
                    SturmRaus = sturmRausWunsch,
                    KaufSatz = kaufSatzWunsch,
                };
                s.Agents.Add(agent);
                AgentNotiz(agent, "info", $"Angelegt und bei {Fmt(bezug)} {s.Settings.Currency} eingepegelt"
                    + (schon > 0 ? $" – er ist der {schon + 1}. Agent auf {sym} und führt seinen eigenen Bestand" : ""));
                if (agent.Art == "q")
                    AgentNotiz(agent, "info", "Betriebsart: Q-Lerner entscheidet"
                        + (regeln is { Count: > 0 } ? " – mit Verkaufssätzen als Notbremse" : " – ohne Notbremse"));
                if (agent.Art == "risiko")
                    AgentNotiz(agent, "info", $"Betriebsart: Bestand nach Risiko – Topf {Fmt(topfWunsch ?? 0)} {s.Settings.Currency}, "
                        + $"verkraftbarer Einbruch {Fmt(einbruchWunsch ?? 0)} %");
                if (regeln is { Count: > 0 })
                    AgentNotiz(agent, "info", "Sätze: " + string.Join(" / ", regeln.Select(r => r.Satz)));
                if ((regeln?.Any(r => r.Mass == "zuversicht") ?? false) && !(lernen?.Aktiv ?? false))
                    AgentNotiz(agent, "info", "Achtung: Ein Satz spricht von der Zuversicht, das Lernen ist aber aus – "
                        + "dieser Satz greift nie, bis du das Lernen einschaltest.");
            }
            else agent = s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden");

            var warAktiv = agent.Active;
            if (agent.Mode != art) agent.RisikoRuheBis = 0;
            if (topfWunsch is double tpf) agent.Topf = Math.Round(tpf, 2);
            if (einbruchWunsch is double ebr && Math.Abs(ebr - agent.MaxEinbruch) > 0.001)
            {
                if (id is not null)
                {
                    AgentNotiz(agent, "info", $"Verkraftbarer Einbruch: jetzt {Fmt(ebr)} %");
                    agent.Pending.Clear();           // offene Vorschläge gehören zur alten Grenze
                }
                agent.MaxEinbruch = ebr;
                agent.RisikoRuheBis = 0;
            }
            (agent.Amount, agent.MaxSteps, agent.Mode, agent.Active)
                = (Math.Round(betrag, 2), stufen, art, aktiv);
            if (pauseTage is int pt && agent.PauseTage != pt)
            {
                AgentNotiz(agent, "info", pt == 0
                    ? "Pause nach dem Ausstieg: aus"
                    : $"Pause nach dem Ausstieg: {pt} Börsentage, bevor er wieder kauft");
                agent.PauseTage = pt;
                if (pt == 0) agent.PauseAb = 0;
            }
            if (verkaufAnteil is double va)
            {
                if (id is not null && Math.Abs(agent.VerkaufAnteil - va) > 0.001)
                    AgentNotiz(agent, "info", va >= 100
                        ? "Verkaufsanteil: wieder der ganze Bestand"
                        : $"Verkaufsanteil: Ein Verkauf umfasst nur noch {Fmt(va)} Prozent des Bestands");
                agent.VerkaufAnteil = va;
            }
            if (kaufFreude is double kf)
            {
                if (id is not null && Math.Abs(agent.KaufFreude - kf) > 0.001)
                    AgentNotiz(agent, "info", kf <= 0
                        ? "Kauffreude: aus – der Q-Lerner entscheidet wieder allein"
                        : $"Kauffreude: {Fmt(kf, 0)} – er kauft auch, wenn „kaufen“ knapp hinter „halten“ liegt");
                agent.KaufFreude = kf;
            }
            if (regeln is not null)
            {
                var vorher = string.Join(" | ", agent.Regeln.Select(r => r.Satz));
                agent.Regeln = regeln;
                if (id is not null && vorher != string.Join(" | ", regeln.Select(r => r.Satz)))
                {
                    AgentNotiz(agent, "info", "Sätze geändert: " + string.Join(" / ", regeln.Select(r => r.Satz)));
                    // Offene Vorschläge stammen noch aus den alten Sätzen.
                    agent.Pending.Clear();
                }
            }
            if (taktWunsch is not null && taktWunsch != (agent.Takt is { Length: > 0 } ? agent.Takt : "1d"))
            {
                agent.Takt = taktWunsch == "1d" ? "" : taktWunsch;
                // Das gelernte Modell gehört zum alten Takt; der Schlüssel enthält den Takt, es
                // wird also ohnehin neu gelernt. Gesagt werden muss es trotzdem: Ein Lernfenster
                // von 2400 bedeutet im neuen Takt etwas anderes als im alten.
                AgentNotiz(agent, "info", $"Takt: {BoersenTakt.Lesen(agent.Takt).Name} – "
                    + "ein Lernschritt zählt ab jetzt so lang, und der Lerner fängt von vorn an");
            }
            if (rasterWunsch is double rwNeu && Math.Abs(rwNeu - agent.RasterWeite) > 0.005)
            {
                agent.RasterWeite = rwNeu;
                AgentNotiz(agent, "info", $"Lageeinteilung auf {Fmt(rwNeu, 2)} gestellt – er lernt einmal neu");
            }
            if (sturmWunsch is double sfNeu && Math.Abs(sfNeu - agent.SturmFaktor) > 0.005)
            {
                agent.SturmFaktor = sfNeu;
                agent.SturmRaus = sturmRausWunsch;
                AgentNotiz(agent, "info", sfNeu > 0
                    ? $"Sturmwarnung: Ab der {Fmt(sfNeu, 1)}-fachen üblichen Bewegung "
                        + (agent.SturmRaus ? "steigt er aus und bleibt draußen." : "steigt er nicht mehr ein.")
                        + " Die Notbremse gilt davon unberührt weiter."
                    : "Sturmwarnung aufgehoben – er handelt wieder auch in unruhigen Zeiten");
            }
            if (haltenWunsch is int mhNeu && mhNeu != agent.MindestHalten)
            {
                agent.MindestHalten = mhNeu;
                AgentNotiz(agent, "info", mhNeu > 0
                    ? $"Mindesthaltedauer: {mhNeu} Takte – er verkauft nach einem Kauf so lange nicht "
                        + "freiwillig. Die Notbremse gilt weiter."
                    : "Mindesthaltedauer aufgehoben – er darf wieder jederzeit verkaufen");
            }
            if (profilWunsch is not null && profilWunsch != BoersenStufen.ProfilOder(agent.Stufenprofil).Id)
            {
                agent.Stufenprofil = profilWunsch == "gleich" ? "" : profilWunsch;
                var pr = BoersenStufen.ProfilOder(agent.Stufenprofil);
                AgentNotiz(agent, "info", $"Stufenprofil: {pr.Name} – "
                    + string.Join(" / ", pr.Gewichte.Select(w => Fmt(w * agent.Amount))) + $" {s.Settings.Currency}");
            }
            if (artWunsch is not null && artWunsch != agent.Art)
            {
                agent.Art = artWunsch;
                if (id is not null)
                    AgentNotiz(agent, "info", artWunsch == "q"
                        ? "Betriebsart: Q-Lerner entscheidet – deine Verkaufssätze bleiben als Notbremse aktiv, Kaufsätze ruhen"
                        : "Betriebsart: Es entscheiden wieder deine Sätze");
            }
            if (qEin is not null)
            {
                var altQ = agent.Q;
                qEin.Gelernt = altQ.Gelernt; qEin.Lagen = altQ.Lagen; qEin.Schritte = altQ.Schritte;
                qEin.Lage = altQ.Lage; qEin.Aktion = altQ.Aktion; qEin.Werte = altQ.Werte; qEin.Besuche = altQ.Besuche;
                // Eine noch offene Seite von früher kennt das Feld nicht; dann bleibt der alte Wert.
                if ((d["q"] as JsonObject)?.ContainsKey("weitblick") != true) qEin.Weitblick = altQ.Weitblick;
                if ((d["q"] as JsonObject)?.ContainsKey("fein") != true) qEin.Fein = altQ.Fein;
                if ((d["q"] as JsonObject)?.ContainsKey("wissen") != true) qEin.Wissen = altQ.Wissen;
                agent.Q = qEin;
            }
            if (lernen is not null)
            {
                // Stand und Gelerntes mitnehmen, die Einstellungen ersetzen
                var alt = agent.Lernen;
                var warLernen = alt.Aktiv;
                lernen.Stand = alt.Stand; lernen.Gelernt = alt.Gelernt; lernen.Proben = alt.Proben;
                lernen.Grundrate = alt.Grundrate; lernen.Treffgenauigkeit = alt.Treffgenauigkeit;
                agent.Lernen = lernen;
                if (id is not null && warLernen != lernen.Aktiv)
                    AgentNotiz(agent, "info", lernen.Aktiv
                        ? $"Lernen eingeschaltet ({(lernen.Verfahren == "nachbarn" ? "ähnlichste Lagen" : "gewichtete Merkmale")}, "
                            + $"Ziel +{Fmt(lernen.Ziel)} % in {lernen.Horizont} Takten)"
                        : "Lernen ausgeschaltet");
            }
            if (id is not null && warAktiv != aktiv)
                AgentNotiz(agent, "info", aktiv ? "Fortgesetzt" : "Pausiert");
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = agent.Id, refPrice = agent.RefPrice };
    }

    /// <summary>Bezugskurs neu auf den aktuellen Kurs setzen („einpegeln“).</summary>
    public async Task<object> AgentPegelnAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        string sym;
        lock (e)
            sym = (s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden")).Symbol;
        var q = await BoersenKurse.KursAsync(sym, s.Settings.Currency);
        if (q.PriceBase is not double kurs || kurs <= 0) throw new BoersenFehler("Gerade ist kein Kurs verfügbar");

        (string, long) auftrag;
        lock (e)
        {
            var a = s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden");
            a.RefPrice = kurs;
            a.RefAt = BoersenKurse.Jetzt();
            a.LastBuyPrice = null;
            AgentNotiz(a, "info", $"Neu eingepegelt bei {Fmt(kurs)} {s.Settings.Currency}");
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { refPrice = kurs };
    }

    public async Task AgentLoeschenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            var weg = s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden");
            // Noch offene Orders dieses Agenten streichen, damit kein Geld gebunden bleibt
            foreach (var o in s.Orders.Where(o => o.Status == "open" && o.Agent == weg.Id))
            {
                o.Status = "cancelled";
                o.Reason = "KI-Agent gelöscht";
                o.ClosedAt = BoersenKurse.Jetzt();
                o.Reserved = 0;
            }
            s.Agents.Remove(weg);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    // ───────────────────────────── Vorschlag bestätigen oder verwerfen ─────────────────────────────

    /// <summary>Einen offenen Vorschlag ausführen (<paramref name="ok"/> = true) oder verwerfen.</summary>
    public async Task<object> AgentVorschlagAsync(string nutzer, string? id, string? vorschlagId, bool ok)
    {
        var (e, s) = await SpielAsync(nutzer);
        string sym;
        (string, long)? verworfen = null;
        lock (e)
        {
            var agent = s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden");
            var v = agent.Pending.FirstOrDefault(x => x.Id == vorschlagId) ?? throw new BoersenFehler("Vorschlag nicht gefunden");
            sym = agent.Symbol;
            if (!ok)
            {
                agent.Pending.Remove(v);
                AgentNotiz(agent, "skip", "Vorschlag verworfen");
                // Das Ziel gilt weiter – ohne Ruhe käme derselbe Vorschlag nach 20 Sekunden wieder.
                if (agent.Art == "risiko") agent.RisikoRuheBis = BoersenKurse.Jetzt() + 7 * 86400;
                verworfen = Vormerken(e);
            }
        }
        if (verworfen is { } vw)
        {
            await SchreibenAsync(nutzer, e, vw);
            return new { ok = true, ausgefuehrt = false, note = "Vorschlag verworfen" };
        }

        var q = await BoersenKurse.KursAsync(sym, s.Settings.Currency);
        if (q.PriceBase is not double kurs || kurs <= 0) throw new BoersenFehler("Gerade ist kein Kurs verfügbar");

        (string, long)? auftrag;
        string meldung;
        bool getan;
        lock (e)
        {
            var agent = s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden");
            var v = agent.Pending.FirstOrDefault(x => x.Id == vorschlagId) ?? throw new BoersenFehler("Vorschlag nicht gefunden");
            agent.Pending.Remove(v);
            if (BoersenKurse.Jetzt() > v.Until)
            {
                AgentNotiz(agent, "skip", "Vorschlag war abgelaufen – der Kurs hat sich bewegt");
                meldung = "Der Vorschlag ist abgelaufen. Der Agent legt beim nächsten Durchlauf einen neuen vor.";
                getan = false;
            }
            else
            {
                meldung = AgentHandeln(s, agent, v.Side, kurs, q, v.Reason,
                    v.Side == "buy" && v.Amount > 0 ? v.Amount : agent.Amount,
                    v.Anteil > 0 ? v.Anteil : 100) ?? "Ausgeführt";
                getan = true;
            }
            Kuerzen(s);
            auftrag = Vormerken(e);
        }
        if (auftrag is { } a) await SchreibenAsync(nutzer, e, a);
        return new { ok = true, ausgefuehrt = getan, note = meldung };
    }

    // ───────────────────────────── Handeln ─────────────────────────────

    /// <summary>
    /// Legt die Order des Agenten an und schreibt seine eigene Buchhaltung fort.
    /// Gibt die Meldung zurück, die im Tagebuch steht. Aufruf immer unter lock(e).
    /// </summary>
    private static string? AgentHandeln(BoersenStand s, BoersenAgent a, string seite, double kurs, Kurs q,
        string grund, double einsatz, double anteilPct)
    {
        var waehrung = s.Settings.Currency;
        if (a.OpenOrders.Count > 0)
        {
            var warte = "Es ist noch eine eigene Order offen – der Agent wartet sie erst ab";
            AgentNotiz(a, "skip", warte);
            return warte;
        }
        // kurs ist die Spielwährung (Kurs.PriceBase). Die Order-Ausführung rechnet dagegen in der
        // Handelswährung und multipliziert selbst mit Fx – dafür brauchen die Kerzen q.Price.
        if (q.Price is not double handel || handel <= 0)
        {
            AgentNotiz(a, "skip", "Kurs gerade nicht verfügbar");
            return "Kurs gerade nicht verfügbar";
        }
        if (seite == "buy")
        {
            var stueck = AgentStueck(s, einsatz, kurs, q.Type ?? "");
            var verfuegbar = s.Cash - ReserviertesGeld(s);
            if (stueck <= 0)
            {
                var text = s.Settings.Fractional || q.Type == "CRYPTOCURRENCY"
                    ? "Einsatz deckt die Gebühr nicht"
                    : "Einsatz reicht nicht für 1 Stück (Bruchstücke in den Einstellungen erlauben)";
                AgentNotiz(a, "skip", text);
                return text;
            }
            if (einsatz > verfuegbar + 0.005)
            {
                var text = $"Nicht genug Guthaben ({Fmt(einsatz)} {waehrung} nötig, {Fmt(verfuegbar)} frei)";
                AgentNotiz(a, "skip", text);
                return text;
            }
            var o = NeueOrder(a.Symbol, a.Name, q.Currency, "buy", "market", stueck, reserviert: einsatz);
            o.Agent = a.Id;
            s.Orders.Add(o);
            if (q.Open || s.Settings.AfterHours)
                OrderVerarbeiten(s, o, [new Kerze(Uhr(), handel, handel, handel, handel, Pseudo: true)], q.Fx);
            if (o.Status == "filled")
            {
                var text = AgentKaufBuchen(s, a, o, einsatz) + $" – {grund}";
                AgentNotiz(a, "buy", text);
                return text;
            }
            if (o.Status == "open")
            {
                // Börse zu: der Motor führt die Order zur Eröffnung aus. Bis dahin merkt der Agent
                // sie sich, damit AgentNachtragen sie danach in seine Buchhaltung übernimmt.
                a.OpenOrders.Add(o.Id);
                var text = $"Kauforder über {Fmt(stueck, 6).TrimEnd('0').TrimEnd(',')} Stück angelegt – "
                    + $"wird zur Börsenöffnung ausgeführt ({grund})";
                AgentNotiz(a, "buy", text);
                return text;
            }
            AgentNotiz(a, "skip", o.Reason ?? "Kauf abgelehnt");
            return o.Reason;
        }

        // Verkaufen: nie mehr als die eigenen Stücke und nie mehr, als tatsächlich frei ist
        var frei = s.Positions.TryGetValue(a.Symbol, out var pos)
            ? Math.Max(0, pos.Qty - ReservierteStuecke(s, a.Symbol)) : 0;
        var gewollt = a.HeldQty * Math.Clamp(anteilPct, 1, 100) / 100.0;
        // Teilverkauf nur, wenn danach noch etwas übrig bleibt; sonst lieber ganz raus.
        if (a.HeldQty - gewollt <= Eps) gewollt = a.HeldQty;
        var menge = Math.Min(gewollt, frei);
        if (!s.Settings.Fractional && q.Type != "CRYPTOCURRENCY") menge = Math.Floor(menge);
        if (menge <= Eps)
        {
            var text = "Nichts zu verkaufen – die Stücke sind bereits weg, in einer anderen Order gebunden oder der Anteil ergäbe weniger als 1 Stück";
            AgentNotiz(a, "skip", text);
            return text;
        }
        var so = NeueOrder(a.Symbol, a.Name, q.Currency, "sell", "market", menge);
        so.Agent = a.Id;
        s.Orders.Add(so);
        if (q.Open || s.Settings.AfterHours)
            OrderVerarbeiten(s, so, [new Kerze(Uhr(), handel, handel, handel, handel, Pseudo: true)], q.Fx);
        if (so.Status == "filled")
        {
            var text = AgentVerkaufBuchen(s, a, so, menge) + $" – {grund}";
            AgentNotiz(a, "sell", text);
            return text;
        }
        if (so.Status == "open")
        {
            a.OpenOrders.Add(so.Id);
            var text = $"Verkaufsorder über {Fmt(menge, 6).TrimEnd('0').TrimEnd(',')} Stück angelegt – "
                + $"wird zur Börsenöffnung ausgeführt ({grund})";
            AgentNotiz(a, "sell", text);
            return text;
        }
        AgentNotiz(a, "skip", so.Reason ?? "Verkauf abgelehnt");
        return so.Reason;
    }

    /// <summary>Einen ausgeführten Kauf des Agenten in seine eigene Buchhaltung übernehmen.</summary>
    private static string AgentKaufBuchen(BoersenStand s, BoersenAgent a, BoersenOrder o, double? einsatz = null)
    {
        var t = s.Transactions.LastOrDefault(x => x.OrderId == o.Id);
        var bezahlt = t?.Total ?? einsatz ?? a.Amount;
        var kursBasis = t is not null ? t.Price * t.Fx : a.RefPrice;
        if (a.HeldQty <= Eps) a.RundeSeit = Uhr();
        a.HeldQty += o.Qty;
        a.HeldCost += bezahlt;
        // Ab jetzt läuft die Mindesthaltedauer. Auch ein Nachkauf setzt sie neu – wer gerade
        // nachgelegt hat, sollte erst recht nicht im nächsten Takt wieder verkaufen.
        a.LetzterKaufZeit = Uhr();
        a.LastBuyPrice = kursBasis;          // immer in Spielwährung
        // Das Hoch seit dem Einstieg beginnt beim Kaufkurs – eine nachgezogene Bremse darf im Takt
        // des Kaufs nicht schon auslösen, bloß weil vorher nichts gemerkt war.
        if (kursBasis > a.HighSinceBuy) a.HighSinceBuy = kursBasis;
        // Wie groß diese Stufe war, bevor Steps weiterzählt – sonst stünde im Tagebuch die Größe
        // der nächsten statt der gerade gekauften.
        var verhaeltnis = BoersenStufen.Verhaeltnis(a.Stufenprofil, a.Steps, a.MaxSteps);
        a.Steps++;
        a.Buys++;
        var wie = Math.Abs(verhaeltnis - 1) < 0.01 ? ""
            : $" – {BoersenStufen.Groessenwort(verhaeltnis)} für eine Stufe "
                + $"({Fmt(verhaeltnis, 2)}× der gleichen Stufe, Profil „{BoersenStufen.ProfilOder(a.Stufenprofil).Name}“)";
        return $"{(a.Art is "risiko" or "paket" ? "" : $"Stufe {a.Steps}: ")}{Fmt(o.Qty, 6).TrimEnd('0').TrimEnd(',')} Stück zu {Fmt(kursBasis)} {s.Settings.Currency} gekauft{wie}";
    }

    /// <summary>Einen ausgeführten Verkauf des Agenten buchen und die Runde abschließen.</summary>
    private static string AgentVerkaufBuchen(BoersenStand s, BoersenAgent a, BoersenOrder o, double menge)
    {
        var w = s.Settings.Currency;
        var t = s.Transactions.LastOrDefault(x => x.OrderId == o.Id);
        var kursBasis = t is not null ? t.Price * t.Fx : a.RefPrice;
        var erloes = t?.Total ?? menge * kursBasis;
        var vorher = a.HeldQty;
        var anteil = a.HeldQty > Eps ? Math.Min(1, menge / a.HeldQty) : 1;
        var einsatz = a.HeldCost * anteil;
        var runde = erloes - einsatz;
        a.Realized += runde;
        a.HeldQty -= menge;
        a.HeldCost -= einsatz;
        a.LetzterVerkaufZeit = Uhr();
        if (a.HeldQty <= Eps) { a.HeldQty = 0; a.HeldCost = 0; a.HighSinceBuy = 0; }
        a.Sells++;
        // Bleibt nur noch ein Krümel übrig (unter einem Zwanzigstel), gilt die Runde als beendet:
        // Sonst würde ein Satz wie „99 Prozent verkaufen“ den Agenten mit gezogenen Stufen stehen
        // lassen, und er könnte nie wieder kaufen. Der Rest bleibt natürlich liegen.
        if (a.HeldQty > Eps && a.HeldQty > vorher * RundenRest)
        {
            // Teilverkauf: Die Runde läuft weiter und der Bezugskurs bleibt stehen – aber die
            // Stufen folgen dem Bestand. Wer die Hälfte verkauft, hat auch nur noch die Hälfte
            // seines Einsatzes im Markt; blieben die Stufen gezogen, könnte er bis zum Ende der
            // Runde nicht wieder nachkaufen, und sein Handel bräche mitten im Lauf ab.
            a.Steps = (int)Math.Floor(a.Steps * (a.HeldQty / vorher));
            return $"Teilverkauf von {Fmt(menge, 6).TrimEnd('0').TrimEnd(',')} Stück zu {Fmt(kursBasis)} {w}, "
                + $"davon {(runde >= 0 ? "+" : "")}{Fmt(runde)} {w}; es bleiben {Fmt(a.HeldQty, 6).TrimEnd('0').TrimEnd(',')} Stück"
                + (a.Art is "risiko" or "paket" ? "" : $" (Stufe {a.Steps} von {a.MaxSteps})");
        }
        a.Steps = 0;
        a.LastBuyPrice = null;
        a.RefPrice = kursBasis;              // Runde zu Ende: hier wird neu eingepegelt
        a.RefAt = Uhr();
        if (a.PauseTage > 0) a.PauseAb = a.RefAt;   // ab jetzt läuft die Pause
        var rest = a.HeldQty > Eps ? $"; es bleiben {Fmt(a.HeldQty, 6).TrimEnd('0').TrimEnd(',')} Stück liegen" : "";
        return $"Verkauft zu {Fmt(kursBasis)} {w}, Runde {(runde >= 0 ? "+" : "")}{Fmt(runde)} {w}"
            + $"{rest}; neu eingepegelt bei {Fmt(kursBasis)} {w}";
    }

    /// <summary>
    /// Hält die eigene Buchhaltung mit der wirklichen Position in Deckung: Hat der Nutzer die Stücke
    /// von Hand verkauft, darf der Agent sie nicht weiter als seinen Bestand führen. Aufruf unter lock(e).
    /// </summary>
    private static void AgentNachtragen(BoersenStand s, BoersenAgent a)
    {
        // Orders, die bei geschlossener Börse offen blieben: jetzt nachbuchen
        foreach (var id in a.OpenOrders.ToList())
        {
            var o = s.Orders.FirstOrDefault(x => x.Id == id);
            if (o is null) { a.OpenOrders.Remove(id); continue; }
            if (o.Status == "open") continue;
            a.OpenOrders.Remove(id);
            if (o.Status == "filled")
                AgentNotiz(a, o.Side, o.Side == "buy"
                    ? AgentKaufBuchen(s, a, o) + " (zur Börsenöffnung)"
                    : AgentVerkaufBuchen(s, a, o, o.Qty) + " (zur Börsenöffnung)");
            else
                AgentNotiz(a, "skip", $"Eigene Order {(o.Status == "rejected" ? "abgelehnt" : o.Status == "expired" ? "abgelaufen" : "gestrichen")}: {o.Reason ?? "–"}");
        }

        var vorhanden = s.Positions.TryGetValue(a.Symbol, out var pos) ? pos.Qty : 0;
        if (a.HeldQty > vorhanden + Eps)
        {
            a.HeldCost = vorhanden > Eps ? a.HeldCost * (vorhanden / a.HeldQty) : 0;
            a.HeldQty = vorhanden;
            if (a.HeldQty <= Eps) { a.HeldQty = 0; a.HeldCost = 0; a.Steps = 0; a.LastBuyPrice = null; }
        }
    }

    // ───────────────────────────── Motor ─────────────────────────────

    /// <summary>
    /// Einmal je Motordurchlauf (alle 20 s): prüft für jeden aktiven Agenten die Schwellen und
    /// handelt beziehungsweise legt einen Vorschlag vor.
    /// </summary>
    private async Task AgentenAusfuehrenAsync()
    {
        var jetzt = BoersenKurse.Jetzt();
        var offen = new List<(string Nutzer, Eintrag E, string Agent, string Symbol, string Basis,
            double[] Fenster, BoersenLernen? Lernen, BoersenQLernen? Q, double Einsatz,
            BoersenTakt.Info Takt, double RasterWeite, bool Risiko, bool Paket)>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                foreach (var a in s.Agents.Where(a => a.Active && !MussNachholen(a, jetzt)))
                    offen.Add((nutzer, e, a.Id, a.Symbol, s.Settings.Currency,
                        [.. a.Regeln.Where(r => r.Aktiv && r.Mass == "zeitraum").Select(r => r.Fenster).Distinct()],
                        a.Lernen.Aktiv && a.Regeln.Any(r => r.Aktiv && r.Mass == "zuversicht")
                            ? LernAbschrift(a.Lernen) : null,
                        a.Art == "q" ? QAbschrift(a.Q) : null,
                        // Der Einsatz je Stufe: Damit lernt der Q-Lerner, was ein Handel ihn kostet.
                        a.Amount,
                        // Der Takt des Agenten. Ein unbekannter Schlüssel darf den Motor nicht
                        // anhalten – dann lieber der Tagestakt, so wie es vor dem 25.12.2026 war.
                        TaktOder(a.Takt),
                        // Die Lageeinteilung seines Q-Lerners. 0 oder Unsinn heißt: die gemessene.
                        a.RasterWeite > 0 ? a.RasterWeite : 1, a.Art == "risiko", a.Art == "paket"));
            }
        if (offen.Count == 0) return;

        // Alle Kurse in Sammelabfragen vorab holen, sonst fragte jeder Agent einzeln. Die Stammdaten zuerst: Sie sagen, ob ein Kurs in Pence kommt.
        var bekannt = new List<string>();
        foreach (var sym in offen.Select(x => x.Symbol).Distinct())
            try { await BoersenKurse.MetaAsync(sym); bekannt.Add(sym); }
            catch (KursdienstPause) { throw; }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Börsenspiel: Stammdaten für {Symbol} nicht verfügbar.", sym); }
        await BoersenKurse.PreiseAsync(bekannt);

        foreach (var (nutzer, e, agentId, sym, basis, fenster, lernen, qEin, einsatzJeStufe, takt, rasterWeite, risiko, paket) in offen)
        {
            Kurs q;
            try { q = await BoersenKurse.KursAsync(sym, basis); }
            catch (KursdienstPause) { throw; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Börsenspiel: Kurs für Agent {Symbol} nicht verfügbar.", sym);
                continue;
            }
            if (q.PriceBase is not double kurs || kurs <= 0) continue;

            // Sätze mit Zeitraum brauchen den Kurs von damals. Das wird hier – außerhalb der Sperre –
            // einmal je Zeitraum geholt (die Kursreihen liegen im Zwischenspeicher).
            var damals = new Dictionary<double, double?>();
            foreach (var f in fenster)
            {
                try { damals[f] = await BoersenKurse.KursVorAsync(sym, f); }
                catch (KursdienstPause) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Börsenspiel: Kursverlauf für Agent {Symbol} nicht verfügbar.", sym);
                    damals[f] = null;
                }
            }

            // Lern-Agent: Modell lernen beziehungsweise aus dem Speicher holen und schätzen.
            (double? Zuversicht, BoersenLernModell? Modell, string? Hinweis) lern = (null, null, null);
            if (lernen is not null) lern = await ZuversichtAsync(agentId, sym, lernen, takt);

            // Q-Lerner: Gewohnheitstabelle lernen beziehungsweise aus dem Speicher holen.
            BoersenQModell? qModell = null;
            List<Kerze>? qKerzen = null;
            string? qHinweis = null;
            if (qEin is not null)
            {
                double gebuehr;
                lock (e)
                {
                    if (e.Stand is not { } st || e.Geloescht) continue;
                    gebuehr = GebuehrAnteil(st, einsatzJeStufe);
                }
                (qModell, qKerzen, qHinweis) = await QModellAsync(agentId, sym, qEin, gebuehr, takt, rasterWeite);
            }

            // Bestand nach Risiko: braucht nur die Tageskerzen, gelernt wird nichts.
            if (risiko)
            {
                try { qKerzen = await BoersenKurse.TageskerzenAsync(sym); }
                catch (KursdienstPause) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Börsenspiel: Tageskerzen für Agent {Symbol} nicht verfügbar.", sym);
                }
            }

            SuchMarkt? markt = null;
            if (paket)
            {
                try { markt = await PaketMarktAsync(sym, jetzt); }
                catch (KursdienstPause) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Börsenspiel: Kurse für Paket-Agent {Symbol} nicht verfügbar.", sym); }
                if (markt is null) continue;
            }

            (string, long)? auftrag = null;
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var a = s.Agents.FirstOrDefault(x => x.Id == agentId);
                if (a is null || !a.Active) continue;
                a.GeprueftBis = jetzt;
                var vorher = (a.Steps, a.HeldQty, a.Pending.Count, a.RefPrice, a.Log.Count,
                    Treffer: a.Regeln.Sum(r => r.Treffer));

                AgentNachtragen(s, a);
                if (lernen is not null)
                {
                    a.Lernen.Stand = lern.Zuversicht;
                    a.Lernen.Hinweis = lern.Hinweis;
                    if (lern.Modell is { } m)
                        (a.Lernen.Gelernt, a.Lernen.Proben, a.Lernen.Grundrate, a.Lernen.Treffgenauigkeit)
                            = (m.Gelernt, m.Anzahl, m.Grundrate, m.Treffgenauigkeit);
                }
                // Abgelaufene Vorschläge wegräumen
                if (a.Pending.RemoveAll(v => jetzt > v.Until) > 0)
                    AgentNotiz(a, "skip", "Vorschlag abgelaufen – der Kurs hat sich weiterbewegt");

                var schrittJetzt = a.Art == "paket" ? PaketSchritt(s, a, markt, q, jetzt) : AgentEntscheiden(s, a, kurs, q, f => damals.GetValueOrDefault(f),
                    qModell, qKerzen, (qKerzen?.Count ?? 0) - 1, qHinweis, takt, jetzt);
                if (a.Auslaufen && schrittJetzt is { Seite: "buy" }) schrittJetzt = null;

                if (a.Pending.Count == 0 && a.OpenOrders.Count == 0
                    && schrittJetzt is { } schritt
                    // Hängt der Betrag am Kurs und ist das vorgesehene Geld aufgebraucht, gibt es nichts zu kaufen.
                    && (schritt.Seite != "buy" || AgentEinsatz(a, schritt.Regel, kurs) > 0))
                {
                    var einsatz = AgentEinsatz(a, schritt.Regel, kurs);
                    // Der Satz hat Vorrang; sagt er nichts (oder entscheidet der Q-Lerner), gilt
                    // der Verkaufsanteil des Agenten.
                    var anteil = schritt.Regel is { Side: "sell" } rr && rr.Anteil < 100
                        ? rr.Anteil : Math.Clamp(a.VerkaufAnteil, 1, 100);
                    // Verkauft der Lerner selbst, darf der Anteil am Kurs hängen; ein Satz wie die Notbremse nicht.
                    if (schritt.Regel is null) anteil = BoersenStufen.VerkaufAnteil(a.Stufenprofil, anteil, a.KursAbstand);
                    if (a.TaktPause > 0) anteil = BoersenStufen.Anteil(a.HeldQty, anteil, kurs, a.Amount);   // kleine Reste gehen mit raus, wie in der Prüfung
                    if (schritt.Regel is { } getroffen)
                    {
                        getroffen.Treffer++;
                        getroffen.Zuletzt = jetzt;
                    }
                    if (a.Mode == "auto") AgentHandeln(s, a, schritt.Seite, kurs, q, schritt.Grund, einsatz, anteil);
                    else
                    {
                        var stueck = schritt.Seite == "buy"
                            ? AgentStueck(s, einsatz, kurs, q.Type ?? "")
                            : a.HeldQty * anteil / 100.0;
                        var satzText = schritt.Regel?.Satz ?? (a.Art == "risiko" ? "Bestand nach Risiko" : a.Art == "paket" ? "Kaufsätze Bruteforce" : "Q-Lerner");
                        a.Pending.Add(new BoersenAgentVorschlag
                        {
                            Id = NeueId(8), Ts = jetzt, Until = jetzt + VorschlagGueltig, Side = schritt.Seite,
                            Qty = stueck, Price = kurs, Amount = schritt.Seite == "buy" ? einsatz : 0,
                            Anteil = anteil, Satz = satzText, Reason = schritt.Grund,
                        });
                        AgentNotiz(a, "ask", $"Vorschlag: {(schritt.Seite == "buy" ? "kaufen" : "verkaufen")} zu {Fmt(kurs)} {basis} – {schritt.Grund}");
                    }
                }
                var ausgelaufen = AuslaufenPruefen(s, a, nutzer);
                // Nur speichern, wenn sich wirklich etwas getan hat – der Motor läuft alle 20 Sekunden.
                if (ausgelaufen || (a.Steps, a.HeldQty, a.Pending.Count, a.RefPrice, a.Log.Count,
                    Treffer: a.Regeln.Sum(r => r.Treffer)) != vorher)
                {
                    a.LastRun = jetzt;
                    Kuerzen(s);
                    auftrag = Vormerken(e);
                }
                else if (jetzt - _herzschlag.GetValueOrDefault(nutzer) > HerzschlagAbstand)
                    auftrag = Vormerken(e);      // damit GeprueftBis einen Stromausfall übersteht
                if (auftrag is not null) _herzschlag[nutzer] = jetzt;
            }
            if (auftrag is { } auf) await SchreibenAsync(nutzer, e, auf);
        }
    }

    /// <summary>
    /// Was der Agent zu einem Zeitpunkt täte. Eine Stelle für den laufenden Betrieb und für das
    /// Nachholen nach einer Auszeit (BoersenSpielNachholen.cs) – zwei Fassungen liefen irgendwann
    /// auseinander. Aufruf immer unter lock(e).
    /// </summary>
    /// <param name="qIndex">Die Kerze, auf der entschieden wird; spätere darf er nicht kennen.</param>
    /// <param name="zeit">Der Zeitpunkt der Entscheidung – im laufenden Betrieb jetzt.</param>
    private static (string Seite, string Grund, BoersenAgentRegel? Regel)? AgentEntscheiden(
        BoersenStand s, BoersenAgent a, double kurs, Kurs q, Func<double, double?> kursVor,
        BoersenQModell? qModell, List<Kerze>? qKerzen, int qIndex, string? qHinweis,
        BoersenTakt.Info takt, double zeit)
    {
        var basis = s.Settings.Currency;
        // Das Hoch seit dem Einstieg führen, bevor die Sätze prüfen: Eine nachgezogene
        // Bremse misst gegen dieses Hoch, und ein Takt zu spät gezählt hieße, dass sie um
        // genau diesen Takt zu früh greift.
        if (a.HeldQty > Eps && kurs > a.HighSinceBuy) a.HighSinceBuy = kurs;
        if (a.Art == "risiko") return RisikoSchritt(s, a, kurs, qKerzen, qIndex, q.Type ?? "", zeit);
        // Die Entscheidung des Q-Lerners für die jetzige Lage – mit dem wirklichen Bestand.
        (int Aktion, double[] Werte, int Lage, string Text, int Besuche)? qEnt = null;
        if (a.Art == "q")
        {
            a.Q.Hinweis = qHinweis;
            if (qModell is not null && qKerzen is not null)
            {
                var haelt = a.HeldQty > Eps;
                var gewinn = haelt && AgentEinstand(a) is double ein && ein > 0 ? (kurs - ein) / ein * 100 : 0;
                a.KursAbstand = BoersenStufen.Abstand(qKerzen, qIndex);
                qEnt = BoersenQAgent.Entscheiden(qModell, qKerzen, qIndex, haelt, gewinn,
                    kaufFreude: a.KaufFreude);
                // Der Kaufsatz neben dem Lerner, dieselbe Regel wie im Training. Dort gibt es je Takt höchstens einen Kauf, hier läuft
                // der Motor alle 20 Sekunden: Ohne die Sperre kaufte der Satz alle Stufen in einer Minute.
                if (a.KaufSatz.Length > 0 && qEnt is { } mitSatz)
                {
                    var neu = BoersenKaufSatz.Anwenden(mitSatz.Aktion, BoersenKaufSatz.Trifft(a.KaufSatz, qKerzen, 0)[qIndex], BoersenKaufSatz.Nur(a.KaufSatz));
                    if (neu == 1 && mitSatz.Aktion != 1 && a.LetzterKaufZeit > 0 && zeit - a.LetzterKaufZeit < takt.KalenderSek) neu = mitSatz.Aktion;
                    if (neu != mitSatz.Aktion) qEnt = mitSatz with { Aktion = neu, Text = mitSatz.Text + (neu == 1 ? " + Kaufsatz trifft zu" : " + Kaufsatz trifft nicht zu") };
                }
                // ── Sturmwarnung ──
                // Gemessen am Papier selbst: an der üblichen Bewegung, die im Modell
                // steht (demselben Wert, aus dem auch die Lageeinteilung kommt).
                // Sie greift NACH dem Lerner und überstimmt ihn nur in eine Richtung –
                // nicht kaufen. Was sie nicht tut: die Notbremse aufhalten.
                if (a.SturmFaktor > 0 && qModell.Grenzen.Schwankung > 0
                    && BoersenLernAgent.Merkmale(qKerzen, qIndex) is { } mSt
                    && mSt[3] > qModell.Grenzen.Schwankung * a.SturmFaktor)
                {
                    a.Q.Hinweis = $"Sturm: {Fmt(mSt[3], 2)} % Bewegung gegen sonst "
                        + $"{Fmt(qModell.Grenzen.Schwankung, 2)} %. "
                        + (a.SturmRaus ? "Er steigt aus." : "Er steigt nicht ein.");
                    if (qEnt is { Aktion: 1 } kauf)
                    {
                        qEnt = kauf with { Aktion = 0 };
                        AgentNotiz(a, "skip", "Er will kaufen, aber die Sturmwarnung steht: "
                            + a.Q.Hinweis);
                    }
                    else if (a.SturmRaus && haelt)
                        qEnt = qEnt is { } halt ? halt with { Aktion = 2 } : qEnt;
                }
                (a.Q.Gelernt, a.Q.Lagen, a.Q.Schritte) = (qModell.Gelernt, qModell.Lagen, qModell.Schritte);
                if (qEnt is { } x)
                    (a.Q.Lage, a.Q.Aktion, a.Q.Werte, a.Q.Besuche)
                        = (x.Text, BoersenQAgent.AktionNamen[x.Aktion], x.Werte, x.Besuche);
            }
        }

        // ── Pause nach dem Ausstieg ──
        // Gezählt wird in Takten des Agenten – beim Tagestakt also in Börsentagen, bei
        // „1 Stunde“ in Börsenstunden. Liegen die Kerzen ohnehin schon da (Q-Lerner),
        // werden sie gezählt; das ist genau. Sonst der Kalender.
        //
        // Der Kalenderweg rechnete bis zum 25.12.2026 mit „TagSek * 7/5“. TagSek zählt die
        // Wochenenden aber schon mit (120 960 s = 86 400 · 7/5), die Pause dauerte dort
        // also rund vierzig Prozent zu lang. Jetzt steht die Kalenderzeit des Takts da,
        // und für den Tagestakt ist das genau TagSek.
        var pausiert = false;
        if (a.PauseTage > 0 && a.PauseAb > 0)
        {
            var vergangen = qKerzen is not null
                ? qKerzen.Count(k => k.Ts > a.PauseAb && k.Ts <= zeit)
                : (int)((zeit - a.PauseAb) / takt.KalenderSek);
            if (vergangen < a.PauseTage) pausiert = true;
            else if (a.PauseAb > 0)
            {
                a.PauseAb = 0;
                AgentNotiz(a, "info", $"Pause vorbei ({a.PauseTage} × {takt.Name}) – er darf wieder kaufen");
            }
        }

        // Die Kaufspanne: einmal melden, wenn der Kurs sie verlässt, und einmal, wenn er
        // zurückkommt. Nicht bei jedem Durchlauf – der Motor läuft alle 20 Sekunden.
        if (a.KaufAb > 0 || a.KaufBis > 0)
        {
            var draussen = (a.KaufAb > 0 && kurs < a.KaufAb) || (a.KaufBis > 0 && kurs > a.KaufBis);
            if (draussen != a.KaufGesperrt)
            {
                a.KaufGesperrt = draussen;
                AgentNotiz(a, "info", draussen
                    ? $"Kurs {Fmt(kurs)} {basis} liegt außerhalb der Kaufspanne "
                      + $"({Spanne(a, basis)}) – es wird nicht mehr gekauft. Verkaufen bleibt erlaubt."
                    : $"Kurs {Fmt(kurs)} {basis} ist wieder in der Kaufspanne ({Spanne(a, basis)}) "
                      + "– er darf wieder kaufen.");
            }
        }

        var schritt = AgentSchritt(s, a, kurs, q, kursVor, qEnt, pausiert);
        // Der Lerner selbst: höchstens ein Handel je Takt, denn so hat er gelernt und so wurde er geprüft. Der Motor fragt ihn alle 20 Sekunden; bis zum 29.12.2026
        // fehlte das, und wer ohne Bestand „kaufen“, mit Bestand „verkaufen“ gelernt hatte, tat beides im Wechsel (über 90 Runden in Fonds 19). Sätze wie die Notbremse warten nicht.
        if (a.Art == "q" && schritt is { Regel: null } && zeit - Math.Max(a.LetzterKaufZeit, a.LetzterVerkaufZeit) < BoersenTakt.SekundenJeTakt(takt.Schluessel))
        {
            a.Q.Hinweis = $"Wartet: höchstens ein Handel je Takt ({takt.Name})";
            return null;
        }
        // Höchstens ein Schritt je Takt, wie in der Prüfung. Nur die Verlustgrenze wartet nach einem Kauf nicht, sie ist ein Schutz.
        if (a.TaktPause > 0 && schritt is { } tun
            && (zeit - a.LetzterVerkaufZeit < a.TaktPause || zeit - a.LetzterKaufZeit < a.TaktPause
                && !(tun.Seite == "sell" && tun.Regel?.Mass == "einstand" && AgentEinstand(a) is double kostet && kurs < kostet))) return null;
        return schritt;
    }

    /// <summary>
    /// Der Wert, gegen den ein Satz misst – immer in der Spielwährung. null heißt: Dieser Satz kann
    /// gerade nicht greifen (zum Beispiel „über dem Einstand“, solange nichts gekauft ist).
    /// </summary>
    private static double? RegelBezug(BoersenAgent a, BoersenAgentRegel r, Kurs q) => r.Mass switch
    {
        "einstand" => AgentEinstand(a),
        "bezug" => a.RefPrice > 0 ? a.RefPrice : null,
        "letzterkauf" => a.HeldQty > Eps && a.LastBuyPrice is double lb && lb > 0 ? lb
            : a.RefPrice > 0 ? a.RefPrice : null,
        // Die nachgezogene Bremse. Solange nichts gehalten wird, gibt es kein Hoch seit dem
        // Einstieg – dann gilt der Einstand, damit der Satz nicht stumm ins Leere läuft.
        "hochkauf" => a.HeldQty > Eps && a.HighSinceBuy > 0 ? a.HighSinceBuy : AgentEinstand(a),
        // W52h/W52l stehen in der Handelswährung, deshalb hier mit Fx in die Spielwährung
        "hoch52" => q.W52h is > 0 ? q.W52h * q.Fx : null,
        "tief52" => q.W52l is > 0 ? q.W52l * q.Fx : null,
        _ => null,
    };

    /// <summary>
    /// Prüft einen einzelnen Satz gegen den aktuellen Kurs. Gibt den Grund zurück, der ins Tagebuch
    /// kommt – oder null, wenn der Satz gerade nicht greift.
    /// </summary>
    private static string? RegelGrund(BoersenStand s, BoersenAgent a, BoersenAgentRegel r, double kurs, Kurs q,
        Func<double, double?>? kursVor = null)
    {
        var w = s.Settings.Currency;
        if (r.Mass == "tag")
        {
            r.Stand = q.ChangePct;
            if (q.ChangePct is not double tag) return null;
            var ziel = r.Hoch ? r.Wert : -r.Wert;
            if (r.Hoch ? tag < ziel : tag > ziel) return null;
            return $"„{r.Satz}“: heute {(tag >= 0 ? "+" : "−")}{Fmt(Math.Abs(tag))} % "
                + $"(Schwelle {(r.Hoch ? "+" : "−")}{Fmt(r.Wert)} %, Kurs {Fmt(kurs)} {w})";
        }
        if (r.Mass == "zuversicht")
        {
            // a.Lernen.Stand wird vor der Prüfung gesetzt (Motor bzw. Probelauf).
            if (!a.Lernen.Aktiv || a.Lernen.Stand is not double z)
            {
                r.Stand = null;
                return null;
            }
            r.Stand = z;
            if (r.Hoch ? z < r.Wert : z > r.Wert) return null;
            return $"„{r.Satz}“: Zuversicht {Fmt(z)} % {(r.Hoch ? "≥" : "≤")} {Fmt(r.Wert)} % "
                + $"(gelernt an {a.Lernen.Proben} Proben, Grundrate {Fmt(a.Lernen.Grundrate)} %, Kurs {Fmt(kurs)} {w})";
        }
        if (r.Mass == "zeitraum")
        {
            // In der Handelswährung gerechnet – genau wie die Tagesveränderung, so stört kein
            // Wechselkurs die Prozentzahl.
            var frueher = kursVor?.Invoke(r.Fenster);
            if (q.Price is not double heute || heute <= 0 || frueher is not double damals || damals <= 0)
            {
                r.Stand = null;
                return null;
            }
            var diff = (heute - damals) / damals * 100;
            r.Stand = diff;
            var ziel = r.Hoch ? r.Wert : -r.Wert;
            if (r.Hoch ? diff < ziel : diff > ziel) return null;
            var zr = BoersenAgentSatz.FensterText(r.Fenster);
            return $"„{r.Satz}“: in {zr} {(diff >= 0 ? "+" : "−")}{Fmt(Math.Abs(diff))} % "
                + $"(von {Fmt(damals)} auf {Fmt(heute)} {q.Currency}, Schwelle {(r.Hoch ? "+" : "−")}{Fmt(r.Wert)} %)";
        }

        double schwelle;
        string woher;
        if (r.Absolut)
        {
            schwelle = r.Wert;
            woher = "fester Kurs aus dem Satz";
        }
        else
        {
            if (RegelBezug(a, r, q) is not double bezug || bezug <= 0) return null;
            schwelle = bezug * (1 + (r.Hoch ? r.Wert : -r.Wert) / 100.0);
            woher = $"{(r.Hoch ? "+" : "−")}{Fmt(r.Wert)} % auf {BoersenAgentSatz.MassName(r.Mass)} {Fmt(bezug)}";
        }
        if (r.Hoch ? kurs < schwelle : kurs > schwelle) return null;
        return $"„{r.Satz}“: {Fmt(kurs)} {(r.Hoch ? "≥" : "≤")} {Fmt(schwelle)} {w} ({woher})";
    }

    /// <summary>Die Kaufspanne als Satz – „zwischen 92,30 und 108,50 EUR“, „ab 92,30 EUR“, …</summary>
    private static string Spanne(BoersenAgent a, string waehrung) =>
        a.KaufAb > 0 && a.KaufBis > 0 ? $"zwischen {Fmt(a.KaufAb)} und {Fmt(a.KaufBis)} {waehrung}"
        : a.KaufAb > 0 ? $"ab {Fmt(a.KaufAb)} {waehrung} aufwärts"
        : a.KaufBis > 0 ? $"bis {Fmt(a.KaufBis)} {waehrung}"
        : "keine";

    /// <summary>
    /// Geht die Sätze des Agenten durch und gibt den fälligen Schritt zurück – oder null, wenn
    /// gerade nichts zu tun ist. Verkaufen hat immer Vorrang vor Kaufen, und innerhalb einer Seite
    /// gilt der erste Satz, der greift (die Reihenfolge im Textfeld ist also die Rangfolge).
    /// </summary>
    private static (string Seite, string Grund, BoersenAgentRegel? Regel)? AgentSchritt(
        BoersenStand s, BoersenAgent a, double kurs, Kurs q, Func<double, double?>? kursVor = null,
        (int Aktion, double[] Werte, int Lage, string Text, int Besuche)? qEnt = null, bool pausiert = false)
    {
        var nurNotbremse = a.Art == "q";                         // im Q-Betrieb ruhen die Kaufsätze
        // Die Kaufspanne: ein Halteseil über dem Lerner, genau wie die Pause. Außerhalb der Spanne
        // wird nicht gekauft – weder vom Lerner noch von einem Kaufsatz. Verkaufen bleibt erlaubt;
        // eine Sperre, die den Ausstieg mitblockiert, stünde im Weg, wenn die Notbremse greifen muss.
        var ausserhalb = (a.KaufAb > 0 && kurs < a.KaufAb) || (a.KaufBis > 0 && kurs > a.KaufBis);
        (string, string, BoersenAgentRegel?)? treffer = null;
        foreach (var seite in Seiten)
        {
            var darf = seite == "sell" ? a.HeldQty > Eps        // nichts zu verkaufen
                : a.Steps < a.MaxSteps;                          // alle Stufen gezogen
            if (nurNotbremse && seite == "buy") darf = false;
            // Die Pause gilt für beide Betriebsarten und steht über dem Lerner wie über den Sätzen:
            // Verkaufen darf er immer, kaufen erst wieder nach Ablauf.
            if (pausiert && seite == "buy") darf = false;
            if (ausserhalb && seite == "buy") darf = false;
            foreach (var r in a.Regeln)
            {
                if (!r.Aktiv || r.Side != seite) continue;
                // Auch die Sätze hinter dem Treffer werden gemessen: nur so steht in der Tabelle
                // bei jedem Satz, wie weit er gerade von seiner Schwelle entfernt ist.
                var grund = RegelGrund(s, a, r, kurs, q, kursVor);
                if (grund is not null && darf) treffer ??= (seite, grund, r);
            }
        }
        if (treffer is { } t) return t;                          // ein Satz hat gegriffen
        if (!nurNotbremse || qEnt is not { } ent) return null;

        // Der Q-Lerner entscheidet. Bei 0 Besuchen kennt er die Lage nicht und hält.
        var werte = $"halten {Fmt(ent.Werte[0], 3)} / kaufen {Fmt(ent.Werte[1], 3)} / verkaufen {Fmt(ent.Werte[2], 3)}";
        var kopf = $"Q-Lerner: Lage „{ent.Text}“";
        // „Kaufen“ heißt auch „nachkaufen“, wenn er schon hält: Das entscheidet BoersenQAgent.Zug
        // in einem Zug – dort steht auch, warum fürs Nachkaufen die Lage ohne Bestand zählt.
        // Hier wird nur noch unterschieden, wie es im Tagebuch steht.
        if (ent.Aktion == 1 && a.Steps < a.MaxSteps && !pausiert && !ausserhalb)
            return a.HeldQty > Eps
                ? ("buy", $"{kopf} → nachkaufen, Stufe {a.Steps + 1} von {a.MaxSteps}: Das Kursbild "
                    + $"taugt zum Einstieg ({werte}; diese Lage kam beim Lernen {ent.Besuche} Mal vor)", null)
                : ("buy", $"{kopf} → kaufen ({werte}; diese Lage kam beim Lernen {ent.Besuche} Mal vor)", null);
        if (ent.Aktion == 2 && a.HeldQty > Eps)
        {
            // Die Mindesthaltedauer: Der Lerner darf verkaufen wollen, aber noch nicht. Die
            // Notbremse steht weiter oben und wird davon nicht berührt – sie muss jederzeit
            // greifen können, sonst ist sie kein Schutz.
            var taktSek = Math.Max(1, TaktOder(a.Takt).KalenderSek);
            var seit = (int)((Uhr() - a.LetzterKaufZeit) / taktSek);
            if (a.MindestHalten > 0 && a.LetzterKaufZeit > 0 && seit < a.MindestHalten)
            {
                // Nicht handeln, aber im Tagebuch festhalten – sonst sieht man später nur, dass
                // nichts geschah, und hält den Lerner für untätig.
                AgentNotiz(a, "skip", $"Er will verkaufen, aber die Mindesthaltedauer läuft noch: "
                    + $"{seit} von {a.MindestHalten} Takten seit dem Kauf ({werte})");
                return null;
            }
            return ("sell", $"{kopf} → verkaufen ({werte}; diese Lage kam beim Lernen {ent.Besuche} Mal vor)", null);
        }
        return null;
    }

    /// <summary>Bleibt nach einem Verkauf weniger als dieser Anteil übrig, gilt die Runde als beendet.</summary>
    private const double RundenRest = 0.05;

    private static readonly string[] Seiten = ["sell", "buy"];
}
