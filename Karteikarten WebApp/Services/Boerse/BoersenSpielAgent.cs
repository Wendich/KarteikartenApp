using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// KI-Agent des Börsenspiels (Reiter „KI-Agent“, wwwroot/boerse/spiel/agent.js).
//
// Der Agent ist kein Sprachmodell, sondern eine Regel, die der Nutzer selbst einpegelt: Er misst
// alles vom Bezugskurs aus (RefPrice) und handelt nach drei Bemaßungen in Prozent –
// Kaufschwelle, Gewinnmitnahme, Verlustgrenze. Deshalb ist jede Entscheidung nachvollziehbar
// und steht wörtlich im Tagebuch des Agenten.
//
// Ablauf einer Runde:
//   1. Kurs fällt um BuyDropPct unter den Bezugskurs   → Kauf für Amount (Stufe 1).
//   2. Kurs fällt erneut um BuyDropPct unter den letzten Kaufkurs → nächste Stufe, bis MaxSteps.
//   3. Kurs steht TakeProfitPct über dem eigenen Einstand → alles verkaufen, Runde zu Ende.
//      Oder: Kurs steht StopLossPct unter dem Einstand → alles verkaufen, Runde zu Ende.
//   4. Nach dem Verkauf wird der Bezugskurs auf den Verkaufskurs neu eingepegelt.
//
// Betriebsart „ask“ (Vorgabe): Der Agent handelt nicht selbst, sondern legt einen Vorschlag vor,
// den der Nutzer im Reiter bestätigt oder verwirft. Betriebsart „auto“: Er legt die Order selbst an.
//
// Der Agent führt eigene Buchhaltung (HeldQty/HeldCost) und verkauft nie mehr Stücke, als er
// selbst gekauft hat – eine von Hand aufgebaute Position im selben Wertpapier bleibt unangetastet.

