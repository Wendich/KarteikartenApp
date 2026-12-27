using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Die sofortige Notbremse: Sie greift mitten im Takt, sobald der Tiefstkurs die Grenze berührt, und verkauft zur Grenze. Eröffnet der Takt schon
/// darunter, zum Eröffnungskurs. Ohne sie prüft die Rechnung nur den Schlusskurs und verkauft nach einem Absturz erst ganz unten. Der Agent im
/// laufenden Spiel sieht alle 20 Sekunden nach, die sofortige Bremse kommt ihm also näher.
/// </summary>
internal static class BoersenBremse
{
    private static readonly AsyncLocal<bool?> Gewollt = new();
    /// <summary>Gilt, wenn die Anfrage nichts sagt.</summary>
    internal static bool Vorgabe = false;
    internal static bool Sofort => Gewollt.Value ?? Vorgabe;

    internal static void Lesen(JsonObject d) { if (d["bremseSofort"] is JsonValue v && v.TryGetValue<bool>(out var x)) Gewollt.Value = x; }

    /// <summary>Der Verkaufskurs, wenn dieser Takt die Grenze berührt hat, sonst null.</summary>
    internal static double? Kurs(Kerze k, double grenze) => k.Low > 0 && k.Low <= grenze ? k.Open > 0 && k.Open < grenze ? k.Open : grenze : null;
}
