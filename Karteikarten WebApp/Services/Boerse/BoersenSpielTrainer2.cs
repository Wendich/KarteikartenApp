using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// „Faster“ (früher Schnelltrainer 2): Kurse holen, Brokerkosten einsetzen, rechnen lassen, Urteil schreiben.
// Die Regeln und ihre Begründung stehen in BoersenTrainer2.cs, die Oberfläche in trainer2.js.
public sealed partial class BoersenSpiel
{
    /// <summary>Halbe Spanne zwischen Kauf- und Verkaufskurs je Order – vorsichtig angenommen; im DAX auf Xetra sind es eher 0,025 %.</summary>
    private const double Trainer2Spanne = .0005;
    private const int Trainer2Proben = 400;
    /// <summary>Immer nur eine Suche zugleich, damit die Website daneben flüssig bleibt.</summary>
    private static readonly SemaphoreSlim Trainer2Sperre = new(1, 1);

    public async Task<object> Trainer2Async(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var topf = Pflicht(d["topf"], "Topf");
        if (topf is < 100 or > 1e9) throw new BoersenFehler("Der Topf muss mindestens 100 betragen");
        var einbruch = Pflicht(d["einbruch"], "Verkraftbarer Einbruch");
        if (einbruch is < 3 or > 80) throw new BoersenFehler("Der verkraftbare Einbruch muss zwischen 3 und 80 Prozent liegen");
        var auto = Wahr(d, "auto") ?? true;
        var takt = auto ? 0 : Pflicht(d["takt"], "Takt");
        if (!auto && takt is < .25 or > 200) throw new BoersenFehler("Der Takt muss zwischen 0,25 und 200 Stunden liegen");
        // Auto-Modus: Anzahl der Takte und Spanne. Fehlen die Felder, gilt die Voreinstellung.
        double[] takte = [takt];
        if (auto)
        {
            var anzahl = Zahl(d["anzahl"], "Anzahl der Takte", pflicht: false) ?? BoersenTrainer2.MinTakte;
            var von = Zahl(d["von"], "Kleinster Takt", pflicht: false) ?? 1;
            var bis = Zahl(d["bis"], "Größter Takt", pflicht: false) ?? 72;
            if (anzahl is < BoersenTrainer2.MinTakte or > BoersenTrainer2.MaxTakte || anzahl != Math.Floor(anzahl))
                throw new BoersenFehler($"Die Anzahl der Takte muss eine ganze Zahl von {BoersenTrainer2.MinTakte} bis {BoersenTrainer2.MaxTakte} sein");
            if (von < .25 || bis > 72) throw new BoersenFehler("Die Takte müssen zwischen 0,25 Stunden (15 Minuten) und 72 Stunden liegen");
            takte = BoersenTrainer2.Leiter((int)anzahl, von, bis);
        }
        var broker = Text(d, "broker") is "t212" or "ibkr" ? Text(d, "broker")! : "spiel";

        BoersenFortschritt.Starten(nutzer, 1, "Faster", "Kurse holen");
        // Der Kursdienst gibt Stundenkerzen gut 700 Tage zurück, Viertelstundenkerzen nur 55.
        // Reicht die Spanne darunter, laufen ALLE Takte auf Viertelstundenkerzen – sonst wären sie nicht vergleichbar.
        var fein = takte[0] < 1;
        var morgen = Math.Floor(BoersenKurse.Jetzt() / 86400) * 86400 + 86400;
        List<Kerze> k;
        BoersenMeta meta;
        try { (k, meta) = await BoersenKurse.VerlaufAsync(sym, morgen - (fein ? 55 : 700) * 86400.0, morgen, fein ? "15m" : "60m", ttl: 3600); }
        catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        // Die jüngste Kerze kann noch laufen – ihr Schluss steht erst später fest.
        k = k.Where(x => x.Close > 0 && x.Open > 0).SkipLast(1).ToList();
        if (k.Count < 300) throw new BoersenFehler("Für dieses Wertpapier gibt es zu wenige Stundenkurse zum Trainieren");

        var krypto = meta.Type == "CRYPTOCURRENCY";
        if (krypto && broker != "spiel")
            throw new BoersenFehler("Die Kosten der beiden Broker sind hier nur für Aktien und ETFs hinterlegt – für Krypto bitte „Gebühren aus dem Spiel“ wählen");
        var fremd = !string.Equals(meta.Currency, s.Settings.Currency, StringComparison.OrdinalIgnoreCase);
        var e = s.Settings;
        var kosten = broker switch
        {
            "t212" => new BoersenTrainer2.Kosten(0, 0, Trainer2Spanne + (fremd ? .0015 : 0)),
            "ibkr" => new BoersenTrainer2.Kosten(.0005, 1.25, Trainer2Spanne + (fremd ? .0003 : 0)),
            _ => new BoersenTrainer2.Kosten(e.FeePct / 100, Math.Max(e.FeeMin, e.FeeFixed), Trainer2Spanne),
        };

        var jahre = (k[^1].Ts - k[0].Ts) / 31_557_600;
        var kerzenJahr = k.Count / jahre;
        var tage = k.Select(x => (long)(x.Ts / 86400)).Distinct().Count();
        var stundenTag = k.Count / (double)tage / (fein ? 4 : 1);

        BoersenFortschritt.Schritt(nutzer, "Warten, bis eine andere Rechnung fertig ist");
        await Trainer2Sperre.WaitAsync();
        BoersenTrainer2.Ergebnis r;
        try
        {
            BoersenFortschritt.Starten(nutzer, takte.Length + Trainer2Proben, "Faster", "Einstellungen vergleichen");
            r = await Task.Run(() => BoersenTrainer2.Suchen([.. k.Select(x => x.Open)], [.. k.Select(x => x.Close)], takte, fein,
                kerzenJahr, k.Count / (double)tage, topf, einbruch / 100, kosten, Trainer2Proben,
                Math.Clamp(Environment.ProcessorCount / 4, 1, 48), was => BoersenFortschritt.Schritt(nutzer, was)));
        }
        finally { Trainer2Sperre.Release(); }

        // Vor der ersten Messung festgelegt: Beides muss stimmen, sonst gilt es als Zufall.
        var bestanden = r.Glueck <= .05 && r.Pruefen.Ertrag > r.GleichErtrag && r.Pruefen.Handel > 0;
        var rueck = (fein ? BoersenTrainer2.RueckFein : BoersenTrainer2.RueckStunde)[r.E.Rueck] / (fein ? 4.0 : 1);
        object L(BoersenTrainer2.Lauf l) => new { ertrag = l.Ertrag, einbruch = l.Einbruch, handel = l.Handel, gebuehren = l.Gebuehren, investiert = l.Investiert };

        // Was ein Takt an Bewegung hergibt und was einmal Kaufen und Verkaufen davon wegnimmt
        var sigma = Math.Sqrt(k.Zip(k.Skip(1), (a, b) => Math.Pow(Math.Clamp(Math.Log(b.Close / a.Close), -.2, .2), 2)).Average()) * (fein ? 2 : 1);
        var order = topf * Math.Clamp(einbruch / 100 / (BoersenRisiko.Faktor * sigma * Math.Sqrt(kerzenJahr / (fein ? 4 : 1))), 0, 1);
        var hinHer = 200 * kosten.Fuer(order) / order;
        var kostenTafel = (auto && !fein ? takte.Prepend(.5).Prepend(.25) : takte).Select(t => new
        {
            takt = t, bewegung = 80 * sigma * Math.Sqrt(t), kosten = hinHer,
            punkte = r.Takte.FirstOrDefault(x => x.Takt == t)?.Punkte * 100,
            lernen = r.Takte.FirstOrDefault(x => x.Takt == t)?.Lernen.Ertrag,
            handel = r.Takte.FirstOrDefault(x => x.Takt == t)?.Lernen.Handel,
        }).ToArray();

        return new
        {
            symbol = sym, name = meta.Name, waehrung = s.Settings.Currency, topf, einbruch, auto, fein, broker, fremd, bestanden,
            vergleiche = r.Vergleiche, proben = r.Proben, glueck = r.Glueck * 100, zeitpunkte = r.Zeitpunkte * 100,
            takt = r.E.Takt, stundenTag, regel = BoersenTrainer2.Regeln[r.E.Regel], rueck,
            schwelle = r.E.Schwelle, stopp = r.E.Stopp * 100, order,
            von = k[r.Von].Ts, grenze = k[r.Grenze].Ts, bis = k[r.Bis - 1].Ts,
            lernen = L(r.Lernen), pruefen = L(r.Pruefen),
            halten = new { ertrag = r.HaltenErtrag, einbruch = r.HaltenEinbruch }, gleich = r.GleichErtrag,
            takte = kostenTafel,
        };
    }
}
