using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// „So haben sich die Aktien entwickelt“ in „Auf Zeitspanne prüfen“ (entwicklung.js): jede übernommene Aktie vom ersten Tag der Zeitspanne bis zum
/// jetzigen Kurs, nur gehalten. Bis zwei Jahre zurück stundengenau, davor je Tag. Alle Prozente zählen ab dem ersten Tag, ohne Gebühren.
/// </summary>
public static partial class BoersenEntwicklung
{
    private const double Tag = 86400;
    private const int Hoechstens = 20, PunkteGesamt = 40000;

    [GeneratedRegex(@"^[A-Za-z0-9.\-=^&]{1,24}$")] private static partial Regex Kuerzel();

    /// <summary>Kurse der letzten Abfragen; der Speicher von BoersenKurse leert sich bei 60 Reihen ganz.</summary>
    private static readonly ConcurrentDictionary<(string S, long Von), (double Ts, Reihe R)> Fertig = new();
    private static readonly SemaphoreSlim Plaetze = new(4);

    internal sealed record Reihe((double Ts, double Kurs)[] Kurse, bool Fein, string Waehrung);

    /// <param name="d">symbole, von und bis (Sekunden, das Ende der Prüfung)</param>
    public static async Task<object> RechnenAsync(JsonObject d, CancellationToken ende)
    {
        var jetzt = BoersenKurse.Jetzt();
        double Zahl(string f) => d[f] is JsonValue v && v.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : 0;
        var von = Math.Floor(Zahl("von") / Tag) * Tag;
        var bis = Math.Min(jetzt, Zahl("bis") is > 0 and var b ? b : jetzt);
        if (von < jetzt - 21 * 366 * Tag || von > jetzt - 2 * Tag) throw new BoersenFehler("Diese Zeitspanne geht nicht");
        var symbole = (d["symbole"] as JsonArray ?? []).Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").Where(x => Kuerzel().IsMatch(x)).Distinct().Take(Hoechstens).ToArray();
        if (symbole.Length == 0) throw new BoersenFehler("Keine Aktie gewählt");

        var reihen = await Task.WhenAll(symbole.Select(async s =>
        {
            if (Fertig.TryGetValue((s, (long)von), out var da) && jetzt - da.Ts < 600) return (S: s, R: (Reihe?)da.R, Fehler: (string?)null);
            await Plaetze.WaitAsync(ende);
            try
            {
                var r = await HolenAsync(s, von, jetzt);
                if (Fertig.Count > 200) Fertig.Clear();
                Fertig[(s, (long)von)] = (jetzt, r);
                return (s, r, null);
            }
            catch (Exception ex) when (ex is KursdienstPause or ArgumentException) { return (s, null, ex.Message); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException && !ende.IsCancellationRequested) { return (s, null, "Kursdienst gerade nicht erreichbar"); }
            finally { Plaetze.Release(); }
        }));

        // Viele Aktien über lange Zeit wären Megabytes: dann ein Punkt je mehrere Stunden. Die Kennzahlen zählen immer alle Kurse.
        var fein = reihen.Any(x => x.R is { Fein: true });
        var schritt = Math.Max(fein ? 3600 : Tag, Math.Ceiling((jetzt - von) / (PunkteGesamt / symbole.Length) / 3600) * 3600);
        var werte = reihen.Where(x => x.R is not null).Select(x => (x.S, R: x.R!, P: Punkte(x.R!, schritt))).ToArray();
        return new
        {
            von, bis, jetzt, schritt,
            schnitt = Schnitt([.. werte.Where(x => !Spaeter(x.R, von)).Select(x => x.P)]),
            aktien = werte.Select(x => Kennzahlen(x.S, x.R, x.P, von, bis)).ToArray(),
            fehler = reihen.Where(x => x.R is null).Select(x => new { symbol = x.S, text = x.Fehler }).ToArray(),
        };
    }

