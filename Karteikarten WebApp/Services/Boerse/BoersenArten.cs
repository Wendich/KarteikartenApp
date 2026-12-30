using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Takte, Zeitspannen und die gewöhnliche Trainingsanfrage für Live und Massentest. Stand bis zum 30.12.2026 im Marathon, den der Massentest ersetzt hat.</summary>
internal static class BoersenArten
{
    /// <summary>Die wählbaren Takte und der Zeitraum, der zu ihnen passt.</summary>
    private static readonly (string Takt, double Jahre)[] Takte =
        [.. Enumerable.Range(1, 12).Select(n => ($"{n}h", 1.5)), .. Enumerable.Range(1, 10).Select(n => ($"{n}d", n <= 4 ? 5.0 : 10)), ("1wk", 10)];

    /// <summary>
    /// So viele Jahre braucht ein Takt mindestens, damit genug Kerzen zum Lernen und Prüfen da sind. Dieselbe Regel steht als bhTakt.ab in live.js.
    /// Über 12 Stunden geht es nicht: Stundenkurse reichen rund 2 Jahre zurück, und davon braucht der Lerner 181 Takte Vorlauf.
    /// </summary>
    internal static double MindestJahre(string takt) => takt == "1wk" ? 3 : takt.EndsWith('d') && int.Parse(takt[..^1]) is var n ? Math.Clamp(n * 0.5, 0.5, 3) : 0.5;

    /// <summary>„wechsel“ nimmt 12 Stunden und 1 Tag abwechselnd. jahre 0 = passend zum Takt.</summary>
    internal static (string Takt, double Jahre)[] Arten(string takt, double jahre) => [.. Takte.Where(x => takt == "wechsel" ? x.Takt is "12h" or "1d" : x.Takt == takt)
        // Stundenkurse reichen nur rund zwei Jahre zurück.
        .Select(x => (x.Takt, jahre <= 0 ? x.Jahre : x.Takt.EndsWith('h') ? Math.Min(jahre, 1.9) : jahre))];

    internal static JsonObject Frage(string symbol, string takt, double jahre, double quote, double grundstock, int seed) => new()
    {
        ["symbol"] = symbol, ["takt"] = takt, ["takte"] = false, ["jahre"] = jahre, ["start"] = 10000.0, ["einsatz"] = 10000.0, ["stufen"] = 4.0,
        ["rasterWeite"] = 1.0, ["verkaufSuchen"] = true, ["kursStufen"] = "auto", ["quoteVon"] = 0.0, ["quoteBis"] = quote,
        ["seed"] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture), ["grundstock"] = grundstock,
    };
}
