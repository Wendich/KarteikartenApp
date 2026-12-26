using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services.Boerse;

// Aufruf: dotnet run -c Release -- dax|krypto|stunde      (Kurse liegen danach in kurse/)
var was = args.Length > 0 ? args[0] : "dax";
if (was == "agent") { await AgentProbe.Laufen(args[1]); return; }
if (was == "risiko") { RisikoEichung.Laufen(); return; }
var krypto = was == "krypto"; var stunde = was == "stunde";
var jetzt = new DateTimeOffset(2026, 12, 23, 23, 0, 0, TimeSpan.Zero);   // fest, damit es wiederholbar bleibt
Directory.CreateDirectory("kurse");
async Task<(List<Kerze>, BoersenMeta)?> Hole(string s, string iv, DateTimeOffset ab)
{
    var f = $"kurse/{s.Replace("^", "_")}_{iv}.json";
    if (!File.Exists(f))
    {
        try
        {
            var (k, m) = await BoersenKurse.VerlaufAsync(s, ab.ToUnixTimeSeconds(), jetzt.ToUnixTimeSeconds(), iv);
            await File.WriteAllTextAsync(f, JsonSerializer.Serialize(new Ablage(k, m))); await Task.Delay(300);
        }
        catch (Exception e) { Console.WriteLine($"FEHLT {s} {iv}: {e.Message}"); return null; }
    }
    var a = JsonSerializer.Deserialize<Ablage>(await File.ReadAllTextAsync(f))!;
    return (a.K.Where(x => x.Close > 0).ToList(), a.M);
}
var liste = krypto
    ? ["BTC-USD", "ETH-USD", "XRP-USD", "LTC-USD", "BCH-USD", "ADA-USD", "XLM-USD", "XMR-USD", "DOGE-USD", "LINK-USD", "BNB-USD", "SOL-USD", "TRX-USD", "ETC-USD"]
    : JsonNode.Parse(File.ReadAllText("../../Karteikarten WebApp/wwwroot/boerse/spiel/indizes.json"))!["indizes"]!.AsArray()
        .First(x => (string)x!["id"]! == "dax")!["werte"]!.AsArray().Select(x => (string)x![0]!).ToArray();
var jahr = krypto ? 365 : 252; var ab0 = new DateTimeOffset(2005, 1, 1, 0, 0, 0, TimeSpan.Zero);
var mk = await Hole(krypto ? "BTC-USD" : "^GDAXI", "1d", ab0);
var markt = new Papier("markt", mk!.Value.Item1, mk.Value.Item2, jahr); markt.Vorbereiten(null);
var alle = new List<Papier>(); var fein = new Dictionary<string, (List<Kerze>, BoersenMeta)>();
foreach (var s in liste)
{
    if (await Hole(s, "1d", ab0) is not { } h) continue;
    if (h.Item1.Count < 900) { Console.WriteLine($"zu kurz: {s}"); continue; }
    var p = new Papier(s, h.Item1, h.Item2, jahr); p.Vorbereiten(markt); alle.Add(p);
    if (stunde && await Hole(s, "60m", jetzt.AddDays(-698)) is { } q) fein[s] = q;
}
Console.WriteLine($"{alle.Count} Papiere, {alle.Sum(p => p.K.Count)} Tageskerzen");

var uhr = System.Diagnostics.Stopwatch.StartNew(); Alt.Kerne(4);
var fenster = stunde ? 1 : 12; var tage = stunde ? 1.5 * 365 : 730.0;
var aus = new ConcurrentBag<(int F, string Sym, Dictionary<string, Lauf> L, double PZufall)>();
var auftraege = new List<Action>();
for (var f = 0; f < fenster; f++)
{
    var ende = jetzt.AddDays(-f * tage / 3); var anfang = ende.AddDays(-tage); var nr = fenster - f;
    var pruefAb = ende.AddDays(-tage / 3).ToUnixTimeSeconds();
    var modell = Modell.Lernen(alle, pruefAb);
    Console.WriteLine($"Abschnitt {nr}: Prüfung {DateTimeOffset.FromUnixTimeSeconds(pruefAb):yyyy-MM-dd} bis {ende:yyyy-MM-dd}, {modell.Proben} Proben, {modell}");
    foreach (var p in alle) auftraege.Add(() =>
    {
        try
        {
            var bisTs = ende.ToUnixTimeSeconds();
            var tag = p.K.TakeWhile(k => k.Ts <= bisTs).ToList();
            var (kerzen, takt) = stunde ? (fein[p.Sym].Item1, "60m") : (tag, "1d");
            var i0 = kerzen.FindIndex(k => k.Ts >= anfang.ToUnixTimeSeconds());
            var vorlauf = stunde ? 3061 : 562;
            if (i0 < 0 || (!stunde && (i0 < 312 || kerzen[i0].Ts > anfang.AddDays(10).ToUnixTimeSeconds()))) return;
            var schnitt = Math.Max(0, i0 - vorlauf); var stueck = kerzen.Skip(schnitt).ToList();
            var beginn = Math.Max(i0 - schnitt, BoersenQAgent.Vorlauf); var grenze = beginn + (stueck.Count - beginn) * 2 / 3;
            var r = Alt.Rechnen(p.Sym, stueck, p.Meta, beginn, 10000, 20, takt);
            // Das neue Verfahren startet am selben Tag wie der Prüfteil des alten
            var teil = new Papier(p.Sym, tag, p.Meta, jahr) { Sig = p.Sig, X = p.X };
            var von = tag.FindIndex(k => k.Ts >= stueck[grenze].Ts - 43200);
            var l = Neu.Alle(teil, von, modell);
            var pr = r["pruefung"]!; double Z(string n) => (double)pr[n]!;
            var st = (double)r["start"]!; double? mz = (double?)r["zufall"]?["marktzeit"];
            l["alt"] = new(Z("ertrag"), Z("rueckschlag"), Z("kaeufe") + Z("verkaeufe"), (Z("kaeufe") + Z("verkaeufe")) * 5 / st * 100, mz ?? double.NaN);
            l["alt Lernteil"] = new((double)r["lern"]!["ertrag"]!, (double)r["lern"]!["rueckschlag"]!, 0, 0, double.NaN);
            aus.Add((nr, p.Sym, l, (double?)r["zufall"]?["pWert"] ?? double.NaN));
        }
        catch (Exception e) { Console.WriteLine($"FEHLER {p.Sym} {nr}: {(e.InnerException ?? e).Message}"); }
    });
}
Parallel.ForEach(auftraege, new ParallelOptions { MaxDegreeOfParallelism = 16 }, a => a());
Console.WriteLine($"{aus.Count} von {auftraege.Count} Läufen in {uhr.Elapsed.TotalSeconds:0} s\n");

