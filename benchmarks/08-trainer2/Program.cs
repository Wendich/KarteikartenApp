using System.Text.Json;
using Karteikarten_WebApp.Services.Boerse;

// Misst das Tiefentraining (früher Schnelltrainer 2, Faster) auf Stundenkursen der DAX-Werte (Zwischenspeicher aus benchmarks/07).
// Aufruf: dotnet run -c Release -- [Proben]          Ergebnis: ERGEBNISSE.txt
if (args is ["zugleich"]) { await Antwort.Zugleich(); return; }
if (args.Length > 1) { await Antwort.Laufen(args[1]); await Antwort.Zugleich(); return; }
var proben = args.Length > 0 ? int.Parse(args[0]) : 200;
var alle = Directory.GetFiles("../07-zielbestand/kurse", "*_60m.json").Where(f => !Path.GetFileName(f).StartsWith('_')).Order()
    .Select(f => (N: Path.GetFileName(f)[..^9], K: JsonSerializer.Deserialize<Ablage>(File.ReadAllText(f))!.K.Where(k => k.Close > 0 && k.Open > 0).ToList()))
    .Where(x => x.K.Count > 2500).ToArray();
var broker = new (string N, BoersenTrainer2.Kosten K)[] {
    ("Trading 212", new(0, 0, .0005)), ("IBKR", new(.0005, 1.25, .0005)), ("Spiel 5 EUR", new(0, 5, .0005)) };

