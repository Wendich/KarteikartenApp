using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// „Fonds auflösen“ (fonds.js → aufloesenZeigen): Je Wertpapier eines laufenden Fonds entscheidet der Nutzer, was mit Agent und Stücken geschieht.
/// „weiter“ = bleibt im Fonds, „auslaufen“ = kauft nicht mehr und verkauft nach seinen eigenen Regeln, „verkaufen“ = ein Anteil jetzt, der Rest
/// bleibt im Depot, „ziel“ = Limit-Order zum Wunschkurs, „behalten“ = alles bleibt im Depot. Außer bei den ersten beiden ist der Agent danach weg.
/// </summary>
public sealed partial class BoersenSpiel
{
    private static readonly string[] AufloesArten = ["weiter", "auslaufen", "verkaufen", "ziel", "behalten"];

    /// <summary>Offene Orders eines Agenten streichen, sonst bliebe Geld gebunden oder er bekäme nach seinem Ende noch Stücke. Aufruf unter lock(e).</summary>
    private static void AgentOrdersStreichen(BoersenStand s, BoersenAgent a, string grund, bool nurKaeufe = false)
    {
        foreach (var o in s.Orders.Where(o => o.Status == "open" && o.Agent == a.Id && (!nurKaeufe || o.Side == "buy")))
            (o.Status, o.Reason, o.ClosedAt, o.Reserved) = ("cancelled", grund, BoersenKurse.Jetzt(), 0);
    }

    /// <summary>Nimmt einen Agenten aus seinem Fonds. Ist es der letzte, läuft der Fonds nicht mehr. Aufruf unter lock(e).</summary>
    private static void AgentAusFonds(BoersenStand s, BoersenAgent a)
    {
        s.Agents.Remove(a);
        if (s.Fonds.FirstOrDefault(x => x.Id == a.FondsId) is not { } f) return;
        f.AgentIds.Remove(a.Id);
        if (!s.Agents.Any(x => x.FondsId == f.Id)) { f.Laeuft = false; f.AgentIds.Clear(); }
    }

    /// <summary>Ein auslaufender Agent, der nichts mehr hält, ist fertig. true = er wurde entfernt. Aufruf unter lock(e).</summary>
    private static bool AuslaufenPruefen(BoersenStand s, BoersenAgent a, string nutzer)
    {
        if (!a.Auslaufen || a.HeldQty > Eps || a.OpenOrders.Count > 0) return false;
        var f = s.Fonds.FirstOrDefault(x => x.Id == a.FondsId);
        AgentAusFonds(s, a);
        var ganz = f is { Laeuft: false };
        BoersenNachrichten.Senden(nutzer, ganz ? $"{f!.Name} ist aufgelöst" : $"{a.Name} ist ausgelaufen",
            $"Der Agent für {a.Name} hat alles verkauft und hört auf. Abgerechnet: {(a.Realized >= 0 ? "+" : "")}{Fmt(a.Realized)} {s.Settings.Currency}.", "ok", "fonds");
        return true;
    }

