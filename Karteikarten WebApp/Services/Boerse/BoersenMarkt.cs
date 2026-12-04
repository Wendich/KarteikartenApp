using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Marktübersicht für die Reiter „Krypto“, „Stufe 1–3“ und „Tops &amp; Flops“:
/// holt im Hintergrund die Kurse aller Index-Mitglieder (aus wwwroot/boerse/spiel/indizes.json)
/// gesammelt bei Yahoo – für alle Nutzer gemeinsam, nur solange jemand die Reiter benutzt.
/// Die Krypto-Rangliste nach Marktkapitalisierung kommt von CoinGecko.
/// </summary>
public sealed class BoersenMarkt(IWebHostEnvironment umgebung, ILogger<BoersenMarkt> logger) : BackgroundService
{
    private const double Auffrischen = 15 * 60;   // so alt dürfen die Kurse werden
    private const double Ruhe = 30 * 60;           // ohne Nachfrage in dieser Zeit: nichts mehr holen
    private const double KryptoTtl = 10 * 60;
    private const int TopsAnzahl = 25;

    /// <summary>Preis, Änderung heute / 3 Tage in %, Monatsdurchschnitt (30 Tage), Kurs vor 3 / 6 / 9 Monaten.</summary>
    private sealed record Wert(double Preis, double? Tag, double? Drei, double? Schnitt, double? M3, double? M6, double? M9);

    private readonly ConcurrentDictionary<string, Wert> _werte = new();
    private double _stand, _nachfrage;
    private int _geladen, _gesamt;
    private bool _laeuft;
    private (List<string> Alle, HashSet<string> Aktien, Dictionary<string, (string Name, string Index)> Namen)? _indizes;
    private (double Ts, List<Dictionary<string, object?>> Liste)? _krypto;
    private readonly SemaphoreSlim _kryptoSperre = new(1, 1);

    private static readonly HttpClient CoinGecko = ErzeugeClient();

    private static HttpClient ErzeugeClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    private void Nachfrage() => _nachfrage = BoersenKurse.Jetzt();

