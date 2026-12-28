using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Der Vergleichswert unter allen Ergebnissen: Wie haben sich alle Kurse zusammen entwickelt, wenn man jeden vom Anfang der eingestellten Zeitspanne
/// bis zu ihrem Ende nur gehalten hätte? In jeden gleich viel Geld, ohne Gebühren. „Nur halten“ in den Tabellen zählt dagegen nur den Prüfteil.
/// Zuerst zählen die Kurse, die Marathon und Live schon abgelegt haben: Eine Bremse des Kursdienstes träfe auch die Agenten.
/// </summary>
public static partial class BoersenTendenz
{
    private const double Tag = 86400;
    /// <summary>Beginnt die Reihe später als so viele Tage nach dem Anfang, gab es das Papier noch nicht: Es zählt nicht mit.</summary>
    private const double Luft = 10;
    private const int Hoechstens = 3000;

    [GeneratedRegex(@"^[A-Za-z0-9.\-=^&]{1,24}$")] private static partial Regex Kuerzel();

    /// <summary>Fertige Werte je Papier und Zeitspanne; null = dafür gibt es keine Kurse.</summary>
    private static readonly ConcurrentDictionary<(string S, long Von, long Bis), (double Ts, double? Wert)> Fertig = new();
    private static readonly SemaphoreSlim Plaetze = new(4);
    private static readonly Lock Sperre = new();
    private static (double Ts, ILookup<string, (string Pfad, double Von, double Bis)>? Dateien) _ablage;

    /// <summary>Anfang und Ende auf ganze Tage, damit derselbe Lauf nicht bei jeder Abfrage neu gerechnet wird. Für die Stände von Marathon und Live.</summary>
    public static string Kurz(string symbol, double von, double bis) => $"{symbol}|{(long)(von / Tag)}|{(long)(bis / Tag)}";

    /// <param name="d">werte: Liste aus „Kürzel|erster Tag|letzter Tag“, die Tage seit 1970.</param>
    public static async Task<object> RechnenAsync(JsonObject d, string ordner, CancellationToken ende)
    {
        var heute = (long)(BoersenKurse.Jetzt() / Tag);
        var werte = (d["werte"] as JsonArray ?? []).Select(x => x?.GetValue<string>().Split('|')).OfType<string[]>()
            .Where(x => x.Length == 3 && Kuerzel().IsMatch(x[0]) && long.TryParse(x[1], out _) && long.TryParse(x[2], out _))
            .Select(x => (S: x[0], Von: long.Parse(x[1]), Bis: Math.Min(heute, long.Parse(x[2])))).Where(x => x.Von > 0 && x.Von < x.Bis)
            .DistinctBy(x => x.S).Take(Hoechstens).ToArray();
        // Nach 20 Sekunden geht der Zwischenstand hinaus. Was fertig ist, bleibt gemerkt, die Seite fragt dann noch einmal.
        var schluss = BoersenKurse.Jetzt() + 20;
        var gebremst = false;
        await Task.WhenAll(werte.Select(async w =>
        {
            if (Fertig.TryGetValue(w, out var da) && BoersenKurse.Jetzt() - da.Ts < (w.Bis >= heute ? 3600 : 6 * 3600)) return;
            await Plaetze.WaitAsync(ende);
            try
            {
                if (gebremst || BoersenKurse.Jetzt() > schluss) return;
                Fertig[w] = (BoersenKurse.Jetzt(), await WertAsync(w.S, w.Von * Tag, (w.Bis + 1) * Tag, ordner));
            }
            catch (KursdienstPause) { gebremst = true; }
            catch (ArgumentException) { Fertig[w] = (BoersenKurse.Jetzt(), null); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or IOException or TaskCanceledException) { /* beim nächsten Mal */ }
            finally { Plaetze.Release(); }
        }));
        if (Fertig.Count > 20000) Fertig.Clear();
        var gut = new List<double>(); int ohne = 0, offen = 0;
        foreach (var w in werte)
            if (!Fertig.TryGetValue(w, out var x)) offen++;
            else if (x.Wert is { } p) gut.Add(p);
            else ohne++;
        gut.Sort();
        return new
        {
            zahl = gut.Count, ohne, offen, schnitt = gut.Count > 0 ? gut.Average() : 0, gestiegen = gut.Count(x => x > 0),
            mitte = gut.Count > 0 ? (gut[(gut.Count - 1) / 2] + gut[gut.Count / 2]) / 2 : 0,
            von = werte.Length > 0 ? werte.Min(x => x.Von) * Tag : 0, vonSpaet = werte.Length > 0 ? werte.Max(x => x.Von) * Tag : 0, bis = werte.Length > 0 ? werte.Max(x => x.Bis) * Tag : 0,
        };
    }

