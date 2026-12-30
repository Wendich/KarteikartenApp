using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// „Wie soll er handeln?“ an einem eigenen Fonds: Je Wertpapier entscheidet der Lerner oder eigene Sätze des Nutzers.
/// Gespeichert in <see cref="BoersenFondsPapier.Eigen"/>; das Antrainierte bleibt unangetastet daneben stehen, deshalb geht
/// „Zurück zum Antrainierten“ immer. Läuft der Fonds, ändern sich seine Agenten im selben Zug. Gegenstück: fonds.js → handelnZeigen.
/// </summary>
public sealed partial class BoersenSpiel
{
    /// <summary>Die Regeln eines Papiers: im zusammengestellten Fonds die eigenen, sonst die des Fonds.</summary>
    private static BoersenFonds PapierRegeln(BoersenFonds f, BoersenFondsPapier p) => p.Regeln ?? f;

    private static string Notbremse(BoersenFonds r) => r.Satz.Length > 0 ? r.Satz
        : r.Verlust > 0 ? $"Verkaufen, wenn der Kurs {Fmt(r.Verlust)} Prozent unter dem Einstand liegt" : "";

    /// <summary>Womit das Papier aus dem Training kam: fester Plan, sonst der Lerner mit Notbremse und Gewinnmitnahme.</summary>
    private static (string Art, string[] Saetze) Antrainiert(BoersenFonds f, BoersenFondsPapier p) => p.Saetze.Count > 0
        ? ("saetze", [.. p.Saetze])
        : ("q", [.. new[] { Notbremse(PapierRegeln(f, p)), PapierRegeln(f, p).Satz2 }.Where(x => x.Length > 0)]);

    /// <summary>Wonach das Papier gehandelt wird: die eigenen Sätze des Nutzers, sonst das Antrainierte.</summary>
    private static (string Art, string[] Saetze) Handelsweise(BoersenFonds f, BoersenFondsPapier p) =>
        p.Eigen is { } g ? (g.Art, [.. g.Saetze]) : Antrainiert(f, p);

    /// <summary>
    /// Höchstens ein Schritt je Takt, sonst zöge der Motor (alle 20 Sekunden) alle Stufen in einer Minute. Eigene Sätze warten
    /// höchstens einen Tag, auch wenn der Fonds in längeren Takten gerechnet wurde. Der Lerner hat seine eigene Bremse in AgentEntscheiden.
    /// </summary>
    private static double SchrittPause(BoersenFonds f, BoersenFondsPapier p)
    {
        if (Handelsweise(f, p).Art == "q") return 0;
        var takt = BoersenTakt.SekundenJeTakt(PapierRegeln(f, p).Takt);
        return p.Eigen is null ? takt : Math.Min(takt, BoersenTakt.SekundenJeTakt("1d"));
    }

    private static BoersenFonds FondsZumHandeln(BoersenStand s, string? id)
    {
        var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
        if (f.Papiere.Any(p => p.Paket is not null))
            throw new BoersenFehler($"{f.Name} handelt nach den Sätzen aus „Kaufsätze Bruteforce“. Für andere Sätze leg dort einen neuen Fonds an.");
        return f.Gemeinsam is null ? f : throw new BoersenFehler($"{f.Name} ist eingefroren. Geändert wäre sein Mitlauf kein ehrlicher Test mehr.");
    }

