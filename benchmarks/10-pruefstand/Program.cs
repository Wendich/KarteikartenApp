// Ein Fall des Prüfstands: dieselben Papiere und derselbe Zeitraum, nacheinander mit jeder Variante.
// Aufruf: pruefstand <Papiere, mit / getrennt> <Takt> <Jahre> <Ende JJJJ-MM-TT> <tief 0|1> <Seed> <Variante> [<Variante> …]
// Variante: name oder name:Klasse.Feld=Wert,Klasse.Feld=Wert – oder name:grundstock=50 für ein Feld der Anfrage, runden=400 für genau so viele Runden, wissen=1 für das gemeinsame Wissen, auto=1 für die Automatik, ki=1-klein für die KI-Schalter (Wissen-Bremse).
// Ausgabe: je Variante eine JSON-Zeile. Es wird nichts gespeichert und kein Spielstand angefasst.
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services.Boerse;

const BindingFlags Alles = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var (papiere, takt, jahre, ende, tief, seed) = (args[0].Split('/'), args[1], double.Parse(args[2]),
    new DateTimeOffset(DateTime.Parse(args[3]), TimeSpan.Zero), args[4] == "1", args[5]);

var spiel = new BoersenSpiel(null!, null!);
var cache = (IDictionary)typeof(BoersenSpiel).GetField("_cache", Alles)!.GetValue(spiel)!;
var eintrag = Activator.CreateInstance(cache.GetType().GetGenericArguments()[1], true)!;
var stand = new BoersenStand();
(stand.Settings.Currency, stand.Settings.FeeFixed, stand.Settings.FeeMin) = ("EUR", 1, 5);
eintrag.GetType().GetField("Stand", Alles)!.SetValue(eintrag, stand);
cache["probe"] = eintrag;

void Setzen(string wo, string wert)
{
    var teile = wo.Split('.');
    var t = typeof(BoersenSpiel).Assembly.GetType("Karteikarten_WebApp.Services.Boerse." + teile[0]) ?? throw new Exception("Klasse fehlt: " + teile[0]);
    var art = t.GetField(teile[1], Alles)?.FieldType ?? t.GetProperty(teile[1], Alles)?.PropertyType ?? throw new Exception("Feld fehlt: " + wo);
    var x = Convert.ChangeType(wert, art, CultureInfo.InvariantCulture);
    if (t.GetField(teile[1], Alles) is { } f) f.SetValue(null, x); else t.GetProperty(teile[1], Alles)!.SetValue(null, x);
}
typeof(BoersenSpiel).GetField("MessEnde", Alles)!.SetValue(null, ende);
if (tief) Setzen("BoersenTief.An", "true");