    private static async Task<double?> WertAsync(string symbol, double von, double bis, string ordner)
    {
        foreach (var (pfad, _, _) in Dateien(ordner)[Name(symbol)].Where(x => x.Von <= von + Tag && x.Bis >= bis - 3 * Tag).OrderByDescending(x => x.Bis).Take(2))
        {
            try
            {
                using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(pfad));
                var r = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
                var zeiten = r.GetProperty("timestamp"); var kurse = r.GetProperty("indicators").GetProperty("quote")[0].GetProperty("close");
                var reihe = zeiten.EnumerateArray().Zip(kurse.EnumerateArray()).Where(x => x.Second.ValueKind == JsonValueKind.Number).Select(x => (Ts: x.First.GetDouble(), Kurs: x.Second.GetDouble()));
                if (Ertrag(reihe, von, bis) is { } p) return p;
            }
            catch (Exception ex) when (ex is JsonException or IOException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { /* dann vom Kursdienst */ }
        }
        var (kerzen, _) = await BoersenKurse.VerlaufAsync(symbol, von, bis, "1d");
        return Ertrag(kerzen.Select(x => (x.Ts, x.Close)), von, bis);
    }

    /// <summary>Wertsteigerung in Prozent vom ersten bis zum letzten Kurs der Spanne; null, wenn die Reihe zu spät beginnt oder zu früh endet.</summary>
    internal static double? Ertrag(IEnumerable<(double Ts, double Kurs)> reihe, double von, double bis)
    {
        var z = reihe.Where(x => x.Ts >= von && x.Ts <= bis && x.Kurs > 0).ToArray();
        return z.Length < 2 || z[0].Ts > von + Luft * Tag || z[^1].Ts < bis - Luft * Tag ? null : (z[^1].Kurs / z[0].Kurs - 1) * 100;
    }

    private static string Name(string s) => string.Concat(s.Select(z => char.IsLetterOrDigit(z) || z is '.' or '-' ? z : '_'));

    /// <summary>Die abgelegten Kurse, Name „Kürzel_Abstand_von_bis.json“ (BoersenKurse.VerlaufAsync). Alle fünf Minuten neu gelesen.</summary>
    private static ILookup<string, (string Pfad, double Von, double Bis)> Dateien(string ordner)
    {
        lock (Sperre)
        {
            if (_ablage.Dateien is { } da && BoersenKurse.Jetzt() - _ablage.Ts < 300) return da;
            var neu = (Directory.Exists(ordner) ? Directory.EnumerateFiles(ordner, "*.json") : []).Select(p => (Pfad: p, T: Path.GetFileNameWithoutExtension(p).Split('_')))
                .Where(x => x.T.Length >= 4 && double.TryParse(x.T[^2], out _) && double.TryParse(x.T[^1], out _))
                .ToLookup(x => string.Join('_', x.T[..^3]), x => (x.Pfad, double.Parse(x.T[^2]), double.Parse(x.T[^1])));
            _ablage = (BoersenKurse.Jetzt(), neu);
            return neu;
        }
    }
}