// Selbstprobe: Reine Zufallskurse dürfen die Glücksprobe nur in rund 5 % der Fälle bestehen,
// eingebaute Ordnung (Bewegung setzt sich fort) muss sie finden.
foreach (var (was, treue) in new[] { ("Zufallskurse", 0.0), ("Kurse mit schwachem Trend", .12), ("Kurse mit starkem Trend", .3) })
{
    int treffer = 0, zahl = 60;
    Parallel.For(0, zahl, new ParallelOptions { MaxDegreeOfParallelism = 48 }, s =>
    {
        var z = new Random(s); double p = 100, lage = 0; var c = new double[4300]; var a = new double[4300];
        for (var i = 0; i < c.Length; i++)
        {
            lage = .98 * lage + .2 * (z.NextDouble() - .5) * 3.46;
            a[i] = p; p *= Math.Exp(.005 * (3.46 * (z.NextDouble() - .5) + treue * lage)); c[i] = p;
        }
        var e = BoersenTrainer2.Suchen(a, c, [2, 5], BoersenTrainer2.RueckStunde, 1, 2200, 9, 10000, .2, broker[0].K, 99, 1);
        if (e.Glueck <= .05) Interlocked.Increment(ref treffer);
    });
    Console.WriteLine($"Selbstprobe {was}: Glücksprobe bestanden in {100.0 * treffer / zahl:0} % von {zahl}");
}
foreach (var (bn, bk, takte, jahre) in broker.Select(b => (b.N, b.K, T: BoersenTrainer2.Leiter(16, 1, 72), J: 2.0))
    .Append(("Trading 212, 50 Takte von 1 bis 72 h", broker[0].K, BoersenTrainer2.Leiter(50, 1, 72), 2.0))
    .Append(("Trading 212, 20 Takte von 4 bis 24 h", broker[0].K, BoersenTrainer2.Leiter(20, 4, 24), 2.0))
    .Append(("Trading 212, letztes halbes Jahr", broker[0].K, BoersenTrainer2.Leiter(16, 1, 72), .5))
    .Append(("Trading 212, letztes Jahr", broker[0].K, BoersenTrainer2.Leiter(16, 1, 72), 1.0))
    .Append(("Trading 212, letzte 3 Jahre (Tageskurse)", broker[0].K, BoersenTrainer2.Leiter(16, 9, 72), 3.0))
    .Append(("Trading 212, letzte 5 Jahre (Tageskurse)", broker[0].K, BoersenTrainer2.Leiter(16, 9, 72), 5.0)))
{
    var uhr = System.Diagnostics.Stopwatch.StartNew();
    var e = new BoersenTrainer2.Ergebnis[alle.Length];
    Parallel.For(0, alle.Length, new ParallelOptions { MaxDegreeOfParallelism = 48 }, i =>
    {
        var k = alle[i].K;
        var rueck = jahre > 2 ? BoersenTrainer2.RueckTag : BoersenTrainer2.RueckStunde;
        if (jahre > 2) k = JsonSerializer.Deserialize<Ablage>(File.ReadAllText($"../07-zielbestand/kurse/{alle[i].N}_1d.json"))!.K.Where(x => x.Close > 0 && x.Open > 0).ToList();
        k = k.Skip(Math.Max(0, k.FindIndex(x => x.Ts >= k[^1].Ts - jahre * 31_557_600) - rueck[^1] - 1)).ToList();
        var jahr = (k[^1].Ts - k[0].Ts) / 31_557_600;
        var tage = k.Select(x => (long)(x.Ts / 86400)).Distinct().Count();
        e[i] = BoersenTrainer2.Suchen([.. k.Select(x => x.Open)], [.. k.Select(x => x.Close)], takte, rueck, jahre > 2 ? 1 / 9.0 : 1,
            k.Count / jahr, k.Count / (double)tage, 10000, .2, bk, proben, 1);
    });
    Console.WriteLine($"\n######## {bn}: {alle.Length} Papiere, {e[0].Vergleiche} Vergleiche je Papier, {proben} Glücksproben, {uhr.Elapsed.TotalSeconds:0} s");
    Console.WriteLine($"Prüfteil im Mittel: Tiefentraining {e.Average(x => x.Pruefen.Ertrag):+0.0;-0.0} %  (Einbruch {e.Average(x => x.Pruefen.Einbruch):0.0}, investiert {e.Average(x => x.Pruefen.Investiert):0} %, Handel {e.Average(x => x.Pruefen.Handel):0.0}) | "
        + $"halten mit gleichem Bestand {e.Average(x => x.GleichErtrag):+0.0;-0.0} % | nur halten {e.Average(x => x.HaltenErtrag):+0.0;-0.0} % (Einbruch {e.Average(x => x.HaltenEinbruch):0.0}) | Lernteil {e.Average(x => x.Lernen.Ertrag):+0.0;-0.0} %");
    var d = e.Select(x => x.Pruefen.Ertrag - x.GleichErtrag).ToArray(); var m = d.Average(); var se = Math.Sqrt(d.Sum(x => (x - m) * (x - m)) / (d.Length - 1) / d.Length);
    Console.WriteLine($"Vorsprung vor gleichem Bestand {m:+0.00;-0.00} Punkte (Standardfehler {se:0.00}, zu klein, da Papiere zusammenhängen), besser bei {d.Count(x => x > 0)} von {d.Length}");
    Console.WriteLine($"Glücksprobe <= 5 %: {e.Count(x => x.Glueck <= .05)} von {e.Length} (Zufall: {e.Length * .05:0}); Zeitpunkte im Prüfteil <= 5 %: {e.Count(x => x.Zeitpunkte <= .05)} von {e.Length}");
    var g = e.Where(x => x.Glueck <= .05).ToArray();
    if (g.Length > 0) Console.WriteLine($"  nur bestandene: Vorsprung {g.Average(x => x.Pruefen.Ertrag - x.GleichErtrag):+0.00;-0.00}");
    Console.WriteLine("Gewählter Takt: " + string.Join("  ", e.GroupBy(x => x.E.Takt).OrderBy(x => x.Key).Select(x => $"{x.Key:0.0#}h×{x.Count()}")));
    Console.WriteLine("Bester Lernwert je Takt (Mittel, Punkte×100): " + string.Join("  ", takte.Select((t, j) => $"{t:0.0#}h {100 * e.Average(x => x.Takte[j].Punkte):0.00}")));
Console.WriteLine($"Vorsicht: {string.Join("  ", e.GroupBy(x => x.E.Vorsicht).OrderBy(x => x.Key).Select(x => $"{BoersenTrainer2.Vorsichten[x.Key]}×{x.Count()}"))} | Rückblick: {string.Join("  ", e.GroupBy(x => x.E.Rueck).OrderBy(x => x.Key).Select(x => $"{(jahre > 2 ? BoersenTrainer2.RueckTag : BoersenTrainer2.RueckStunde)[x.Key]}×{x.Count()}"))} | gesehene Bilder {e.Average(x => x.Tabelle.Count(b => b.Kerzen > 0)):0}, mit >= 10 Kerzen {e.Average(x => x.Tabelle.Count(b => b.Kerzen >= 10)):0}");
}
record Ablage(List<Kerze> K, BoersenMeta M);
