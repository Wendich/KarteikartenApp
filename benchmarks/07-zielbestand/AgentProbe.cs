using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services.Boerse;

/// Probe des laufenden Risiko-Agenten: dieselbe Entscheidung und Order-Abwicklung wie im Spiel,
/// Tag für Tag auf alten Kursen, gegen die Rechnung aus BoersenRisiko.Spielen. Dazu ein echter Aufruf von RisikoAsync.
static class AgentProbe
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    public static async Task Laufen(string ziel)
    {
        Agent(false); var stand = Agent(true); await Antwort(ziel, stand);
    }

    static BoersenStand Agent(bool bruch)
    {
        Console.WriteLine($"── Bruchstücke {(bruch ? "erlaubt" : "nicht erlaubt")}");
        var T = typeof(BoersenSpiel);
        var k = JsonSerializer.Deserialize<Ablage>(File.ReadAllText("kurse/RHM.DE_1d.json"))!.K.Where(x => x.Close > 0).ToList();
        var stand = Alt.Stand(); stand.Cash = 20000; stand.Settings.AfterHours = true; stand.Settings.Fractional = bruch;
        var a = new BoersenAgent { Id = "x", Symbol = "RHM.DE", Name = "RHM", Art = "risiko", Topf = 10000, MaxEinbruch = 20, Amount = 10000, MaxSteps = 1, Mode = "auto" };
        stand.Agents.Add(a);
        var schritt = T.GetMethod("RisikoSchritt", F)!; var handeln = T.GetMethod("AgentHandeln", F)!;
        var kt = handeln.GetParameters()[4].ParameterType; int von = k.Count - 1000;
        for (var i = von; i < k.Count; i++)
        {
            if (schritt.Invoke(null, [stand, a, k[i].Close, k, i, "EQUITY", k[i].Ts]) is not { } r) continue;
            var (seite, grund, _) = ((string, string, BoersenAgentRegel?))r;
            var q = JsonSerializer.Deserialize(new JsonObject { ["Symbol"] = "RHM.DE", ["Price"] = k[i].Close, ["PriceBase"] = k[i].Close, ["Currency"] = "EUR", ["Fx"] = 1, ["Open"] = true, ["Type"] = "EQUITY" }.ToJsonString(), kt);
            var text = handeln.Invoke(null, [stand, a, seite, k[i].Close, q, grund, a.Amount, a.VerkaufAnteil]);
            Console.WriteLine($"{DateTimeOffset.FromUnixTimeSeconds((long)k[i].Ts):yyyy-MM-dd} {seite} {text}");
        }
        var wert = a.Topf + a.Realized - a.HeldCost + a.HeldQty * k[^1].Close;
        var soll = BoersenRisiko.Spielen(k, BoersenRisiko.Schwankung(k), von, k.Count, 10000, 20, _ => 5);
        Console.WriteLine($"Agent {wert / 100 - 100:0.0} % mit {a.Buys + a.Sells} Handeln, Konto {stand.Cash + a.HeldQty * k[^1].Close - 20000:0} EUR | Rechnung {soll.Ertrag:0.0} % mit {soll.Handel}");
        return stand;
    }

    static async Task Antwort(string ziel, BoersenStand stand)
    {
        var T = typeof(BoersenSpiel);
        // RisikoAsync mit einem Spielstand nur im Speicher
        var spiel = (object)new BoersenSpiel(null!, null!);
        var cache = (IDictionary)T.GetField("_cache", F)!.GetValue(spiel)!; var et = cache.GetType().GetGenericArguments()[1];
        var ein = Activator.CreateInstance(et, true)!;
        foreach (var m in et.GetMembers(F)) if (m.Name == "Stand") { if (m is PropertyInfo p) p.SetValue(ein, stand); else ((FieldInfo)m).SetValue(ein, stand); }
        cache["probe"] = ein;
        foreach (var (s, t, e) in new[] { ("SAP.DE", 10000, 20), ("AAPL", 300, 10), ("BTC-USD", 5000, 30), ("DTE.DE", 10000, 60) })
        {
            var x = await ((BoersenSpiel)spiel).RisikoAsync("probe", (JsonObject)JsonNode.Parse($"{{\"symbol\":\"{s}\",\"topf\":{t},\"einbruch\":{e},\"jahre\":5}}")!);
            var js = JsonSerializer.Serialize(x); Console.WriteLine(js);
            if (s == "SAP.DE") File.WriteAllText(ziel, js);
        }
    }
}
