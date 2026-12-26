using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Tiefentraining (früher Schnelltrainer 2, dann Faster): Kurse holen, Brokerkosten einsetzen, rechnen lassen, Urteil schreiben.
// Die Regeln und ihre Begründung stehen in BoersenTrainer2.cs, die Oberfläche in trainer2.js.
public sealed partial class BoersenSpiel
{
    /// <summary>Halbe Spanne zwischen Kauf- und Verkaufskurs je Order – vorsichtig angenommen; im DAX auf Xetra sind es eher 0,025 %.</summary>
    private const double Trainer2Spanne = .0005;
    private const int Trainer2Proben = 400;
    /// <summary>Zwei Suchen dürfen gleichzeitig laufen; sie teilen sich die Threads aus <see cref="BoersenTiefKerne"/>.</summary>
    private static readonly SemaphoreSlim Trainer2Sperre = new(2, 2);

    /// <summary>Eigener Fortschritt je Lauf, damit sich zwei Läufe und das Kauftraining nicht den Balken überschreiben.</summary>
    internal static string TiefSchluessel(string nutzer, string? lauf) =>
        nutzer + "|tief|" + (lauf is { Length: > 0 and <= 16 } && lauf.All(char.IsAsciiLetterOrDigit) ? lauf : "");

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
        var jahre = Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2;
        if (jahre is < .5 or > 5) throw new BoersenFehler("Der Zeitraum muss zwischen einem halben Jahr und 5 Jahren liegen");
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

