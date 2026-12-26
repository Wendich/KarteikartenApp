using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services.Boerse;

// Helfen Grenzen beim Sparplan? 100 EUR im Monat, DAX-Werte und Krypto, Tageskurse aus benchmarks/07.
// dotnet run -c Release            Messung (ERGEBNISSE.txt)
// dotnet run -c Release -- probe <Ordner>   echte Aufrufe von Rückblick und laufendem Plan, Spielstand nur im Speicher
const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
var T = typeof(BoersenSpiel);
if (args.Length > 1) { await Probe(args[1]); return; }

var termine = T.GetMethod("Termine", F)!;
var monat = new BoersenSparplan { Interval = "monthly", Day = 1 };
var alle = Directory.GetFiles("../07-zielbestand/kurse", "*_1d.json").Where(f => !Path.GetFileName(f).StartsWith('_')).Order()
    .Select(f => (N: Path.GetFileName(f)[..^8], K: JsonSerializer.Deserialize<Ablage>(File.ReadAllText(f))!.K.Where(k => k.Close > 0 && k.Open > 0 && k.Low > 0).ToList()))
    .Where(x => x.K.Count > 1500).Select(x => (x.N, x.K, T: (int[])termine.Invoke(null, [monat, x.K, 24.0])!)).ToArray();
var muster = new (string N, bool Alle, BoersenSparGrenze[] G)[] {
    ("unter 180-Tage-Schnitt", true, [G("unter", 180, 0)]), ("5 % unter 180-Tage-Schnitt", true, [G("unter", 180, 5)]),
    ("unter 30-, 90- und 180-Tage-Schnitt", true, [G("unter", 30, 0), G("unter", 90, 0), G("unter", 180, 0)]),
    ("über 180-Tage-Schnitt", true, [G("ueber", 180, 0)]), ("max. 5 % über 90-Tage-Tief", true, [G("tief", 90, 5)]),
    ("10 % unter Jahreshoch", true, [G("hoch", 365, 10)]), ("20 % unter Jahreshoch", true, [G("hoch", 365, 20)]),
    ("Vorgabe im Dialog: unter 180 und 10 % unter Hoch", true, [G("unter", 180, 0), G("hoch", 365, 10)]) };
foreach (var gebuehr in new[] { 0.0, 5.0 })
    foreach (var krypto in new[] { false, true })
    {
        var teil = alle.Where(x => x.N.Contains("-USD") == krypto).ToArray();
        var kosten = new BoersenSparGrenzen.Kosten(0, gebuehr, 0);
        Console.WriteLine($"\n######## {(krypto ? "Krypto" : "DAX")}: {teil.Length} Papiere, Gebühr {gebuehr} EUR je Kauf, 100 EUR im Monat, spätestens nach 6 Monaten / nie erzwungen");
        foreach (var (n, und, g) in muster)
        {
            string Zeile(double geduld)
            {
                var l = teil.SelectMany(x =>
                {
                    var p = BoersenSparGrenzen.Zusammen(x.K, g, und);
                    // Fünf-Jahres-Pläne, Start alle zwei Jahre, erst wenn 370 Tage Vorgeschichte da sind
                    return Enumerable.Range(0, 10).Select(j => x.K[0].Ts + (370 + j * 730.5) * 86400).Where(ab => ab + 5 * 365.25 * 86400 <= x.K[^1].Ts).Select(ab =>
                    {
                        int a = x.K.FindIndex(k => k.Ts >= ab), b = x.K.FindIndex(k => k.Ts >= ab + 5 * 365.25 * 86400);
                        return (M: BoersenSparGrenzen.Spielen(x.K, x.T, p, a, b, 100, geduld, kosten), O: BoersenSparGrenzen.Spielen(x.K, x.T, null, a, b, 100, geduld, kosten));
                    });
                }).ToArray();
                var d = l.Select(x => 100 * (x.M.Endwert / x.O.Endwert - 1)).Order().ToArray();
                return $"{d.Average(),6:+0.0;-0.0} % (Median {d[d.Length / 2],5:+0.0;-0.0}, besser {100.0 * d.Count(x => x > 0) / d.Length,3:0} % von {d.Length}, Ø Kaufkurs {100 * l.Average(x => x.M.Kaufkurs > 0 ? x.M.Kaufkurs / x.O.Kaufkurs - 1 : 0):+0.0;-0.0} %)";
            }
            Console.WriteLine($"{n,-50} {Zeile(6)} | {Zeile(0)}");
        }
    }