    private static async Task<Reihe> HolenAsync(string symbol, double von, double jetzt)
    {
        // Auf die Stunde gerundet, damit derselbe Abruf im Speicher von BoersenKurse wiedergefunden wird
        var bis = Math.Floor(jetzt / 3600) * 3600 + 7200;
        if (von > jetzt - 725 * Tag)
            try
            {
                var (k, m) = await BoersenKurse.VerlaufAsync(symbol, von, bis, "60m");
                if (k.Count > 1) return new([.. k.Select(x => (x.Ts, x.Close))], true, m.Currency);
            }
            catch (ArgumentException) { /* keine Stundenkurse: dann Tageskurse */ }
        var (t, meta) = await BoersenKurse.VerlaufAsync(symbol, von, bis, "1d");
        return t.Count > 1 ? new([.. t.Select(x => (x.Ts, x.Close))], false, meta.Currency) : throw new ArgumentException("Keine Kurse in dieser Zeit");
    }

    /// <summary>Gab es das Papier am Anfang noch nicht, zählt es nicht zum Durchschnitt.</summary>
    private static bool Spaeter(Reihe r, double von) => r.Kurse[0].Ts > von + 10 * Tag;

    /// <summary>Prozent seit dem ersten Kurs, je Schritt der letzte Wert.</summary>
    internal static double[][] Punkte(Reihe r, double schritt)
    {
        var aus = new List<double[]>();
        foreach (var (ts, kurs) in r.Kurse)
        {
            double t = Math.Floor(ts / schritt) * schritt, p = Math.Round((kurs / r.Kurse[0].Kurs - 1) * 100, 2);
            if (aus.Count > 0 && aus[^1][0] == t) aus[^1][1] = p; else aus.Add([t, p]);
        }
        return [.. aus];
    }

    /// <summary>In jede Aktie am ersten Tag gleich viel Geld. Wo eine Börse zu hat, gilt ihr letzter Kurs weiter.</summary>
    internal static double[][] Schnitt(double[][][] reihen)
    {
        if (reihen.Length < 2) return [];
        var stand = new double[reihen.Length];
        var ort = new int[reihen.Length];
        return [.. reihen.SelectMany(x => x.Select(y => y[0])).Distinct().Order().Select(t =>
        {
            for (var i = 0; i < reihen.Length; i++)
                while (ort[i] < reihen[i].Length && reihen[i][ort[i]][0] <= t) stand[i] = reihen[i][ort[i]++][1];
            return new[] { t, Math.Round(stand.Average(), 2) };
        })];
    }

    private static object Kennzahlen(string symbol, Reihe r, double[][] punkte, double von, double bis)
    {
        var k = r.Kurse;
        double anfang = k[0].Kurs, letzter = k[^1].Kurs, spitze = anfang, rueck = 0;
        double Prozent(double kurs, double basis) => (kurs / basis - 1) * 100;
        foreach (var x in k) { spitze = Math.Max(spitze, x.Kurs); rueck = Math.Min(rueck, Prozent(x.Kurs, spitze)); }
        var (hoch, tief) = (k.MaxBy(x => x.Kurs), k.MinBy(x => x.Kurs));
        double? Seit(double tage) => k[^1].Ts - tage * Tag >= k[0].Ts ? Prozent(letzter, k.Last(x => x.Ts <= k[^1].Ts - tage * Tag).Kurs) : null;
        var tage = k.GroupBy(x => Math.Floor(x.Ts / Tag)).Select(g => g.Last()).ToArray();
        var spruenge = tage.Skip(1).Select((x, i) => new { ts = x.Ts, wert = Prozent(x.Kurs, tage[i].Kurs) }).ToArray();
        return new
        {
            symbol, waehrung = r.Waehrung, fein = r.Fein, spaeter = Spaeter(r, von), ab = k[0].Ts, letzte = k[^1].Ts, anfang, jetzt = letzter, halten = Prozent(letzter, anfang),
            // Nur bis zum Ende der Prüfung; gleich „halten“, wenn sie bis heute reicht
            bisEnde = Prozent(k.LastOrDefault(x => x.Ts <= bis + Tag) is { Kurs: > 0 } e ? e.Kurs : anfang, anfang),
            hoch = Prozent(hoch.Kurs, anfang), hochTs = hoch.Ts, tief = Prozent(tief.Kurs, anfang), tiefTs = tief.Ts, rueck, vomHoch = Prozent(letzter, hoch.Kurs), woche = Seit(7), monat = Seit(30),
            bester = spruenge.MaxBy(x => x.wert), schlechtester = spruenge.MinBy(x => x.wert), punkte,
        };
    }
}