    private (List<string> Alle, HashSet<string> Aktien, Dictionary<string, (string Name, string Index)> Namen) Indizes()
    {
        if (_indizes is { } fertig) return fertig;
        var alle = new List<string>();
        var aktien = new HashSet<string>();
        var namen = new Dictionary<string, (string, string)>();
        var pfad = Path.Combine(umgebung.WebRootPath, "boerse", "spiel", "indizes.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(pfad));
        var liste = doc.RootElement.GetProperty("indizes").EnumerateArray().ToList();
        foreach (var i in liste) alle.Add(i.GetProperty("symbol").GetString()!);
        foreach (var i in liste.OrderBy(i => i.GetProperty("stufe").GetInt32()))
        {
            var index = i.GetProperty("name").GetString()!;
            foreach (var w in i.GetProperty("werte").EnumerateArray())
            {
                var sym = w[0].GetString()!;
                if (aktien.Add(sym)) alle.Add(sym);
                namen.TryAdd(sym, (w[1].GetString()!, index));
            }
        }
        _indizes = (alle, aktien, namen);
        return _indizes.Value;
    }

    // ───────── Für die Schnittstelle ─────────

    /// <summary>Alle bekannten Kurse: Symbol → [Preis, Tag %, 3 Tage %, Monatsschnitt, vor 3 / 6 / 9 Monaten].
    /// Hat der Aufrufer schon diesen Stand („bekannt“), entfallen die Kurse – spart Datenmenge beim 30-s-Abruf.</summary>
    public object Markt(double? bekannt = null)
    {
        Nachfrage();
        if (bekannt is double b && b == _stand && !_laeuft)
            return new { stand = _stand, laeuft = _laeuft, geladen = _geladen, gesamt = _gesamt, kurse = (object?)null };
        var kurse = new Dictionary<string, double?[]>(_werte.Count);
        foreach (var (s, w) in _werte)
            kurse[s] = [P(w.Preis), Runden(w.Tag), Runden(w.Drei), P(w.Schnitt), P(w.M3), P(w.M6), P(w.M9)];
        return new { stand = _stand, laeuft = _laeuft, geladen = _geladen, gesamt = _gesamt, kurse };
    }

    private static double? P(double? v) => v is double d ? Math.Round(d, 6, MidpointRounding.AwayFromZero) : null;

    public object TopsFlops()
    {
        Nachfrage();
        var (_, aktien, namen) = Indizes();
        var liste = _werte.Where(kv => aktien.Contains(kv.Key) && kv.Value.Drei is not null).ToList();
        object Zeile(KeyValuePair<string, Wert> kv) => new
        {
            symbol = kv.Key, name = namen[kv.Key].Name, index = namen[kv.Key].Index,
            preis = Math.Round(kv.Value.Preis, 4), tag = Runden(kv.Value.Tag), drei = Runden(kv.Value.Drei),
        };
        return new
        {
            stand = _stand, laeuft = _laeuft, geladen = _geladen, gesamt = _gesamt, anzahl = liste.Count,
            tops = liste.Where(kv => kv.Value.Drei > 0).OrderByDescending(kv => kv.Value.Drei).Take(TopsAnzahl).Select(Zeile),
            flops = liste.Where(kv => kv.Value.Drei < 0).OrderBy(kv => kv.Value.Drei).Take(TopsAnzahl).Select(Zeile),
        };
    }

    public async Task<object> KryptoAsync()
    {
        Nachfrage();
        var liste = await KryptoListeAsync();
        var geprueft = _stand > 0;
        return new
        {
            stand = _krypto?.Ts,
            coins = liste.Select(c =>
            {
                var sym = (string)c["symbol"]!;
                _werte.TryGetValue(sym, out var w);
                return new Dictionary<string, object?>(c)
                {
                    ["drei"] = Runden(w?.Drei),
                    ["schnitt"] = P(w?.Schnitt), ["m3"] = P(w?.M3), ["m6"] = P(w?.M6), ["m9"] = P(w?.M9),
                    ["handelbar"] = !geprueft || w is not null,
                };
            }),
        };
    }

    private static double? Runden(double? v) => v is double d ? Math.Round(d, 2) : null;

    private async Task<List<Dictionary<string, object?>>> KryptoListeAsync()
    {
        if (_krypto is { } k && BoersenKurse.Jetzt() - k.Ts < KryptoTtl) return k.Liste;
        await _kryptoSperre.WaitAsync();
        try
        {
            if (_krypto is { } k2 && BoersenKurse.Jetzt() - k2.Ts < KryptoTtl) return k2.Liste;
            List<Dictionary<string, object?>> liste;
            try
            {
                using var antwort = await CoinGecko.GetAsync(
                    "https://api.coingecko.com/api/v3/coins/markets?vs_currency=eur&order=market_cap_desc&per_page=100&page=1");
                antwort.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await antwort.Content.ReadAsStringAsync());
                liste = [];
                foreach (var c in doc.RootElement.EnumerateArray())
                {
                    var kuerzel = c.GetProperty("symbol").GetString()?.ToUpperInvariant() ?? "";
                    if (kuerzel.Length == 0 || !kuerzel.All(char.IsAsciiLetterOrDigit)) continue;
                    liste.Add(new()
                    {
                        ["rang"] = Zahl(c, "market_cap_rank"),
                        ["name"] = c.GetProperty("name").GetString(),
                        ["kuerzel"] = kuerzel,
                        ["symbol"] = kuerzel + "-EUR",
                        ["preis"] = Zahl(c, "current_price"),
                        ["marktwert"] = Zahl(c, "market_cap"),
                        ["tag"] = Runden(Zahl(c, "price_change_percentage_24h")),
                    });
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                           or InvalidOperationException or KeyNotFoundException)
            {
                if (_krypto is { } alt) return alt.Liste;
                throw new InvalidOperationException("Krypto-Rangliste gerade nicht erreichbar");
            }
            _krypto = (BoersenKurse.Jetzt(), liste);
            return liste;
        }
        finally { _kryptoSperre.Release(); }
    }

    private static double? Zahl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    // ───────── Hintergrund ─────────

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await takt.WaitForNextTickAsync(stop))
        {
            var jetzt = BoersenKurse.Jetzt();
            if (jetzt - _nachfrage > Ruhe || jetzt - _stand < Auffrischen) continue;
            try { await AuffrischenAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Börsenspiel: Marktübersicht fehlgeschlagen."); }
            finally { _laeuft = false; }
        }
    }

