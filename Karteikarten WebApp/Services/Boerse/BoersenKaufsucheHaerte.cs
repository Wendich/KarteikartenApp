using System.Text.Json;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Der Härtetest läuft mit (Wunsch vom 29.12.2026, vorher eine feste Zahl aus einer einmaligen Messung an fremden Aktien): Für jeden Wert des Nutzers wird die Uhr zwanzigmal
/// zurückgestellt, nur mit den Kursen bis dahin gesucht, mit denselben Regeln wie auf der Seite, und dann mit den zwei Monaten danach verglichen. Einmal am Tag neu.
/// </summary>
public sealed partial class BoersenKaufsuche
{
    /// <summary>So oft wird die Uhr zurückgestellt: zuerst um zwei Monate, dann jeweils einen weiter (seit 01.01.2027, vorher zehnmal zwei). Für alle gibt es 4-Stunden-Kurse. Zwei Nachbarn teilen sich
    /// einen Monat „danach“, die Unsicherheit zählt sie deshalb zusammen als einen.</summary>
    private const int HaertePunkte = 20;
    private const double HaerteSchritt = 30.5;
    /// <summary>So viele Tage liegt der Zeitpunkt zurück, an dem gesucht wurde.</summary>
    private static double HaerteTage(int t) => Math.Floor(SuchMarkt.PruefTage + t * HaerteSchritt);
    /// <summary>Satzpaare je Profil und Zeitpunkt. Die richtige Suche probiert mehr.</summary>
    internal const int HaerteVersuche = 250_000;
    private const int HaerteFaeden = 24, HaerteWuerfe = 20;
    private const double HaerteAlter = 20 * 3600;

    /// <summary>Alles in Prozentpunkten gegen Halten. T = Nummer des Zeitpunkts, 0 = vor zwei Monaten, „danach“ sind dort also genau die letzten zwei Monate</summary>
    public sealed record HaertePunkt(int T, double Gelernt, double Zuletzt, double Danach, double Zufall);
    public sealed class HaerteWert
    {
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        public long Ts { get; set; }
        public int Fassung { get; set; }
        public List<HaertePunkt> Punkte { get; set; } = [];
    }
    private sealed class HaerteStand
    {
        public Dictionary<string, HaerteWert> Werte = [];
        /// <summary>Kein Kurs oder zu kurze Geschichte: erst nach dieser Zeit wieder versuchen</summary>
        public readonly Dictionary<string, double> Warten = [];
        public (string Symbol, string Name)[] Gezeigt = [];
        /// <summary>So viele davon, die ersten, stehen gerade im Vergleich.</summary>
        public int Gewaehlt;
    }

    private string HaerteDatei(string nutzer) => Path.ChangeExtension(Datei(nutzer), ".haerte.json");

