using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Ein Paket aus „Kaufsätze Bruteforce“ als Agent (Art „paket“). Er entscheidet mit demselben Rechenkern wie die Suche (<see cref="SuchMarkt.Entscheiden"/>), sonst täte er
/// etwas anderes, als dort geprüft wurde: einmal am Ende jeder 4-Stunden-Kerze (ohne Stundenkurse: jedes Tages), gehandelt wird gleich danach. Eine Auszeit des Servers wird nicht nachgeholt.
/// </summary>
public sealed partial class BoersenSpiel
{
    /// <summary>Je Wertpapier die Kurse der laufenden vier Stunden. Neu geholt wird erst, wenn eine Kerze fertig ist.</summary>
    private static readonly ConcurrentDictionary<string, (double Block, double Naechster, SuchMarkt? Markt)> PaketMaerkte = new();

    private static async Task<SuchMarkt?> PaketMarktAsync(string symbol, double jetzt)
    {
        var block = Math.Floor((jetzt - 120) / 14400);     // zwei Minuten Luft, bis der Kursdienst die fertige Kerze hat
        var da = PaketMaerkte.GetValueOrDefault(symbol);
        if (da.Markt is not null && da.Block == block || jetzt < da.Naechster) return da.Markt;
        PaketMaerkte[symbol] = (da.Block, jetzt + 120, da.Markt);      // klappt es nicht, erst in zwei Minuten wieder
        var m = await BoersenKaufsuche.HolenAsync(symbol, jetzt);
        PaketMaerkte[symbol] = (block, 0, m);
        return m;
    }

    /// <summary>Was der Agent jetzt tut; null, wenn nichts. Schreibt den Betrag des Kaufs nach Amount. Aufruf unter lock(e).</summary>
    private static (string Seite, string Grund, BoersenAgentRegel? Regel)? PaketSchritt(BoersenStand s, BoersenAgent a, SuchMarkt? m, Kurs q, double jetzt)
    {
        if (a.Paket is not { } paket || m is null || a.OpenOrders.Count > 0 || a.Pending.Count > 0 || q.Price is not > 0) return null;
        var i = m.Fertig(jetzt);
        if (i < 0 || m.K[i].Ts <= a.PaketBis) return null;
        a.PaketBis = m.K[i].Ts;
        // Die Kerzen stehen in der Handelswährung, der Einstand in der des Spiels.
        var (seite, saetze) = m.Entscheiden(m.Planen(paket), i, a.HeldQty > Eps && q.Fx > 0 ? a.HeldCost / a.HeldQty / q.Fx : 0, a.RundeSeit, Math.Max(a.LetzterKaufZeit, a.LetzterVerkaufZeit));
        string Weil(SuchBedingung[] l) => "weil " + string.Join(" und ", saetze.Select(j => SuchMarkt.Text(l[j])));
        if (seite < 0) return ("sell", Weil(paket.Verkauf), null);
        if (seite == 0) return null;
        var betrag = Math.Round(Math.Min(a.Topf * paket.Teil, a.Topf + a.Realized - a.HeldCost), 2);
        // Reste lohnen die Gebühr nicht, dieselbe Grenze wie in der Suche (25 von 10.000)
        if (betrag < Math.Max(1, a.Topf / 400) || betrag <= 10 * Gebuehr(s, betrag)) return null;
        a.Amount = betrag;
        return ("buy", Weil(paket.Kauf), null);
    }

    /// <param name="d">symbol, paket (so, wie die Suche es gezeigt hat), topf, modus („auto“ oder „ask“)</param>
    public async Task<object> PaketAgentAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        SuchPaket? paket;
        try { paket = d["paket"].Deserialize<SuchPaket>(Json); }
        catch (JsonException) { paket = null; }
        if (paket is null || !SuchProfil.Gueltig(paket)) throw new BoersenFehler("Diese Sätze kennt die Suche nicht. Lade die Seite neu und versuch es noch einmal.");
        var topf = Math.Round(Pflicht(d["topf"], "Geld für den Agenten"), 2);
        if (topf is < 100 or > 1e9) throw new BoersenFehler("Der Agent braucht mindestens 100");
        var modus = Text(d, "modus") == "auto" ? "auto" : "ask";
        var meta = await BoersenKurse.MetaAsync(sym);
        var q = await BoersenKurse.KursAsync(sym, s.Settings.Currency);
        if (q.PriceBase is not double kurs || kurs <= 0) throw new BoersenFehler("Für dieses Wertpapier gibt es gerade keinen Kurs. Versuch es später noch einmal.");

        (string, long) auftrag;
        BoersenAgent a;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            if (s.Agents.Count >= MaxAgenten) throw new BoersenFehler($"Höchstens {MaxAgenten} Agenten");
            var frei = s.Cash - ReserviertesGeld(s);
            if (topf > frei + 0.005) throw new BoersenFehler($"So viel Geld ist nicht frei: verfügbar sind {Fmt(frei)} {s.Settings.Currency}");
            var jeKauf = Math.Round(topf * paket.Teil, 2);
            if (jeKauf <= 10 * Gebuehr(s, jeKauf)) throw new BoersenFehler($"Je Kauf wären das nur {Fmt(jeKauf)} {s.Settings.Currency}, bei {Fmt(Gebuehr(s, jeKauf))} Gebühr lohnt sich das nicht. Gib ihm mehr Geld.");
            var jetzt = BoersenKurse.Jetzt();
            a = new BoersenAgent
            {
                Id = NeueId(), Symbol = sym, Name = meta.Name ?? sym, Currency = q.Currency, Created = jetzt, RefPrice = kurs, RefAt = jetzt, Art = "paket", Mode = modus, Active = true,
                Topf = topf, Amount = jeKauf, MaxSteps = Math.Clamp((int)Math.Ceiling(1 / paket.Teil), 1, 10), Paket = paket,
                PaketText = new(SuchMarkt.Regel(paket.KaufAb, paket.Kauf.Length), [.. paket.Kauf.Select(SuchMarkt.Text)], SuchMarkt.Regel(paket.VerkaufAb, paket.Verkauf.Length), [.. paket.Verkauf.Select(SuchMarkt.Text)], SuchMarkt.Betrag(paket)),
            };
            AgentNotiz(a, "info", $"Aus „Kaufsätze Bruteforce“ angelegt mit {Fmt(topf)} {s.Settings.Currency}, {Fmt(jeKauf)} je Kauf" + (modus == "auto" ? " – handelt selbst" : " – macht nur Vorschläge"));
            s.Agents.Add(a);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = a.Id, name = a.Name, jeKauf = a.Amount };
    }
}