foreach (var variante in args[6..])
{
    var (name, rest) = variante.Split(':', 2) is { Length: 2 } v ? (v[0], v[1].Split(',')) : (variante, []);
    var d = new JsonObject
    {
        ["takt"] = takt, ["jahre"] = jahre, ["start"] = 10000.0, ["einsatz"] = 10000.0, ["stufen"] = 4.0, ["rasterWeite"] = 1.0,
        ["charakter"] = "auto", ["verlust"] = 15.0, ["verkaufAnteil"] = 100.0, ["verkaufSuchen"] = true, ["kursStufen"] = "auto",
        ["pause"] = -1.0, ["kauffreude"] = 0.0, ["quoteVon"] = 0.0, ["quoteBis"] = 5.0, ["seed"] = seed, ["grundstock"] = 0.0,
    };
    if (papiere.Length > 1) d["symbole"] = new JsonArray([.. papiere.Select(x => JsonValue.Create(x))]); else d["symbol"] = papiere[0];
    foreach (var x in rest)
    {
        var (feld, wert) = (x.Split('=')[0], x.Split('=')[1]);
        if (feld == "runden") d["seed"] = $"{seed}-{wert}"; else if (feld == "ki") d["ki"] = new JsonObject { ["wissen"] = wert.Split('-')[0] == "1", ["bremse"] = wert.Split('-')[1] }; else if (feld == "wissen") d[feld] = wert == "1"; else if (feld.Contains('.')) Setzen(feld, wert); else d[feld] = double.Parse(wert);
    }
    var aus = new JsonObject { ["fall"] = args[0], ["takt"] = takt, ["ende"] = args[3], ["tief"] = tief, ["seed"] = seed, ["variante"] = name };
    try
    {
        var uhr = System.Diagnostics.Stopwatch.StartNew();
        var r = JsonSerializer.SerializeToNode((papiere.Length > 1, d.Remove("auto")) switch
        {
            (true, true) => await spiel.KorbAutomatikAsync("probe", d), (true, false) => await spiel.KorbTrainingAsync("probe", d),
            (false, true) => await spiel.TrainingAutomatikAsync("probe", d), _ => await spiel.TrainingAsync("probe", d),
        }, JsonSerializerOptions.Web)!;
        if (r["training"] is { } innen) r = innen;
        aus["sek"] = Math.Round(uhr.Elapsed.TotalSeconds, 1);
        double Z(string a, string b) => (double)r[a]![b]!;
        (aus["lern"], aus["pruef"], aus["halten"], aus["rueck"]) = (Z("lern", "ertrag"), Z("pruefung", "ertrag"), Z("pruefung", "haltenErtrag"), Z("pruefung", "rueckschlag"));
        // Der Zufallshändler mit derselben Marktzeit, den das Training selbst rechnet (nur beim einzelnen Papier).
        if (r["zufall"]?["mittelErtrag"] is { } zu) (aus["zufall"], aus["pWert"]) = ((double)zu, (double)r["zufall"]!["pWert"]!);
        // Wie lange gesucht wurde: Runden, ab welcher das Halten geschlagen war (-1 nie) und wie viele Einstellungen antraten.
        var suche = r.ToJsonString();
        double Aus(string muster) => System.Text.RegularExpressions.Regex.Match(suche, muster) is { Success: true } t ? double.Parse(t.Groups[1].Value) : -1;
        (aus["runden"], aus["plusAb"]) = (Aus("\"plus\":\\{[^}]*\"runden\":(\\d+)"), suche.Contains("\"plus\":{\"erreicht\":true") ? Aus("\"plus\":\\{[^}]*\"ab\":(\\d+)") : -1);
        if (Environment.GetEnvironmentVariable("ZEIGEN") == "1") Console.Error.WriteLine(suche);
        await Gegner(aus, (double)r["grenze"]!, (double)r["bis"]!);
    }
    catch (Exception e) { aus["fehler"] = e.Message[..Math.Min(160, e.Message.Length)]; }
    Console.WriteLine(aus.ToJsonString());
}

// Zwei einfache Gegner über denselben Prüfteil, das Geld gleich auf die Papiere verteilt:
// Halten (für den Rückschlag) und die 200-Tage-Regel – im Markt, solange der Kurs über seinem Schnitt liegt.
async Task Gegner(JsonObject aus, double von, double bis)
{
    double regel = 0;
    double geld = 10000.0 / papiere.Length, gebuehr = 5;
    var reihen = new List<List<(long Tag, double H, double R)>>();
    foreach (var p in papiere)
    {
        var (k, _) = await BoersenKurse.VerlaufAsync(p, von - 330 * 86400, bis + 86400, "1d");
        double bar = geld, stueck = 0, halt = 0;
        var reihe = new List<(long, double, double)>();
        for (var i = 200; i < k.Count; i++)
        {
            if (k[i].Ts > bis + 1) break;
            if (k[i].Ts < von) continue;
            var kurs = k[i].Close;
            if (halt == 0) halt = (geld - gebuehr) / kurs;
            double schnitt = 0;
            for (var j = i - 199; j <= i; j++) schnitt += k[j].Close / 200;
            if (kurs > schnitt && stueck == 0) (stueck, bar) = ((bar - gebuehr) / kurs, 0);
            else if (kurs < schnitt && stueck > 0) (bar, stueck) = (stueck * kurs - gebuehr, 0);
            reihe.Add(((long)(k[i].Ts / 86400), halt * kurs, bar + stueck * kurs));
        }
        if (reihe.Count == 0) return;
        reihen.Add(reihe);
        regel += reihe[^1].Item3;
    }
    double Rueckschlag(Func<(long Tag, double H, double R), double> was)
    {
        double spitze = 10000, tiefster = 0;
        var stand = new double[reihen.Count];
        Array.Fill(stand, geld);
        foreach (var tag in reihen.SelectMany((r, n) => r.Select(x => (x.Tag, n, W: was(x)))).GroupBy(x => x.Tag).OrderBy(x => x.Key))
        {
            foreach (var x in tag) stand[x.n] = x.W;
            var summe = stand.Sum();
            spitze = Math.Max(spitze, summe);
            tiefster = Math.Max(tiefster, (spitze - summe) / spitze * 100);
        }
        return tiefster;
    }
    (aus["regel200"], aus["regel200Rueck"], aus["haltenRueck"]) = ((regel / 10000 - 1) * 100, Rueckschlag(x => x.R), Rueckschlag(x => x.H));
}