    private async Task HaerteSchleifeAsync(CancellationToken ende)
    {
        await Task.Yield();
        while (!ende.IsCancellationRequested)
        {
            var gerechnet = false;
            foreach (var k in _konten.Values)
            {
                try { gerechnet |= await HaerteAsync(k, ende); }
                catch (OperationCanceledException) when (ende.IsCancellationRequested) { return; }
                catch (Exception ex) { logger.LogError(ex, "Kaufsatz-Suche: Härtetest fehlgeschlagen"); }
            }
            try { await Task.Delay(gerechnet ? 50 : 5000, ende); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Rechnet den nächsten fälligen Wert. false, wenn alle frisch sind.</summary>
    private async Task<bool> HaerteAsync(Konto k, CancellationToken ende)
    {
        if (k.HaerteFuer is not { } fuer) return false;
        var h = k.Haerte ??= HaerteLaden(k.A.Nutzer);
        var jetzt = BoersenKurse.Jetzt();
        if (h.Gewaehlt != fuer.Gewaehlt || !h.Gezeigt.SequenceEqual(fuer.Werte)) { (h.Gezeigt, h.Gewaehlt) = (fuer.Werte, fuer.Gewaehlt); HaerteZeigen(k, h, "", 0); }
        // Wer noch keinen hat, geht vor, die gewählten Aktien stehen in der Liste vorn.
        var dran = k.Pausiert ? default : fuer.Werte.Where(x => h.Warten.GetValueOrDefault(x.Symbol) <= jetzt && (h.Werte.GetValueOrDefault(x.Symbol) is not { } w || w.Fassung != Fassung || jetzt - w.Ts > HaerteAlter))
            .OrderBy(x => h.Werte.ContainsKey(x.Symbol)).FirstOrDefault();
        if (dran.Symbol is null) return false;
        HaerteZeigen(k, h, dran.Name, 0);
        try
        {
            var punkte = await HaerteRechnenAsync(dran.Symbol, jetzt, fuer.Gebuehr, a => HaerteZeigen(k, h, dran.Name, a), () => k.Pausiert || ende.IsCancellationRequested);
            if (punkte is null) return false;      // angehalten: später von vorn
            if (punkte.Count == 0) h.Warten[dran.Symbol] = jetzt + 6 * 3600;
            else h.Werte[dran.Symbol] = new HaerteWert { Symbol = dran.Symbol, Name = dran.Name, Ts = (long)jetzt, Fassung = Fassung, Punkte = punkte };
            foreach (var weg in h.Werte.Values.Where(x => jetzt - x.Ts > 14 * Tag).ToArray()) h.Werte.Remove(weg.Symbol);
            HaerteSpeichern(k.A.Nutzer, h);
        }
        catch (ArgumentException) { h.Warten[dran.Symbol] = jetzt + 6 * 3600; }
        catch (Exception ex) when (ex is KursdienstPause or HttpRequestException or InvalidOperationException or JsonException || ex is TaskCanceledException && !ende.IsCancellationRequested) { h.Warten[dran.Symbol] = jetzt + 300; }
        finally { HaerteZeigen(k, h, "", 0); }
        return true;
    }

    /// <summary>null, wenn abgebrochen wurde; leer, wenn die Kurse nicht reichen.</summary>
    private static async Task<List<HaertePunkt>?> HaerteRechnenAsync(string symbol, double jetzt, Func<double, double> gebuehr, Action<double> stand, Func<bool> abbruch, int versuche = HaerteVersuche)
    {
        double bis = Math.Floor(jetzt / 3600) * 3600 + 7200, heute = Math.Floor(jetzt / Tag) * Tag;
        var tage = (await BoersenKurse.VerlaufAsync(symbol, heute - (SuchMarkt.LernTage + HaertePunkte * 31 + SuchMarkt.PruefTage + SuchMarkt.Vorlauf) * Tag, bis, "1d")).Kerzen;
        List<Kerze> stunden = [];
        try { stunden = (await BoersenKurse.VerlaufAsync(symbol, heute - 725 * Tag, bis, "60m")).Kerzen; }
        catch (ArgumentException) { /* Fonds ohne Stundenkurse */ }
        return await Task.Run(() => HaerteRechnen(tage, stunden, heute, gebuehr, stand, abbruch, versuche));
    }

    internal static List<HaertePunkt>? HaerteRechnen(IReadOnlyList<Kerze> tage, IReadOnlyList<Kerze> stunden, double heute, Func<double, double> gebuehr, Action<double> stand, Func<bool> abbruch, int versuche)
    {
        // Alle Kurse, nur für die Zeit danach. Jeder Satz sieht darin trotzdem nur Kurse bis zur jeweiligen Kerze.
        var voll = new SuchMarkt(tage, stunden);
        // Geschnitten wird um Mitternacht (Weltzeit): Dort beginnt auch jede 4-Stunden-Kerze, keine reicht über den Schnitt.
        var maerkte = Enumerable.Range(0, HaertePunkte).AsParallel().AsOrdered().Select(t =>
        {
            var schnitt = heute - HaerteTage(t) * Tag;
            var m = new SuchMarkt([.. tage.Where(k => k.Ts < schnitt)], [.. stunden.Where(k => k.Ts < schnitt)], aehnlich: true);
            var f = (Von: Array.FindLastIndex(voll.K, k => k.Ts < schnitt), Bis: Array.FindLastIndex(voll.K, k => k.Ts < schnitt + SuchMarkt.PruefTage * Tag));
            return (T: t, M: m, F: f);
        }).Where(x => x.M.Fenster.Length >= MindestFenster && x.F.Bis - x.F.Von >= 20).ToArray();
        if (maerkte.Length == 0) return [];
        var auf = maerkte.SelectMany(x => Enumerable.Range(0, SuchProfil.Liste.Length).Select(p => (x.T, x.M, x.F, P: p))).ToArray();
        var erg = new (double Wert, double Gelernt, double Zuletzt, double Danach, double Zufall)?[auf.Length];
        var fertig = 0;
        var halt = false;
        // Ein Paket so gerechnet wie auf der Seite: gelernt, letzte zwei Monate, danach, immer gegen „gleich viel Geld gehalten“ aus der Lernzeit
        Parallel.For(0, auf.Length, new ParallelOptions { MaxDegreeOfParallelism = HaerteFaeden }, i =>
        {
            var (_, m, f, nr) = auf[i];
            var (p, st, zufall) = (SuchProfil.Liste[nr], new ProfilStand(), new Random());
            SuchMarkt.Plan? platz = null;
            double? Danach(SuchPaket s, double imMarkt)
            {
                var (e, h, _) = voll.Spielen(voll.Planen(s), f, Startgeld, gebuehr, new int[2 * SuchMarkt.Plaetze]);
                return (e - imMarkt * h) * 100;
            }
            for (var n = 0; n < versuche && !st.Fertig(p); n++)
            {
                if (n % 2000 == 0 && (halt || abbruch())) { halt = true; return; }
                Probieren(st, m, p, gebuehr, zufall, ref platz);
            }
            // Zum Vergleich gewürfelte Pakete, die nur oft genug kaufen: im Schnitt, ein einzelnes schwankt zu sehr
            var (wuerfe, summe) = (0, 0.0);
            for (var n = 0; n < 4000 && wuerfe < HaerteWuerfe; n++)
                if (p.Wuerfeln(zufall) is var s && Bewerten(m, p, s, gebuehr, ref platz, out _, out var anteil) is not null) { summe += Danach(s, anteil)!.Value; wuerfe++; }
            var wurf = wuerfe > 0 ? summe / wuerfe : double.NaN;
            if (st.Gezeigt is { } g && Bewerten(m, p, g, gebuehr, ref platz, out var fair, out var im) is not null)
            {
                var (e, h, _) = m.Spielen(platz!, m.Pruefung, Startgeld, gebuehr, new int[2 * SuchMarkt.Plaetze]);
                var zuletzt = (e - im * h) * 100;
                erg[i] = (Math.Min(fair, zuletzt), fair, zuletzt, Danach(g, im)!.Value, wurf);
            }
            stand(Interlocked.Increment(ref fertig) / (double)auf.Length);
        });
        if (halt) return null;
        // Je Zeitpunkt zählt das Paket, das die Seite damals groß gezeigt hätte.
        return [.. auf.Select((x, i) => (x.T, E: erg[i])).Where(x => x.E is not null).GroupBy(x => x.T, x => x.E!.Value).Where(g => g.Any(x => !double.IsNaN(x.Zufall))).Select(g =>
            g.MaxBy(x => x.Wert) is var b ? new HaertePunkt(g.Key, b.Gelernt, b.Zuletzt, b.Danach, g.Where(x => !double.IsNaN(x.Zufall)).Average(x => x.Zufall)) : null!)];
    }

    private static void HaerteZeigen(Konto k, HaerteStand h, string laeuft, double anteil)
    {
        HaerteWert[] Da(IEnumerable<(string Symbol, string Name)> l) => [.. l.Select(x => h.Werte.GetValueOrDefault(x.Symbol)).OfType<HaerteWert>().Where(x => x.Fassung == Fassung)];
        var (alle, wahl) = (Da(h.Gezeigt), Da(h.Gezeigt.Take(h.Gewaehlt)));
        k.HaerteBild = new
        {
            laeuft, anteil, versuche = HaerteVersuche, punkte = HaertePunkte, verlauf = HaerteVerlauf(wahl), ts = alle.Length > 0 ? alle.Max(x => x.Ts) : 0,
            werte = alle.Length, soll = h.Gezeigt.Length, pruefungen = alle.Sum(x => x.Punkte.Count), zahlen = HaerteZahlen(alle),
            // Die Aktien im Vergleich für sich: Zusammen mit Krypto passen die Zahlen nicht zur Tabelle darunter.
            wahl = new { werte = wahl.Length, soll = h.Gewaehlt, pruefungen = wahl.Sum(x => x.Punkte.Count), zahlen = HaerteZahlen(wahl) },
            aktien = alle.Select(w => new { symbol = w.Symbol, name = w.Name, ts = w.Ts, punkte = w.Punkte.Count, letzte = w.Punkte.FirstOrDefault(x => x.T == 0)?.Danach, besser = w.Punkte.Count(x => x.Danach > 0), vorher = w.Punkte.Average(Vorher), danach = w.Punkte.Average(x => x.Danach), zufall = w.Punkte.Average(x => x.Zufall) }).ToArray(),
        };
    }
    /// <summary>Die große Zahl der Seite, wie sie damals dagestanden hätte</summary>
    private static double Vorher(HaertePunkt p) => Math.Min(p.Gelernt, p.Zuletzt);

    /// <summary>Je Zeitpunkt der Schnitt der Aktien, der älteste zuerst. Der letzte Eintrag ist die Suche von vor zwei Monaten.</summary>
    private static object[] HaerteVerlauf(HaerteWert[] werte) => [.. werte.SelectMany(w => w.Punkte.Select(p => (P: p, Von: Math.Floor(w.Ts / Tag) * Tag - HaerteTage(p.T) * Tag))).GroupBy(x => x.P.T).OrderByDescending(g => g.Key)
        .Select(g => new { t = g.Key, von = g.Max(x => x.Von), bis = g.Max(x => x.Von) + SuchMarkt.PruefTage * Tag, aktien = g.Count(), vorher = g.Average(x => Vorher(x.P)), danach = g.Average(x => x.P.Danach), zufall = g.Average(x => x.P.Zufall) })];

    private static object? HaerteZahlen(HaerteWert[] werte)
    {
        var alle = werte.SelectMany(w => w.Punkte.Select(p => (w.Symbol, P: p))).ToArray();
        if (alle.Length == 0) return null;
        // Aktien fallen gern gemeinsam: Die Unsicherheit kommt aus den Zeitpunkten oder den Aktien, je nachdem, was mehr schwankt.
        double Unsicher(Func<HaertePunkt, double> f)
        {
            double Aus(IEnumerable<double> l) { var a = l.ToArray(); if (a.Length < 3) return 0; var m = a.Average(); return Math.Sqrt(a.Sum(x => (x - m) * (x - m)) / (a.Length - 1) / a.Length); }
            return 2 * Math.Max(Aus(alle.GroupBy(x => x.P.T / 2).Select(g => g.Average(x => f(x.P)))), Aus(alle.GroupBy(x => x.Symbol).Select(g => g.Average(x => f(x.P)))));
        }
        return new
        {
            vorher = alle.Average(x => Vorher(x.P)), danach = alle.Average(x => x.P.Danach), zufall = alle.Average(x => x.P.Zufall),
            unsicher = Unsicher(x => x.Danach), mehr = Unsicher(x => x.Danach - x.Zufall), besser = alle.Count(x => x.P.Danach > 0),
        };
    }

    private HaerteStand HaerteLaden(string nutzer)
    {
        try
        {
            if (File.Exists(HaerteDatei(nutzer)) && JsonSerializer.Deserialize<List<HaerteWert>>(File.ReadAllBytes(HaerteDatei(nutzer))) is { } l)
                return new HaerteStand { Werte = l.Where(x => x.Punkte.Count > 0).DistinctBy(x => x.Symbol).ToDictionary(x => x.Symbol) };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { logger.LogWarning(ex, "Kaufsatz-Suche: Härtetest nicht lesbar, er wird neu gerechnet"); }
        return new HaerteStand();
    }
    private void HaerteSpeichern(string nutzer, HaerteStand h)
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            var datei = HaerteDatei(nutzer);
            File.WriteAllBytes(datei + ".neu", JsonSerializer.SerializeToUtf8Bytes(h.Werte.Values.ToArray()));
            File.Move(datei + ".neu", datei, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Kaufsatz-Suche: Härtetest nicht gespeichert"); }
    }
}
