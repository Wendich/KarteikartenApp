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
        var paket = PaketLesen(d["paket"]);
        var topf = Math.Round(Pflicht(d["topf"], "Geld für den Agenten"), 2);
        if (topf is < PaketTopfAb or > 1e9) throw new BoersenFehler($"Der Agent braucht mindestens {PaketTopfAb}");
        var modus = Text(d, "modus") == "auto" ? "auto" : "ask";
        var k = await PaketKursAsync(sym, s.Settings.Currency);

        (string, long) auftrag;
        BoersenAgent a;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            PaketGeldPruefen(s, 1, topf);
            a = PaketAgentBauen(s, sym, k, paket, topf, modus, "Aus „Kaufsätze Bruteforce“ angelegt");
            s.Agents.Add(a);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = a.Id, name = a.Name, jeKauf = a.Amount };
    }

    private const int PaketTopfAb = 100;

    private static SuchPaket PaketLesen(JsonNode? n)
    {
        SuchPaket? paket;
        try { paket = n.Deserialize<SuchPaket>(Json); }
        catch (JsonException) { paket = null; }
        return paket is not null && SuchProfil.Gueltig(paket) ? paket : throw new BoersenFehler("Diese Sätze kennt die Suche nicht. Lade die Seite neu und versuch es noch einmal.");
    }

    private static PaketWorte PaketInWorten(SuchPaket p) =>
        new(SuchMarkt.Regel(p.KaufAb, p.Kauf.Length), [.. p.Kauf.Select(SuchMarkt.Text)], SuchMarkt.Regel(p.VerkaufAb, p.Verkauf.Length), [.. p.Verkauf.Select(SuchMarkt.Text)], SuchMarkt.Betrag(p));

    private static async Task<(string Name, string? Waehrung, double Kurs)> PaketKursAsync(string sym, string waehrung)
    {
        var meta = await BoersenKurse.MetaAsync(sym);
        var q = await BoersenKurse.KursAsync(sym, waehrung);
        return q.PriceBase is double kurs && kurs > 0 ? (meta.Name ?? sym, q.Currency, kurs) : throw new BoersenFehler($"Für {meta.Name ?? sym} gibt es gerade keinen Kurs. Versuch es später noch einmal.");
    }

    /// <summary>Platz und freies Geld für so viele neue Agenten. Aufruf unter lock(e).</summary>
    private static void PaketGeldPruefen(BoersenStand s, int neue, double geld)
    {
        if (s.Agents.Count + neue > MaxAgenten) throw new BoersenFehler($"Höchstens {MaxAgenten} Agenten");
        var frei = s.Cash - ReserviertesGeld(s);
        if (geld > frei + 0.005) throw new BoersenFehler($"So viel Geld ist nicht frei: verfügbar sind {Fmt(frei)} {s.Settings.Currency}");
    }

    /// <summary>Baut den Agenten, legt ihn aber noch nicht in den Spielstand.</summary>
    private static BoersenAgent PaketAgentBauen(BoersenStand s, string sym, (string Name, string? Waehrung, double Kurs) k, SuchPaket paket, double topf, string modus, string woher)
    {
        var jeKauf = Math.Round(topf * paket.Teil, 2);
        if (jeKauf <= 10 * Gebuehr(s, jeKauf)) throw new BoersenFehler($"{k.Name}: Je Kauf wären das nur {Fmt(jeKauf)} {s.Settings.Currency}, bei {Fmt(Gebuehr(s, jeKauf))} Gebühr lohnt sich das nicht. Gib mehr Geld.");
        var jetzt = BoersenKurse.Jetzt();
        var a = new BoersenAgent
        {
            Id = NeueId(), Symbol = sym, Name = k.Name, Currency = k.Waehrung ?? s.Settings.Currency, Created = jetzt, RefPrice = k.Kurs, RefAt = jetzt, Art = "paket", Mode = modus, Active = true,
            Topf = topf, Amount = jeKauf, MaxSteps = Math.Clamp((int)Math.Ceiling(1 / paket.Teil), 1, 10), Paket = paket, PaketText = PaketInWorten(paket),
        };
        AgentNotiz(a, "info", $"{woher} mit {Fmt(topf)} {s.Settings.Currency}, {Fmt(jeKauf)} je Kauf" + (modus == "auto" ? " – handelt selbst" : " – macht nur Vorschläge"));
        return a;
    }

    /* ───────── Als Fonds: je Aktie ein Agent, zusammen anzuhalten ───────── */

    /// <summary>Legt aus den gefundenen Satzpaaren einen Fonds an und startet im selben Schritt je Aktie einen Agenten. Alles oder nichts.</summary>
    /// <param name="d">papiere (symbol, name, profil, paket, lernen und pruefen mit ertrag, fair, kaeufe, verkaeufe), von, bis, betrag, modus</param>
    public async Task<object> PaketFondsAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var roh = (d["papiere"] as JsonArray ?? []).OfType<JsonObject>().DistinctBy(x => Text(x, "symbol")).ToList();
        if (roh.Count is 0 or > BoersenKaufsuche.HoechstensAuswahl) throw new BoersenFehler($"Ein Fonds braucht 1 bis {BoersenKaufsuche.HoechstensAuswahl} Aktien");
        var betrag = Pflicht(d["betrag"], "Geld für den Fonds");
        var papiere = roh.Select(x =>
        {
            var paket = PaketLesen(x["paket"]);
            return new BoersenFondsPapier
            {
                Symbol = BoersenKurse.SymbolPruefen(Text(x, "symbol")), Name = Kurz(Text(x, "name"), 80) ?? "", Einstellung = Kurz(Text(x, "profil"), 80) ?? "",
                Paket = paket, PaketText = PaketInWorten(paket),
            };
        }).ToList();
        // Verglichen wird wie in der Suche mit „gleich viel Geld gehalten“ (fair), sonst stünden dort und im Fonds verschiedene Abstände.
        BoersenFondsZahlen Schnitt(string teil)
        {
            var z = roh.Select(x => x[teil] as JsonObject ?? []).ToList();
            var (ertrag, fair) = (z.Average(x => Begrenzt(x["ertrag"], -1e6, 1e6)), z.Average(x => Begrenzt(x["fair"], -1e6, 1e6)));
            return new()
            {
                Ertrag = Math.Round(ertrag, 4), HaltenErtrag = Math.Round(ertrag - fair, 4), Endwert = Math.Round(betrag * (1 + ertrag / 100), 2), Halten = Math.Round(betrag * (1 + (ertrag - fair) / 100), 2),
                Kaeufe = z.Sum(x => Ganz(x["kaeufe"], 0, 100_000)), Verkaeufe = z.Sum(x => Ganz(x["verkaeufe"], 0, 100_000)),
            };
        }
        var fonds = new BoersenFonds
        {
            Art = papiere.Count > 1 ? "korb" : "einzel", Takt = "4h", TaktName = "4 Stunden", Von = Begrenzt(d["von"], 0, 4e9), Bis = Begrenzt(d["bis"], 0, 4e9), Waehrung = s.Settings.Currency,
            Start = Math.Round(betrag, 2), Einsatz = Math.Round(betrag / papiere.Count, 2), Stufen = 1, VerkaufAnteil = 100, Papiere = papiere, Lern = Schnitt("lernen"), Pruefung = Schnitt("pruefen"),
        };
        return await PaketFondsStartenAsync(nutzer, e, s, fonds, betrag, Text(d, "modus") == "auto" ? "auto" : "ask", neu: true);
    }

    /// <summary>Einen angehaltenen Fonds dieser Art wieder kaufen.</summary>
    private Task<object> PaketFondsKaufenAsync(string nutzer, Eintrag e, BoersenStand s, BoersenFonds fonds, double betrag, string modus) => PaketFondsStartenAsync(nutzer, e, s, fonds, betrag, modus, neu: false);

    private async Task<object> PaketFondsStartenAsync(string nutzer, Eintrag e, BoersenStand s, BoersenFonds fonds, double betrag, string modus, bool neu)
    {
        var n = fonds.Papiere.Count;
        var topf = Math.Floor(betrag / n * 100 + 1e-6) / 100;
        if (topf is < PaketTopfAb or > 1e9) throw new BoersenFehler($"Jede Aktie braucht mindestens {PaketTopfAb} {s.Settings.Currency}, für {n} also {Fmt((double)n * PaketTopfAb, 0)}");
        var kurse = new List<(string Name, string? Waehrung, double Kurs)>();
        foreach (var p in fonds.Papiere) kurse.Add(await PaketKursAsync(p.Symbol, s.Settings.Currency));

        (string, long) auftrag;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            if (!neu && !s.Fonds.Contains(fonds)) throw new BoersenFehler("Fonds nicht gefunden");
            if (fonds.Laeuft) throw new BoersenFehler($"{fonds.Name} läuft schon");
            PaketGeldPruefen(s, n, topf * n);
            // Erst alle bauen: Scheitert einer, ist noch nichts angelegt.
            var agenten = fonds.Papiere.Select((p, i) => PaketAgentBauen(s, p.Symbol, kurse[i], p.Paket!, topf, modus, "Für einen Fonds aus „Kaufsätze Bruteforce“ angelegt")).ToList();
            if (neu) FondsAblegen(e, s, fonds);
            foreach (var a in agenten) (a.FondsId, a.Name) = (fonds.Id, $"{fonds.Name}: {a.Name}");
            s.Agents.AddRange(agenten);
            fonds.AgentIds.Clear();
            fonds.AgentIds.AddRange(agenten.Select(a => a.Id));
            (fonds.Laeuft, fonds.Gestartet, fonds.EinsatzLive, fonds.Modus) = (true, BoersenKurse.Jetzt(), Math.Round(topf * n, 2), modus);
            fonds.Angelegt++;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = fonds.Id, name = fonds.Name, agenten = n, jeAktie = topf, modus };
    }
}
