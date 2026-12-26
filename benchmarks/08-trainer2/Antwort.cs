using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services.Boerse;

/// Echter Aufruf von Trainer2Async mit einem Spielstand nur im Speicher; schreibt die Antworten in einen Ordner.
static class Antwort
{
    public static async Task Laufen(string ordner)
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var spiel = new BoersenSpiel(null!, null!);
        var cache = (IDictionary)typeof(BoersenSpiel).GetField("_cache", F)!.GetValue(spiel)!;
        var ein = Activator.CreateInstance(cache.GetType().GetGenericArguments()[1], true)!;
        var stand = new BoersenStand(); stand.Settings.Currency = "EUR"; stand.Settings.FeeFixed = 1; stand.Settings.FeeMin = 5;
        ein.GetType().GetField("Stand", F)!.SetValue(ein, stand); cache["probe"] = ein;
        foreach (var (s, auto, t, b) in new[] { ("SAP.DE", true, 0, "t212"), ("SAP.DE", false, 2.5, "ibkr"), ("SAP.DE", false, .4, "t212"), ("AAPL", true, 0, "ibkr"), ("BTC-USD", true, 0, "spiel"), ("BTC-USD", true, 0, "t212"), ("SAP.DE", false, .1, "t212") })
        {
            var uhr = Stopwatch.StartNew();
            try
            {
                var x = await spiel.Trainer2Async("probe", (JsonObject)JsonNode.Parse(FormattableString.Invariant($$"""{"symbol":"{{s}}","topf":10000,"einbruch":20,"auto":{{(auto ? "true" : "false")}},"takt":{{t}},"broker":"{{b}}"}"""))!);
                var js = JsonSerializer.Serialize(x);
                Console.WriteLine($"{uhr.Elapsed.TotalSeconds:0.0} s {s} {(auto ? "auto" : t)} {b}: {js[..Math.Min(js.Length, 780)]}");
                File.WriteAllText(Path.Combine(ordner, $"t2-{s}-{(auto ? "auto" : "hand")}.json"), js);
            }
            catch (BoersenFehler e) { Console.WriteLine($"{s} {t} {b}: abgelehnt – {e.Message}"); }
        }
    }
}