// Auto-Suche, zehn Jahre, geprüft auf dem letzten Drittel
var fund = new (double Plus, double Glueck)[alle.Length];
Parallel.For(0, alle.Length, new ParallelOptions { MaxDegreeOfParallelism = 48 }, i =>
{
    var (_, k, t) = alle[i]; var kosten = new BoersenSparGrenzen.Kosten(0, 5, 0);
    var von = k.FindIndex(x => x.Ts >= Math.Max(k[^1].Ts - 10 * 31_557_600.0, k[0].Ts + 366 * 86400.0));
    var f = BoersenSparGrenzen.Suchen(k, t, von, 100, 6, kosten, 100, 1);
    var p = BoersenSparGrenzen.Zusammen(k, f.Grenzen, true);
    fund[i] = (100 * (BoersenSparGrenzen.Spielen(k, t, p, f.Grenze, k.Count, 100, 6, kosten).Endwert / BoersenSparGrenzen.Spielen(k, t, null, f.Grenze, k.Count, 100, 6, kosten).Endwert - 1), f.Glueck);
});
Console.WriteLine($"\nAuto-Suche ({BoersenSparGrenzen.Raster.Length} Möglichkeiten, 5 EUR je Kauf) auf dem Prüfteil, {fund.Length} Papiere: im Mittel {fund.Average(x => x.Plus):+0.0;-0.0} %, besser bei {fund.Count(x => x.Plus > 0)}; Glücksprobe <= 5 %: {fund.Count(x => x.Glueck <= .05)} (Zufall: {fund.Length * .05:0})");

static BoersenSparGrenze G(string a, int t, double x) => new() { Art = a, Tage = t, Abstand = x };