    /// <summary>Der Stand für das Fenster. Läuft der Fonds, zählt, wonach der Agent wirklich handelt: Er kann auch einzeln geändert worden sein.</summary>
    public async Task<object> FondsHandelnStandAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        lock (e)
        {
            var f = FondsZumHandeln(s, id);
            var agenten = s.Agents.Where(a => a.FondsId == f.Id).ToList();
            return new
            {
                id = f.Id, name = f.Name, laeuft = agenten.Count > 0,
                modus = agenten.Count == 0 ? f.Modus : agenten.All(a => a.Mode == agenten[0].Mode) ? agenten[0].Mode : "gemischt",
                papiere = f.Papiere.Select(p =>
                {
                    var a = agenten.FirstOrDefault(x => x.Symbol == p.Symbol);
                    var (trArt, trSaetze) = Antrainiert(f, p);
                    var (art, saetze) = a is null ? Handelsweise(f, p) : (a.Art == "q" ? "q" : "saetze", [.. a.Regeln.Select(r => r.Satz)]);
                    return new
                    {
                        symbol = p.Symbol, name = p.Name.Length > 0 ? p.Name : p.Symbol, art, saetze, trainiertArt = trArt, trainiert = trSaetze,
                        haelt = a is not null && a.HeldQty > Eps, takt = BoersenTakt.Lesen(PapierRegeln(f, p).Takt).Name,
                        stufen = a?.MaxSteps ?? Math.Clamp(PapierRegeln(f, p).Stufen <= 0 ? 4 : PapierRegeln(f, p).Stufen, 1, 10), pause = a?.PauseTage ?? p.Pause,
                        kaufSatz = p.KaufSatz.Length > 0 ? BoersenKaufSatz.Text(p.KaufSatz, [], 0) : null,
                    };
                }).ToArray(),
            };
        }
    }

    /// <summary>Speichert nur die mitgeschickten Papiere; alle anderen und ihre Agenten bleiben, wie sie sind.</summary>
    public async Task<object> FondsHandelnAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");
        var modus = Text(d, "modus") is "auto" or "ask" ? Text(d, "modus") : null;
        // Erst alles lesen: Ist ein Satz falsch, wird gar nichts geändert.
        var neu = new Dictionary<string, BoersenFondsHandeln>();
        foreach (var x in (d["papiere"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var sym = Text(x, "symbol") ?? throw new BoersenFehler("Wertpapier fehlt");
            var g = new BoersenFondsHandeln { Art = Text(x, "art") == "saetze" ? "saetze" : "q" };
            try
            {
                var regeln = SaetzeLesen(x["saetze"] ?? new JsonArray(), pflicht: g.Art == "saetze")!;
                if (g.Art == "q" && regeln.FirstOrDefault(r => r.Side == "buy") is { } kauf)
                    throw new BoersenFehler($"„{kauf.Satz}“ ist ein Kaufsatz. Entscheidet der Lerner, kauft nur er. Wähle „Meine Sätze entscheiden“ oder nimm den Satz heraus.");
                if (regeln.FirstOrDefault(r => r.Mass == "zuversicht") is { } zuv)
                    throw new BoersenFehler($"„{zuv.Satz}“: Eine Zuversicht gibt es bei Fonds nicht. Nimm einen Satz mit Kurs oder Prozent.");
                g.Saetze = [.. regeln.Select(r => r.Satz)];
            }
            catch (BoersenFehler f) { throw new BoersenFehler($"{sym}: {f.Message}"); }
            neu[sym] = g;
        }

        (string, long) auftrag;
        string name;
        var geaendert = 0;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var f = FondsZumHandeln(s, id);
            foreach (var (sym, g) in neu)
            {
                var p = f.Papiere.FirstOrDefault(x => x.Symbol == sym) ?? throw new BoersenFehler($"{sym} gehört nicht zu {f.Name}");
                if (g.Art == "q" && p.Saetze.Count > 0) throw new BoersenFehler($"{sym} hat keinen Lerner, sondern einen festen Handelsplan. Hier entscheiden immer Sätze.");
            }
            foreach (var p in f.Papiere)
            {
                if (!neu.TryGetValue(p.Symbol, out var g)) continue;
                var (trArt, trSaetze) = Antrainiert(f, p);
                p.Eigen = g.Art == trArt && g.Saetze.SequenceEqual(trSaetze) ? null : g;
                foreach (var a in s.Agents.Where(a => a.FondsId == f.Id && a.Symbol == p.Symbol))
                {
                    var war = a.Regeln;
                    // Ein unveränderter Satz behält seinen Trefferzähler.
                    a.Regeln = [.. BoersenAgentSatz.LesenAlle(g.Saetze, pflicht: false).Select(r => war.FirstOrDefault(w => w.Satz == r.Satz) ?? r)];
                    a.Art = g.Art;
                    a.TaktPause = SchrittPause(f, p);
                    if (g.Art == "saetze") a.KursAbstand = 0;   // misst nur der Lerner; ein alter Wert verzerrte sonst die Beträge
                    a.Pending.Clear();                          // offene Vorschläge stammen aus den alten Regeln
                    AgentNotiz(a, "info", $"Über {f.Name} geändert: " + (g.Art == "q" ? "Der Lerner entscheidet" : "Deine Sätze entscheiden")
                        + (g.Saetze.Count > 0 ? ". Sätze: " + string.Join(" / ", g.Saetze) : ", ohne Notbremse"));
                    geaendert++;
                }
            }
            if (modus is not null)
            {
                f.Modus = modus;
                foreach (var a in s.Agents.Where(a => a.FondsId == f.Id && a.Mode != modus))
                {
                    a.Mode = modus;
                    if (modus == "auto") a.Pending.Clear();
                    AgentNotiz(a, "info", modus == "auto" ? "Handelt ab jetzt selbst" : "Macht ab jetzt nur Vorschläge");
                }
            }
            name = f.Name;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { ok = true, name, agenten = geaendert };
    }
}