public sealed partial class BoersenSpiel
{
    private const int MaxAgenten = 10;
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
        a.Log.Add(new BoersenAgentNotiz { Ts = BoersenKurse.Jetzt(), Kind = art, Text = text });
        if (a.Log.Count > MaxAgentLog) a.Log.RemoveRange(0, a.Log.Count - MaxAgentLog);
    }

    /// <summary>Durchschnittlicher Einstand des Agenten je Stück (Gebühr eingeschlossen).</summary>
    private static double? AgentEinstand(BoersenAgent a) =>
        a.HeldQty > Eps ? a.HeldCost / a.HeldQty : null;

    /// <summary>
    /// Stückzahl für eine Kaufstufe. <paramref name="kursBasis"/> ist der Kurs in der Spielwährung
    /// (Kurs.PriceBase), nicht in der Handelswährung – deshalb hier KEIN zweites Mal mit Fx rechnen.
    /// </summary>
    private static double AgentStueck(BoersenStand s, BoersenAgent a, double kursBasis, string typ)
    {
        var netto = a.Amount - Gebuehr(s, a.Amount);
        if (netto <= 0 || kursBasis <= 0) return 0;
        var bruch = s.Settings.Fractional || typ == "CRYPTOCURRENCY";
        // kleiner Puffer (0,5 %) für die Kursbewegung bis zur Ausführung
        var stueck = netto / (kursBasis * 1.005);
        return bruch ? Math.Floor(stueck * 1e6) / 1e6 : Math.Floor(stueck);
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

        var kaufen = Pflicht(d["buyDropPct"], "Kaufschwelle");
        if (kaufen is < 0.1 or > 90) throw new BoersenFehler("Kaufschwelle: 0,1 bis 90 Prozent");
        var gewinn = Pflicht(d["takeProfitPct"], "Gewinnmitnahme");
        if (gewinn is < 0.1 or > 500) throw new BoersenFehler("Gewinnmitnahme: 0,1 bis 500 Prozent");
        var verlust = Zahl(d["stopLossPct"], "Verlustgrenze", pflicht: false, positiv: false) ?? 0;
        if (verlust != 0 && verlust is < 0.1 or > 90) throw new BoersenFehler("Verlustgrenze: 0,1 bis 90 Prozent (oder 0 für aus)");
        var stufen = (int)(Zahl(d["maxSteps"], "Stufen", pflicht: false) ?? 3);
        if (stufen is < 1 or > 10) throw new BoersenFehler("Stufen: 1 bis 10");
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
                if (s.Agents.Any(x => x.Symbol == sym))
                    throw new BoersenFehler("Für dieses Wertpapier gibt es schon einen Agenten");
                agent = new BoersenAgent
                {
                    Id = NeueId(), Symbol = sym!, Name = name!, Currency = waehrung,
                    Created = jetzt, RefPrice = bezug, RefAt = jetzt,
                };
                s.Agents.Add(agent);
                AgentNotiz(agent, "info", $"Angelegt und bei {Fmt(bezug)} {s.Settings.Currency} eingepegelt");
            }
            else agent = s.Agents.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Agent nicht gefunden");

            var warAktiv = agent.Active;
            (agent.Amount, agent.BuyDropPct, agent.TakeProfitPct, agent.StopLossPct, agent.MaxSteps, agent.Mode, agent.Active)
                = (Math.Round(betrag, 2), kaufen, gewinn, verlust, stufen, art, aktiv);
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
                meldung = AgentHandeln(s, agent, v.Side, kurs, q, v.Reason) ?? "Ausgeführt";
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
    private static string? AgentHandeln(BoersenStand s, BoersenAgent a, string seite, double kurs, Kurs q, string grund)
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
            var stueck = AgentStueck(s, a, kurs, q.Type ?? "");
            var verfuegbar = s.Cash - ReserviertesGeld(s);
            if (stueck <= 0)
            {
                var text = s.Settings.Fractional || q.Type == "CRYPTOCURRENCY"
                    ? "Einsatz deckt die Gebühr nicht"
                    : "Einsatz reicht nicht für 1 Stück (Bruchstücke in den Einstellungen erlauben)";
                AgentNotiz(a, "skip", text);
                return text;
            }
            if (a.Amount > verfuegbar + 0.005)
            {
                var text = $"Nicht genug Guthaben ({Fmt(a.Amount)} {waehrung} nötig, {Fmt(verfuegbar)} frei)";
                AgentNotiz(a, "skip", text);
                return text;
            }
            var o = NeueOrder(a.Symbol, a.Name, q.Currency, "buy", "market", stueck, reserviert: a.Amount);
            o.Agent = a.Id;
            s.Orders.Add(o);
            if (q.Open || s.Settings.AfterHours)
                OrderVerarbeiten(s, o, [new Kerze(BoersenKurse.Jetzt(), handel, handel, handel, handel, Pseudo: true)], q.Fx);
            if (o.Status == "filled")
            {
                var text = AgentKaufBuchen(s, a, o) + $" – {grund}";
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
        var menge = Math.Min(a.HeldQty, frei);
        if (menge <= Eps)
        {
            var text = "Nichts zu verkaufen – die Stücke sind bereits weg oder in einer anderen Order gebunden";
            AgentNotiz(a, "skip", text);
            return text;
        }
        var so = NeueOrder(a.Symbol, a.Name, q.Currency, "sell", "market", menge);
        so.Agent = a.Id;
        s.Orders.Add(so);
        if (q.Open || s.Settings.AfterHours)
            OrderVerarbeiten(s, so, [new Kerze(BoersenKurse.Jetzt(), handel, handel, handel, handel, Pseudo: true)], q.Fx);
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
    private static string AgentKaufBuchen(BoersenStand s, BoersenAgent a, BoersenOrder o)
    {
        var t = s.Transactions.LastOrDefault(x => x.OrderId == o.Id);
        var bezahlt = t?.Total ?? a.Amount;
        var kursBasis = t is not null ? t.Price * t.Fx : a.RefPrice;
        a.HeldQty += o.Qty;
        a.HeldCost += bezahlt;
        a.LastBuyPrice = kursBasis;          // immer in Spielwährung
        a.Steps++;
        a.Buys++;
        return $"Stufe {a.Steps}: {Fmt(o.Qty, 6).TrimEnd('0').TrimEnd(',')} Stück zu {Fmt(kursBasis)} {s.Settings.Currency} gekauft";
    }

    /// <summary>Einen ausgeführten Verkauf des Agenten buchen und die Runde abschließen.</summary>
    private static string AgentVerkaufBuchen(BoersenStand s, BoersenAgent a, BoersenOrder o, double menge)
    {
        var w = s.Settings.Currency;
        var t = s.Transactions.LastOrDefault(x => x.OrderId == o.Id);
        var kursBasis = t is not null ? t.Price * t.Fx : a.RefPrice;
        var erloes = t?.Total ?? menge * kursBasis;
        var anteil = a.HeldQty > Eps ? Math.Min(1, menge / a.HeldQty) : 1;
        var einsatz = a.HeldCost * anteil;
        var runde = erloes - einsatz;
        a.Realized += runde;
        a.HeldQty -= menge;
        a.HeldCost -= einsatz;
        if (a.HeldQty <= Eps) { a.HeldQty = 0; a.HeldCost = 0; }
        a.Steps = 0;
        a.LastBuyPrice = null;
        a.RefPrice = kursBasis;              // Runde zu Ende: hier wird neu eingepegelt
        a.RefAt = BoersenKurse.Jetzt();
        a.Sells++;
        return $"Verkauft zu {Fmt(kursBasis)} {w}, Runde {(runde >= 0 ? "+" : "")}{Fmt(runde)} {w}"
            + $"; neu eingepegelt bei {Fmt(kursBasis)} {w}";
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
        var offen = new List<(string Nutzer, Eintrag E, string Agent, string Symbol, string Basis)>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                foreach (var a in s.Agents.Where(a => a.Active))
                    offen.Add((nutzer, e, a.Id, a.Symbol, s.Settings.Currency));
            }
        if (offen.Count == 0) return;

        foreach (var (nutzer, e, agentId, sym, basis) in offen)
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

            (string, long)? auftrag = null;
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var a = s.Agents.FirstOrDefault(x => x.Id == agentId);
                if (a is null || !a.Active) continue;
                var vorher = (a.Steps, a.HeldQty, a.Pending.Count, a.RefPrice, a.Log.Count);

                AgentNachtragen(s, a);
                // Abgelaufene Vorschläge wegräumen
                if (a.Pending.RemoveAll(v => jetzt > v.Until) > 0)
                    AgentNotiz(a, "skip", "Vorschlag abgelaufen – der Kurs hat sich weiterbewegt");

                if (a.Pending.Count == 0 && a.OpenOrders.Count == 0 && AgentSchwelle(s, a, kurs) is { } schritt)
                {
                    if (a.Mode == "auto") AgentHandeln(s, a, schritt.Seite, kurs, q, schritt.Grund);
                    else
                    {
                        var stueck = schritt.Seite == "buy" ? AgentStueck(s, a, kurs, q.Type ?? "") : a.HeldQty;
                        a.Pending.Add(new BoersenAgentVorschlag
                        {
                            Id = NeueId(8), Ts = jetzt, Until = jetzt + VorschlagGueltig, Side = schritt.Seite,
                            Qty = stueck, Price = kurs, Amount = schritt.Seite == "buy" ? a.Amount : 0, Reason = schritt.Grund,
                        });
                        AgentNotiz(a, "ask", $"Vorschlag: {(schritt.Seite == "buy" ? "kaufen" : "verkaufen")} zu {Fmt(kurs)} {basis} – {schritt.Grund}");
                    }
                }
                // Nur speichern, wenn sich wirklich etwas getan hat – der Motor läuft alle 20 Sekunden.
                if ((a.Steps, a.HeldQty, a.Pending.Count, a.RefPrice, a.Log.Count) != vorher)
                {
                    a.LastRun = jetzt;
                    Kuerzen(s);
                    auftrag = Vormerken(e);
                }
            }
            if (auftrag is { } auf) await SchreibenAsync(nutzer, e, auf);
        }
    }

    /// <summary>
    /// Prüft die drei Bemaßungen gegen den aktuellen Kurs. Gibt den fälligen Schritt zurück
    /// oder null, wenn gerade nichts zu tun ist. Verkaufen hat immer Vorrang vor Kaufen.
    /// </summary>
    private static (string Seite, string Grund)? AgentSchwelle(BoersenStand s, BoersenAgent a, double kurs)
    {
        var w = s.Settings.Currency;
        if (AgentEinstand(a) is double einstand)
        {
            var ziel = einstand * (1 + a.TakeProfitPct / 100.0);
            if (kurs >= ziel)
                return ("sell", $"Gewinnmitnahme: {Fmt(kurs)} ≥ {Fmt(ziel)} {w} (+{Fmt(a.TakeProfitPct)} % auf den Einstand {Fmt(einstand)})");
            if (a.StopLossPct > 0)
            {
                var grenze = einstand * (1 - a.StopLossPct / 100.0);
                if (kurs <= grenze)
                    return ("sell", $"Verlustgrenze: {Fmt(kurs)} ≤ {Fmt(grenze)} {w} (−{Fmt(a.StopLossPct)} % auf den Einstand {Fmt(einstand)})");
            }
        }
        if (a.Steps >= a.MaxSteps) return null;
        var bezug = a.HeldQty > Eps && a.LastBuyPrice is double lb ? lb : a.RefPrice;
        if (bezug <= 0) return null;
        var schwelle = bezug * (1 - a.BuyDropPct / 100.0);
        if (kurs > schwelle) return null;
        var woher = a.HeldQty > Eps ? "den letzten Kauf" : "den Bezugskurs";
        return ("buy", $"Kaufschwelle: {Fmt(kurs)} ≤ {Fmt(schwelle)} {w} (−{Fmt(a.BuyDropPct)} % auf {woher} {Fmt(bezug)})");
    }
}