static async Task Probe(string ordner)
{
    var T = typeof(BoersenSpiel);
    var spiel = new BoersenSpiel(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<BoersenSpiel>.Instance);
    var cache = (IDictionary)T.GetField("_cache", F)!.GetValue(spiel)!;
    var ein = Activator.CreateInstance(cache.GetType().GetGenericArguments()[1], true)!;
    var stand = new BoersenStand { Cash = 10000 }; stand.Settings.Currency = "EUR"; stand.Settings.FeeFixed = 1; stand.Settings.FeeMin = 5; stand.Settings.AfterHours = true; stand.Settings.Fractional = true;
    ein.GetType().GetField("Stand", F)!.SetValue(ein, stand); cache["probe"] = ein;
    async Task Test(string name, string js)
    {
        var u = System.Diagnostics.Stopwatch.StartNew();
        try { var r = JsonSerializer.Serialize(await spiel.SparplanTestAsync("probe", (JsonObject)JsonNode.Parse(js)!), JsonSerializerOptions.Web); File.WriteAllText(Path.Combine(ordner, $"sp-{name}.json"), r); Console.WriteLine($"{u.Elapsed.TotalSeconds:0.0} s {name}: {r}"); }
        catch (BoersenFehler e) { Console.WriteLine($"{name}: abgelehnt – {e.Message}"); }
    }
    await Test("selbst", """{"symbol":"SAP.DE","amount":100,"interval":"monthly","day":1,"jahre":10,"geduld":6,"alle":true,"grenzen":[{"art":"unter","tage":180,"abstand":0},{"art":"hoch","tage":365,"abstand":10}]}""");
    await Test("auto", """{"symbol":"SAP.DE","amount":100,"interval":"weekly","day":3,"jahre":10,"geduld":6,"auto":true}""");
    await Test("btc", """{"symbol":"BTC-USD","amount":100,"jahre":5,"geduld":0,"alle":false,"grenzen":[{"art":"tief","tage":90,"abstand":5},{"art":"ueber","tage":730,"abstand":0}]}""");
    await Test("leer", """{"symbol":"SAP.DE","amount":100,"grenzen":[]}""");
    await Test("zuviel", """{"symbol":"SAP.DE","amount":100,"grenzen":[{"art":"tief","tage":2000,"abstand":5}]}""");

    // Der laufende Plan mit der echten Ausführung des Spiels
    var los = T.GetMethod("SparplaeneAusfuehrenAsync", F)!;
    async Task Lauf(string was) { try { await (Task)los.Invoke(spiel, null)!; } catch (NullReferenceException) { /* Speichern: keine Datenbank */ } Zeig(was); }
    void Zeig(string was) { var p = stand.Plans[0]; Console.WriteLine($"{was,-34} angespart {p.Angespart,4} Käufe {p.Runs} Guthaben {stand.Cash:0} dran-in {p.Next - BoersenKurse.Jetzt():0} s sofort {p.Sofort} „{p.LastNote}“ {string.Join("; ", p.Stand.Select(z => $"{z.Text}: {z.Passt}, Schwelle {z.Schwelle:0.00}, Kurs {z.Kurs:0.00}"))}"); }
    var plan = new BoersenSparplan { Id = "a", Symbol = "SAP.DE", Name = "SAP", Amount = 100, Next = 1, Grenzen = [G("tief", 30, 0)] };
    plan.Grenzen[0].Art = "hoch"; plan.Grenzen[0].Abstand = 80;
    stand.Plans.Add(plan);
    await Lauf("Grenze passt nicht"); plan.Next = 1; await Lauf("zweite Rate"); await Lauf("gleich danach nochmal");
    plan.Pruefen = 0; plan.AngespartSeit -= 200 * 86400; await Lauf("Wartezeit um");
    plan.Next = 1; await Lauf("neue Rate wartet wieder"); plan.Pruefen = 0; plan.Grenzen[0] = G("ueber", 30, 0); plan.Alle = false; plan.Grenzen.Add(G("unter", 30, 0)); await Lauf("eine von zwei passt");
    plan.Next = 1; plan.Grenzen = [G("hoch", 30, 80)]; await Lauf("wartet"); plan.Next = BoersenKurse.Jetzt(); plan.Sofort = true; await Lauf("Jetzt ausführen");
    plan.Next = 1; plan.Sofort = true; stand.Cash = 20; await Lauf("Jetzt, aber kein Guthaben"); await Lauf("danach Ruhe");
    stand.Cash = 5000; plan.Grenzen = []; plan.Angespart = 0; plan.Next = 1; await Lauf("normaler Plan ohne Grenzen");
    // Eigener Takt: 2,5 Stunden, bei offener und geschlossener Börse
    (plan.Interval, plan.Takt, plan.Next) = ("takt", 2.5, BoersenKurse.Jetzt() - 60); await Lauf("Takt 2,5 h (nächster in 8940 s)");
    stand.Settings.AfterHours = false; plan.Next = BoersenKurse.Jetzt() - 60; await Lauf("Börse zu (Samstag)"); plan.Next = BoersenKurse.Jetzt(); plan.Sofort = true; await Lauf("Börse zu, Jetzt ausführen");
    async Task Aendern(string js) { try { await spiel.SparplanAsync("probe", (JsonObject)JsonNode.Parse(js)!); } catch (NullReferenceException) { } catch (BoersenFehler e) { Console.WriteLine("abgelehnt: " + e.Message); } }
    plan.Next = BoersenKurse.Jetzt() + 1000; await Aendern("""{"id":"a","amount":120,"interval":"takt","day":1,"active":false}"""); Zeig("nur Rate geändert: bleibt 1000 s");
    await Aendern("""{"id":"a","amount":120,"interval":"takt","takt":2160,"day":1}"""); Zeig("auf 90 Tage geändert");
    await Aendern("""{"id":"a","amount":120,"interval":"takt","takt":0.1,"day":1}""");
    foreach (var (n, sym, t) in new[] { ("fein", "SAP.DE", "2.5"), ("tag", "SAP.DE", "24"), ("quartal", "SAP.DE", "2184"), ("btcfein", "BTC-USD", "0.25"), ("us", "AAPL", "1") })
        await Test(n, $$"""{"symbol":"{{sym}}","amount":100,"interval":"takt","takt":{{t}},"jahre":3,"geduld":0.5,"grenzen":[{"art":"unter","tage":10,"abstand":1}]}""");
}
record Ablage(List<Kerze> K, BoersenMeta M);