        var balken = TiefSchluessel(nutzer, Text(d, "lauf"));
        BoersenFortschritt.Starten(balken, 1, "Tiefentraining", "Kurse holen");
        try { return await TiefRechnenAsync(s, sym, topf, einbruch, auto, takt, jahre, takte, broker, balken); }
        finally { BoersenFortschritt.Fertig(balken); }
    }

    private static async Task<object> TiefRechnenAsync(BoersenStand s, string sym, double topf, double einbruch, bool auto, double takt,
        double jahre, double[] takte, string broker, string balken)
    {
        // Der Kursdienst gibt Stundenkerzen gut 700 Tage zurück, Viertelstundenkerzen nur 55, Tageskerzen
        // beliebig weit. Über zwei Jahre laufen deshalb ALLE Takte auf Tageskerzen, unter einer Stunde alle
        // auf Viertelstundenkerzen – sonst wären sie nicht vergleichbar.
        var tageweise = jahre > 2;
        var fein = !tageweise && takte[0] < 1;
        var morgen = Math.Floor(BoersenKurse.Jetzt() / 86400) * 86400 + 86400;
        async Task<(List<Kerze> K, BoersenMeta M)> Holen(double tageZurueck, string kerze)
        {
            try
            {
                var (roh, m) = await BoersenKurse.VerlaufAsync(sym, morgen - tageZurueck * 86400, morgen, kerze, ttl: 3600);
                // Die jüngste Kerze kann noch laufen – ihr Schluss steht erst später fest.
                return (roh.Where(x => x.Close > 0 && x.Open > 0).SkipLast(1).ToList(), m);
            }
            catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        }
        static double JeTag(List<Kerze> x) => x.Count / (double)Math.Max(1, x.Select(y => (long)(y.Ts / 86400)).Distinct().Count());

        var (k, meta) = await Holen(fein ? 55 : 700, fein ? "15m" : "60m");
        if (k.Count < 100) throw new BoersenFehler("Für dieses Wertpapier gibt es zu wenige Kurse zum Trainieren");
        var stundenTag = JeTag(k) / (fein ? 4 : 1);
        var jeStunde = fein ? 4.0 : tageweise ? 1 / stundenTag : 1;
        var rueckblicke = fein ? BoersenTrainer2.RueckFein : tageweise ? BoersenTrainer2.RueckTag : BoersenTrainer2.RueckStunde;
        string? hinweis = null;
        if (tageweise)
        {
            (k, meta) = await Holen(jahre * 365.25 + 330, "1d");
            var tag = Math.Ceiling(stundenTag * 4) / 4;
            if (takte[^1] <= tag || (!auto && takt < tag))
                throw new BoersenFehler($"Über zwei Jahre zurück gibt es nur Tageskurse. {(auto ? "Der größte Takt muss dann länger sein als" : "Der kürzeste mögliche Takt sind dann")} {Fmt(tag)} Stunden, ein Börsentag dieses Papiers");
            if (takte[0] < tag)
            {
                takte = BoersenTrainer2.Leiter(takte.Length, tag, takte[^1]);
                hinweis = $"Für diesen Zeitraum gibt es nur Tageskurse. Die Takte beginnen deshalb bei {Fmt(tag)} Stunden, einem Börsentag dieses Papiers.";
            }
        }
        // Nur der gewählte Zeitraum, davor genau der Vorlauf für den längsten Rückblick
        var wunsch = morgen - jahre * 365.25 * 86400;
        var ab = fein ? 0 : k.FindIndex(x => x.Ts >= wunsch) - rueckblicke[^1] - 1;
        if (ab > 0) k = k.Skip(ab).ToList();
        if (k.Count < rueckblicke[^1] + 200) throw new BoersenFehler("Für dieses Wertpapier gibt es in diesem Zeitraum zu wenige Kurse zum Trainieren");
        var echt = (k[^1].Ts - k[rueckblicke[^1] + 1].Ts) / 86400;
        if (echt < jahre * 365.25 - 21)
            hinweis = (hinweis is null ? "" : hinweis + " ") + (fein
                ? $"Mit Takten unter einer Stunde gibt es nur 55 Tage Kurse. Gerechnet wurde deshalb über {Fmt(echt, 0)} Tage."
                : $"So weit reichen die Kurse nicht: Nach dem Vorlauf für die Rückblicke bleiben {Fmt(echt, 0)} Tage. Mit diesen wurde gerechnet.");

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

        var kerzenJahr = k.Count / ((k[^1].Ts - k[0].Ts) / 31_557_600);
        BoersenFortschritt.Schritt(balken, "Warten, bis eines der zwei laufenden Trainings fertig ist");
        await Trainer2Sperre.WaitAsync();
        BoersenTrainer2.Ergebnis r;
        try
        {
            BoersenFortschritt.Starten(balken, takte.Length + Trainer2Proben, "Tiefentraining", "Einstellungen vergleichen");
            var planer = BoersenTiefKerne.Planer;
            r = await Task.Factory.StartNew(() => BoersenTrainer2.Suchen([.. k.Select(x => x.Open)], [.. k.Select(x => x.Close)], takte, rueckblicke, jeStunde,
                kerzenJahr, JeTag(k), topf, einbruch / 100, kosten, Trainer2Proben,
                planer.Faeden, was => BoersenFortschritt.Schritt(balken, was), planer), CancellationToken.None, TaskCreationOptions.None, planer);
        }
        finally { Trainer2Sperre.Release(); }

        // Vor der ersten Messung festgelegt: Beides muss stimmen, sonst gilt es als Zufall.
        var bestanden = r.Glueck <= .05 && r.Pruefen.Ertrag > r.GleichErtrag && r.Pruefen.Handel > 0;
        var rueck = tageweise ? rueckblicke[r.E.Rueck] : rueckblicke[r.E.Rueck] / jeStunde;
        object L(BoersenTrainer2.Lauf l) => new { ertrag = l.Ertrag, einbruch = l.Einbruch, handel = l.Handel, gebuehren = l.Gebuehren, investiert = l.Investiert };

        // Die Kursbilder der besten Einstellung: das von jetzt und die mit den besten und schlechtesten Noten.
        // Bilder mit weniger als zehn Kerzen sagen nichts und bleiben in der Liste weg.
        object B(BoersenTrainer2.BildNote b) => new
        {
            text = string.Join(", ", BoersenTrainer2.Zerlegen(b.Bild).Select((x, i) => BoersenTrainer2.Antworten[i][x])),
            note = b.Note, kerzen = b.Kerzen, danach = b.Danach,
            rat = b.Note > r.E.Schwelle ? "kaufen" : b.Note < -r.E.Schwelle ? "verkaufen" : "abwarten",
        };
        var haeufig = r.Tabelle.Where(b => b.Kerzen >= 10).OrderByDescending(b => b.Note).ToArray();

        // Was ein Takt an Bewegung hergibt und was einmal Kaufen und Verkaufen davon wegnimmt
        var sigma = Math.Sqrt(k.Zip(k.Skip(1), (a, b) => Math.Pow(Math.Clamp(Math.Log(b.Close / a.Close), -.2, .2), 2)).Average()) * Math.Sqrt(jeStunde);
        var order = topf * Math.Clamp(einbruch / 100 / (BoersenRisiko.Faktor * sigma * Math.Sqrt(kerzenJahr / jeStunde)), 0, 1);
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
            symbol = sym, name = meta.Name, waehrung = s.Settings.Currency, topf, einbruch, auto, fein, tageweise, jahre, hinweis, broker, fremd, bestanden,
            vergleiche = r.Vergleiche, proben = r.Proben, glueck = r.Glueck * 100, zeitpunkte = r.Zeitpunkte * 100,
            takt = r.E.Takt, stundenTag, rueck, vorsicht = BoersenTrainer2.Vorsichten[r.E.Vorsicht],
            bilder = BoersenTrainer2.Bilder, gesehen = r.Tabelle.Count(b => b.Kerzen > 0), jetzt = B(r.Tabelle[r.Jetzt]),
            beste = haeufig.Where(b => b.Note > 0).Take(4).Select(B), schlechteste = haeufig.Reverse().Where(b => b.Note < 0).Take(4).Select(B),
            schwelle = r.E.Schwelle, stopp = r.E.Stopp * 100, order,
            von = k[r.Von].Ts, grenze = k[r.Grenze].Ts, bis = k[r.Bis - 1].Ts,
            lernen = L(r.Lernen), pruefen = L(r.Pruefen),
            halten = new { ertrag = r.HaltenErtrag, einbruch = r.HaltenEinbruch }, gleich = r.GleichErtrag,
            takte = kostenTafel,
        };
    }
}
