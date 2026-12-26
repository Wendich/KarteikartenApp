using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services.Boerse;

/// Echter Aufruf von Trainer2Async mit einem Spielstand nur im Speicher; schreibt die Antworten in einen Ordner.
static class Antwort
{
    /// Zwei große Läufe zugleich: Auf welchen CPUs wird gerechnet, und stören sich die Balken?
    public static async Task Zugleich()
    {
        var spiel = Spiel();
        Task<object> Los(string sym, string lauf, string b) => spiel.Trainer2Async("probe", (JsonObject)JsonNode.Parse($"{{\"symbol\":\"{sym}\",\"lauf\":\"{lauf}\",\"topf\":10000,\"einbruch\":20,\"broker\":\"{b}\",\"auto\":true,\"anzahl\":50}}")!);
        async Task<double> Zeit(params Task<object>[] t) { var u = Stopwatch.StartNew(); await Task.WhenAll(t); return u.Elapsed.TotalSeconds; }
        await Zeit(Los("SAP.DE", "a", "t212"), Los("SIE.DE", "b", "t212"));          // Kurse in den Zwischenspeicher
        Console.WriteLine($"allein {await Zeit(Los("SAP.DE", "a", "t212")):0.0} s");
        var lesen = typeof(BoersenSpiel).Assembly.GetType("Karteikarten_WebApp.Services.Boerse.BoersenFortschritt")!.GetMethod("Lesen")!;
        var beide = Zeit(Los("SAP.DE", "a", "t212"), Los("SIE.DE", "b", "t212"));
        while (!beide.IsCompleted)
        {
            await Task.Delay(400);
            var cpus = Directory.GetDirectories("/proc/self/task").Select(d => { try { return File.ReadAllText(d + "/stat"); } catch { return ""; } })
                .Where(x => x.Contains("(Tiefentraining") && x[(x.LastIndexOf(')') + 2)..].StartsWith('R')).Select(x => int.Parse(x[(x.LastIndexOf(')') + 2)..].Split(' ')[36])).ToArray();
            Console.WriteLine($"rechnende Threads {cpus.Length}, außerhalb 72-95/168-191: {cpus.Count(c => c is not (>= 72 and <= 95 or >= 168 and <= 191))}; "
                + string.Join(" | ", new[] { "a", "b" }.Select(l => JsonSerializer.Serialize(lesen.Invoke(null, ["probe|tief|" + l])))));
        }
        Console.WriteLine($"beide zugleich {await beide:0.0} s");
    }

    static BoersenSpiel Spiel()
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var spiel = new BoersenSpiel(null!, null!);
        var cache = (IDictionary)typeof(BoersenSpiel).GetField("_cache", F)!.GetValue(spiel)!;
        var ein = Activator.CreateInstance(cache.GetType().GetGenericArguments()[1], true)!;
        var stand = new BoersenStand(); stand.Settings.Currency = "EUR"; stand.Settings.FeeFixed = 1; stand.Settings.FeeMin = 5;
        ein.GetType().GetField("Stand", F)!.SetValue(ein, stand); cache["probe"] = ein;
        return spiel;
    }

    public static async Task Laufen(string ordner)
    {
        var spiel = Spiel();
        foreach (var (name, felder) in new[] {
            ("auto", "\"auto\":true"), ("fuenfzig", "\"auto\":true,\"anzahl\":50,\"von\":1.5,\"bis\":12.25"), ("fein", "\"auto\":true,\"anzahl\":20,\"von\":0.25,\"bis\":3"),
            ("halb", "\"auto\":true,\"jahre\":0.5"), ("eins", "\"auto\":true,\"jahre\":1"), ("fuenf", "\"auto\":true,\"jahre\":5"), ("dreibtc", "\"auto\":true,\"jahre\":3"), ("x tag", "\"auto\":false,\"takt\":2.5,\"jahre\":3"), ("x kurz", "\"auto\":true,\"bis\":8,\"jahre\":5"), ("handtag", "\"auto\":false,\"takt\":18,\"jahre\":5"),
            ("eng", "\"auto\":true,\"anzahl\":16,\"von\":2,\"bis\":2.25"), ("btc", "\"auto\":true,\"anzahl\":50,\"von\":1,\"bis\":3"), ("hand", "\"auto\":false,\"takt\":2.5"),
            ("x zu eng", "\"auto\":true,\"anzahl\":50,\"von\":2,\"bis\":2.5"), ("x verkehrt", "\"auto\":true,\"von\":5,\"bis\":2"), ("x 51", "\"auto\":true,\"anzahl\":51"), ("x 73h", "\"auto\":true,\"bis\":73") })
        {
            var (s, b) = name.EndsWith("btc") ? ("BTC-USD", "spiel") : ("SAP.DE", "t212");
            var uhr = Stopwatch.StartNew();
            try
            {
                var x = await spiel.Trainer2Async("probe", (JsonObject)JsonNode.Parse($"{{\"symbol\":\"{s}\",\"topf\":10000,\"einbruch\":20,\"broker\":\"{b}\",{felder}}}")!);
                var js = JsonSerializer.Serialize(x);
                var o = JsonNode.Parse(js)!; string T(string f) => DateTimeOffset.FromUnixTimeSeconds((long)o[f]!.GetValue<double>()).ToString("yyyy-MM-dd"); Console.WriteLine($"{uhr.Elapsed.TotalSeconds:0.0} s {name}: {o["vergleiche"]} Vergleiche, Glück {o["glueck"]!.GetValue<double>():0.0} %, Takt {o["takt"]!.GetValue<double>():0.00}, fein {o["fein"]}, {T("von")} | {T("grenze")} | {T("bis")} investiert {o["pruefen"]!["investiert"]!.GetValue<double>():0} % Hinweis: {o["hinweis"]} Takte " + string.Join(" ", o["takte"]!.AsArray().Select(t => t!["takt"]!.GetValue<double>().ToString("0.##"))));
                File.WriteAllText(Path.Combine(ordner, $"t2-{name}.json"), js);
            }
            catch (BoersenFehler e) { Console.WriteLine($"{name}: abgelehnt – {e.Message}"); }
        }
    }
}