string[] namen = ["alt Lernteil", "alt", "modell", "regel", "schwankung", "halten", "halb halten"];
var gr = aus.GroupBy(x => x.F).OrderBy(g => g.Key).ToArray();
double Mittel(string n, Func<Lauf, double> w) => gr.Average(g => { var v = g.Select(x => w(x.L[n])).Where(double.IsFinite).DefaultIfEmpty(double.NaN).ToArray(); return v.Average(); });
Console.WriteLine($"{"",-14}{"Ertrag %",10}{"Einbruch %",12}{"Handel",8}{"Gebühr %",10}{"investiert %",14}{"% im Plus",11}{"Median %",10}{"Zeitpunkte",12}");
double Median(string n) { var v = aus.Select(x => x.L[n].Ertrag).Order().ToArray(); return v[v.Length / 2]; }
// Zeitpunkte: Ertrag über das hinaus, was derselbe investierte Anteil mit „nur halten“ gebracht hätte (Näherung)
double Zeitpunkte(string n) => gr.Average(g => g.Where(x => double.IsFinite(x.L[n].Marktzeit)).Select(x => x.L[n].Ertrag - x.L[n].Marktzeit / 100 * x.L["halten"].Ertrag).DefaultIfEmpty(0).Average());
foreach (var n in namen)
    Console.WriteLine($"{n,-14}{Mittel(n, l => l.Ertrag),10:0.0}{Mittel(n, l => l.Einbruch),12:0.0}{Mittel(n, l => l.Handel),8:0.0}{Mittel(n, l => l.Gebuehr),10:0.00}{Mittel(n, l => l.Marktzeit),14:0}{100.0 * aus.Count(x => x.L[n].Ertrag > 0) / aus.Count,11:0}{Median(n),10:0.0}{Zeitpunkte(n),12:0.0}");
Console.WriteLine("\nErtrag je Abschnitt (Mittel über die Papiere):");
foreach (var g in gr) Console.WriteLine($"  {g.Key,2} (n={g.Count(),2}) " + string.Join("  ", namen.Skip(1).Select(n => $"{n} {g.Average(x => x.L[n].Ertrag),6:0.0}")));
if (gr.Length > 1)
{
    // Gewürfelt wird über Abschnitte, nicht über Papiere: Aktien eines Index bewegen sich gemeinsam.
    Console.WriteLine("\nUnterschied im Ertrag, 95-%-Spanne (Bootstrap über Abschnitte):");
    foreach (var (a, b) in new[] { ("modell", "alt"), ("regel", "alt"), ("schwankung", "alt"), ("alt", "halten"), ("modell", "halten"), ("regel", "halten"), ("modell", "schwankung"), ("alt", "halb halten") })
        foreach (var (wn, w) in new (string, Func<Lauf, double>)[] { ("Ertrag", l => l.Ertrag), ("Einbruch", l => l.Einbruch) })
        {
            var d = gr.Select(g => g.Average(x => w(x.L[a]) - w(x.L[b]))).ToArray(); var z = new Random(1);
            var bs = Enumerable.Range(0, 10000).Select(_ => Enumerable.Range(0, d.Length).Average(_ => d[z.Next(d.Length)])).Order().ToArray();
            Console.WriteLine($"  {a,-11} - {b,-11} {wn,-9}{d.Average(),6:0.0}  [{bs[250],6:0.0} bis {bs[9750],6:0.0}]  höher in {d.Count(x => x > 0)} von {d.Length}");
        }
}
var pz = aus.Select(x => x.PZufall).Where(double.IsFinite).ToArray();
Console.WriteLine($"\nAltes Verfahren gegen Zufallszeitpunkte: p < 0,05 bei {pz.Count(x => x < .05)} von {pz.Length} ({100.0 * pz.Count(x => x < .05) / Math.Max(1, pz.Length):0.0} %; reiner Zufall wären 5 %)");

record Ablage(List<Kerze> K, BoersenMeta M);
