using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// „Kurz gesagt“ in „Auf Zeitspanne prüfen“ (kurzfazit.js): Wie steht eine Aktie heute da? Zwei Fragen, jede zählt einen Punkt:
/// Liegt der Kurs über seinem Durchschnitt der letzten 200 Börsentage, und liegt er höher als vor einem Jahr?
/// <para>Was die Punkte wert sind, wurde am 29.12.2026 an 1.164 Aktien gemessen; die Zahlen stehen in kurzfazit.js. Wer die Regel hier ändert, muss neu messen.</para>
/// </summary>
public static partial class BoersenLage
{
    private const double Tag = 86400;
    private const int Hoechstens = 20, Schnitt = 200;

    [GeneratedRegex(@"^[A-Za-z0-9.\-=^&]{1,24}$")] private static partial Regex Kuerzel();
    private static readonly SemaphoreSlim Plaetze = new(4);

    public static async Task<object> RechnenAsync(JsonObject d, CancellationToken ende)
    {
        var symbole = (d["symbole"] as JsonArray ?? []).Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").Where(x => Kuerzel().IsMatch(x)).Distinct().Take(Hoechstens).ToArray();
        if (symbole.Length == 0) throw new BoersenFehler("Keine Aktie gewählt");
        return new { aktien = await Task.WhenAll(symbole.Select(async s =>
        {
            await Plaetze.WaitAsync(ende);
            try { return Messen(s, await BoersenKurse.TageskerzenAsync(s)); }
            catch (Exception ex) when (ex is KursdienstPause or ArgumentException) { return Ohne(s, ex.Message); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException && !ende.IsCancellationRequested) { return Ohne(s, "Kursdienst gerade nicht erreichbar"); }
            finally { Plaetze.Release(); }
        })) };
    }

    private static object Ohne(string symbol, string text) => new { symbol, fehler = text };

    internal static object Messen(string symbol, List<Kerze> alle)
    {
        var k = alle.Where(x => x.Close > 0).ToArray();
        if (k.Length < Schnitt || k[^1].Ts - k[0].Ts < 365 * Tag) return Ohne(symbol, "Erst seit weniger als einem Jahr an der Börse");
        if (BoersenKurse.Jetzt() - k[^1].Ts > 14 * Tag) return Ohne(symbol, "Keine aktuellen Kurse");
        double kurs = k[^1].Close, spitze = 0, rueck = 0;
        foreach (var x in k) { spitze = Math.Max(spitze, x.Close); rueck = Math.Min(rueck, (x.Close / spitze - 1) * 100); }
        var schnitt = (kurs / k.TakeLast(Schnitt).Average(x => x.Close) - 1) * 100;
        var jahr = (kurs / k.Last(x => x.Ts <= k[^1].Ts - 365 * Tag).Close - 1) * 100;
        return new { symbol, ts = k[^1].Ts, schnitt, jahr, rueck, rueckJahre = Math.Round((k[^1].Ts - k[0].Ts) / Tag / 365.25), punkte = (schnitt > 0 ? 1 : 0) + (jahr > 0 ? 1 : 0), krypto = KiKrypto.IstKrypto(symbol) };
    }
}