    private async Task AuffrischenAsync(CancellationToken stop)
    {
        var symbole = Indizes().Alle.ToList();
        try { symbole.AddRange((await KryptoListeAsync()).Select(c => (string)c["symbol"]!)); }
        catch (InvalidOperationException) { }
        symbole = symbole.Distinct().ToList();
        _laeuft = true; _geladen = 0; _gesamt = symbole.Count;
        for (var i = 0; i < symbole.Count; i += 20)
        {
            var teil = symbole.Skip(i).Take(20).ToList();
            for (var versuch = 0; ; versuch++)
            {
                var pause = BoersenKurse.PauseSekunden();
                if (pause > 0) await Task.Delay(TimeSpan.FromSeconds(pause + 1), stop);
                try
                {
                    var d = await BoersenKurse.HoleJsonAsync(
                        "https://query1.finance.yahoo.com/v8/finance/spark?range=1y&interval=1d&symbols="
                        + string.Join(",", teil.Select(Uri.EscapeDataString)));
                    foreach (var s in teil)
                        if (Lesen(d, s) is { } w) _werte[s] = w;
                    break;
                }
                catch (KursdienstPause) when (versuch < 3) { }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException
                                               or TaskCanceledException or JsonException or KursdienstPause)
                {
                    if (stop.IsCancellationRequested) throw;
                    break;   // diesen Block auslassen, beim nächsten Durchlauf wieder
                }
            }
            _geladen = Math.Min(i + 20, symbole.Count);
            if (_stand == 0 && i == 0) _stand = BoersenKurse.Jetzt();   // erste Werte sofort zeigen
            await Task.Delay(1200, stop);   // Yahoo schonen: ~1 Anfrage pro Sekunde
        }
        _stand = BoersenKurse.Jetzt();
    }

    private static Wert? Lesen(JsonElement d, string s)
    {
        if (d.ValueKind != JsonValueKind.Object || !d.TryGetProperty(s, out var v) || v.ValueKind != JsonValueKind.Object) return null;
        // Tagesschlusskurse eines Jahres mit Zeitstempel
        var reihe = new List<(double Ts, double Kurs)>();
        if (v.TryGetProperty("close", out var cl) && cl.ValueKind == JsonValueKind.Array
            && v.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.Array)
            for (var i = 0; i < cl.GetArrayLength() && i < ts.GetArrayLength(); i++)
                if (cl[i].ValueKind == JsonValueKind.Number && ts[i].ValueKind == JsonValueKind.Number)
                    reihe.Add((ts[i].GetDouble(), cl[i].GetDouble()));
        if (reihe.Count == 0) return null;
        var (letzt, preis) = reihe[^1];
        double? Aend(double alt) => alt > 0 ? (preis / alt - 1) * 100 : null;
        double? tag = reihe.Count >= 2 ? Aend(reihe[^2].Kurs)
            : v.TryGetProperty("chartPreviousClose", out var pc) && pc.ValueKind == JsonValueKind.Number ? Aend(pc.GetDouble()) : null;
        // 3 Handelstage zurück (bei Krypto: 3 Kalendertage)
        double? drei = reihe.Count >= 4 ? Aend(reihe[^4].Kurs) : null;
        const double Tag = 86400;
        var monat = reihe.Where(x => x.Ts > letzt - 30 * Tag).Select(x => x.Kurs).ToList();
        // Letzter Schlusskurs am oder vor dem Stichtag; fehlt die Reihe so weit zurück → leer
        double? Vor(int monate)
        {
            var stichtag = DateTimeOffset.FromUnixTimeSeconds((long)letzt).AddMonths(-monate).ToUnixTimeSeconds() + Tag / 2;
            if (reihe[0].Ts > stichtag) return null;
            return reihe.Last(x => x.Ts <= stichtag).Kurs;
        }
        return new Wert(preis, tag, drei, monat.Count > 0 ? monat.Average() : null, Vor(3), Vor(6), Vor(9));
    }
}