    /// <param name="d">id; papiere: je Eintrag agent, was, anteil (1–100, nur „verkaufen“), kurs (Handelswährung, nur „ziel“); loeschen</param>
    public async Task<object> FondsAufloesenAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");
        // Erst alles lesen: Ist eine Angabe falsch, wird gar nichts geändert.
        var wunsch = new Dictionary<string, (string Was, double Anteil, double Kurs)>();
        foreach (var x in (d["papiere"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var was = Text(x, "was") ?? "";
            if (!AufloesArten.Contains(was)) throw new BoersenFehler("Unbekannte Art der Auflösung");
            var anteil = was == "verkaufen" ? Pflicht(x["anteil"], "Anteil") : 100;
            if (anteil is < 1 or > 100) throw new BoersenFehler("Der Anteil muss zwischen 1 und 100 Prozent liegen");
            wunsch[Text(x, "agent") ?? throw new BoersenFehler("Agent fehlt")] = (was, anteil, was == "ziel" ? Pflicht(x["kurs"], "Wunschkurs") : 0);
        }
        if (wunsch.Count == 0) throw new BoersenFehler("Es fehlt, was mit den Wertpapieren geschehen soll");

        List<(string Id, string Symbol)> verkauft;
        lock (e) verkauft = [.. s.Agents.Where(a => a.FondsId == id && a.HeldQty > Eps && wunsch.TryGetValue(a.Id, out var w) && w.Was is "verkaufen" or "ziel").Select(a => (a.Id, a.Symbol))];
        var kurse = new Dictionary<string, Kurs>();
        foreach (var sym in verkauft.Select(x => x.Symbol).Distinct())
        {
            var q = await BoersenKurse.KursAsync(sym, s.Settings.Currency);
            if (q.Price is not > 0) throw new BoersenFehler($"Für {sym} gibt es gerade keinen Kurs. Es wurde nichts geändert.");
            kurse[sym] = q;
        }

        (string, long) auftrag;
        int sofort = 0, wartend = 0, ziele = 0, auslaufend = 0, behalten = 0;
        var hinweise = new List<string>();
        bool laeuft, geloescht = false;
        string name;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            name = f.Name;
            var agenten = s.Agents.Where(a => a.FondsId == f.Id).ToList();
            if (wunsch.Keys.Any(k => agenten.All(a => a.Id != k))) throw new BoersenFehler("Der Fonds hat sich inzwischen geändert. Öffne das Fenster bitte noch einmal.");
            // Hat ein Agent in der Zwischenzeit gekauft, fehlt sein Kurs: lieber gar nichts tun als die Hälfte.
            foreach (var a in agenten) if (wunsch.ContainsKey(a.Id)) AgentNachtragen(s, a);
            if (agenten.Any(a => wunsch.TryGetValue(a.Id, out var w) && w.Was is "verkaufen" or "ziel" && a.HeldQty > Eps && !kurse.ContainsKey(a.Symbol)))
                throw new BoersenFehler("Ein Agent hat gerade gehandelt. Öffne das Fenster bitte noch einmal.");
            static double Geplant(BoersenAgent a) => a.Topf > 0 ? a.Topf : a.Amount * a.MaxSteps;
            var vorher = agenten.Sum(Geplant);

            foreach (var a in agenten)
            {
                if (!wunsch.TryGetValue(a.Id, out var w)) continue;
                if (w.Was == "weiter") { a.Auslaufen = false; continue; }
                if (w.Was == "auslaufen")
                {
                    a.Auslaufen = true;
                    a.Active = true;   // angehalten verkaufte er nie
                    a.Pending.RemoveAll(v => v.Side == "buy");
                    AgentOrdersStreichen(s, a, "Fonds läuft aus", nurKaeufe: true);
                    AgentNachtragen(s, a);
                    AgentNotiz(a, "info", "Läuft aus: kauft nicht mehr, verkauft nach seinen Regeln");
                    if (a.HeldQty <= Eps && a.OpenOrders.Count == 0) AgentAusFonds(s, a); else auslaufend++;
                    continue;
                }
                AgentOrdersStreichen(s, a, "Fonds aufgelöst");
                if (a.HeldQty > Eps && w.Was is "verkaufen" or "ziel")
                {
                    var q = kurse[a.Symbol];
                    var frei = s.Positions.TryGetValue(a.Symbol, out var pos) ? Math.Max(0, pos.Qty - ReservierteStuecke(s, a.Symbol)) : 0;
                    var menge = Math.Min(a.HeldQty * w.Anteil / 100, frei);
                    if (!s.Settings.Fractional && q.Type != "CRYPTOCURRENCY") menge = Math.Floor(menge + Eps);
                    if (menge <= Eps) { hinweise.Add($"{a.Name}: weniger als ein ganzes Stück oder schon in einer anderen Order gebunden, bleibt im Depot"); behalten++; }
                    else
                    {
                        var o = w.Was == "ziel" ? NeueOrder(a.Symbol, a.Name, q.Currency, "sell", "limit", menge, limit: w.Kurs)
                            : NeueOrder(a.Symbol, a.Name, q.Currency, "sell", "market", menge);
                        s.Orders.Add(o);
                        if (q.Open || s.Settings.AfterHours)
                            OrderVerarbeiten(s, o, [new Kerze(Uhr(), q.Price!.Value, q.Price.Value, q.Price.Value, q.Price.Value, Pseudo: true)], q.Fx);
                        if (o.Status == "filled") sofort++;
                        else if (o.Status != "open") hinweise.Add($"{a.Name}: {o.Reason ?? "Verkauf abgelehnt"}");
                        else if (w.Was == "ziel") ziele++;
                        else wartend++;
                    }
                }
                else if (a.HeldQty > Eps) behalten++;
                AgentAusFonds(s, a);
            }
            var rest = s.Agents.Where(a => a.FondsId == f.Id).ToList();
            if (rest.Count > 0 && vorher > 0) f.EinsatzLive = Math.Round(f.EinsatzLive * rest.Sum(Geplant) / vorher, 2);
            laeuft = f.Laeuft = rest.Count > 0;
            if (!laeuft && d["loeschen"] is JsonValue v && v.TryGetValue<bool>(out var weg) && weg) geloescht = s.Fonds.Remove(f);
            Kuerzen(s);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { name, sofort, wartend, ziele, auslaufend, behalten, laeuft, geloescht, hinweise };
    }
}
