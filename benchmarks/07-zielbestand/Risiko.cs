using System.Text.Json;
using Karteikarten_WebApp.Services.Boerse;

/// Eicht BoersenRisiko.Faktor: Wie oft reißt ein Jahr die vorgegebene Einbruchsgrenze?
/// Geeicht auf Startpunkten bis Ende 2016, geprüft auf 2017 bis 2025. Nutzt die Kurse aus kurse/.
static class RisikoEichung
{
    public static void Laufen()
    {
        var alle = Directory.GetFiles("kurse", "*_1d.json").Where(f => !Path.GetFileName(f).StartsWith('_'))
            .Select(f => (Name: Path.GetFileName(f), K: JsonSerializer.Deserialize<Ablage>(File.ReadAllText(f))!.K.Where(k => k.Close > 0).ToList()))
            .Where(x => x.K.Count > 600).Select(x => (x.Name, x.K, S: BoersenRisiko.Schwankung(x.K))).ToArray();
        var starts = Enumerable.Range(0, 38).Select(h => new DateTimeOffset(2007, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(6 * h)).ToArray();
        foreach (var krypto in new[] { false, true })
            foreach (var faktor in new[] { 1.5, 2.0, 2.5, 3.0 })
                foreach (var d in new[] { 10.0, 20.0, 30.0 })
                {
                    string Teil(bool alt)
                    {
                        var l = (from p in alle where p.Name.Contains("-USD") == krypto
                                 from st in starts where st.Year < 2017 == alt
                                 let von = p.K.FindIndex(k => k.Ts >= st.ToUnixTimeSeconds())
                                 let bis = p.K.FindIndex(k => k.Ts >= st.AddYears(1).ToUnixTimeSeconds())
                                 where von >= BoersenRisiko.Vorlauf && bis > von && p.K[von].Ts < st.AddDays(15).ToUnixTimeSeconds()
                                 select (R: BoersenRisiko.Spielen(p.K, p.S, von, bis, 10000, d, _ => 5, null, faktor),
                                         H: BoersenRisiko.Spielen(p.K, p.S, von, bis, 10000, d, _ => 5, 1))).ToArray();
                        if (l.Length == 0) return "–";
                        var dd = l.Select(x => x.R.Einbruch).Order().ToArray();
                        return $"n={l.Length,4} gerissen {100.0 * dd.Count(x => x > d) / dd.Length,5:0.0} %  90%-Wert {dd[(int)(dd.Length * .9)],5:0.0}  schlimmster {dd[^1],5:0.0}  investiert {l.Average(x => x.R.Investiert),3:0} %  Handel {l.Average(x => x.R.Handel),4:0.0}  Ertrag {l.Average(x => x.R.Ertrag),5:0.0} (halten {l.Average(x => x.H.Ertrag),5:0.0}, Einbruch {l.Average(x => x.H.Einbruch),4:0.0})";
                    }
                    Console.WriteLine($"{(krypto ? "Krypto" : "DAX"),-7}Faktor {faktor:0.0} Grenze {d} %\n   Eichung bis 2016: {Teil(true)}\n   Prüfung ab 2017:  {Teil(false)}");
                }
    }
}
