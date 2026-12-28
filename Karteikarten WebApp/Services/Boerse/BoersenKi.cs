using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Die KI-Schätzungen in Kauf- und Tiefentraining, nur für den Vergleich im Marathon („KI in allen Kombinationen“). Zwei Schalter, frei mischbar:
/// <para><b>Wissen</b>: Im Kursbild des Lerners steht statt „wie stark schwankte der Kurs zuletzt“ die Erwartung der KI für die nächsten 20 Tage.
/// Die Zahl der Kursbilder bleibt gleich, der Vergleich ist also fair.</para>
/// <para><b>Bremse</b>: Erwartet sie Unruhe, wird kleiner gekauft (klein), gar nicht gekauft (kein) oder dazu ausgestiegen (raus).</para>
/// <para>Eine Rechnung mit Schalter lässt sich nicht als Fonds anlegen: Agenten haben die Schätzungen nicht, und bewiesen ist der Nutzen nicht.</para>
/// </summary>
internal static class BoersenKi
{
    /// <summary>Ab hier gilt es als Unruhe: 30 % mehr Schwankung erwartet als im Jahr davor üblich.</summary>
    internal const double Unruhe = 1.3;
    internal static readonly string[] Bremsen = ["aus", "klein", "kein", "raus"];
    private static readonly AsyncLocal<(bool Wissen, string? Bremse)> Gewollt = new();
    private static readonly ConditionalWeakTable<object, double[]> Lagen = new();

    internal static bool Wissen => Gewollt.Value.Wissen;
    internal static string Bremse => Gewollt.Value.Bremse ?? "aus";

    /// <summary>Am Anfang jedes Trainings. Ohne Angabe ist beides aus.</summary>
    internal static void Lesen(JsonObject d)
    {
        if (d["ki"] is not JsonObject k) return;   // die Automatik ruft das Training ohne die Angabe auf, dann gilt ihre weiter
        Gewollt.Value = ((bool?)k["wissen"] ?? false, Bremsen.Contains((string?)k["bremse"]) ? (string?)k["bremse"] : "aus");
    }

    /// <summary>Name einer Kombination in den Ergebnissen, etwa „ki-1-klein“. „normal“ ist die ohne KI.</summary>
    internal static string Name(bool wissen, string bremse) => !wissen && bremse == "aus" ? "normal" : $"ki-{(wissen ? 1 : 0)}-{bremse}";

    /// <summary>
    /// Zu jeder Kerze die Erwartung der KI: 1 = so unruhig wie im Jahr davor üblich, NaN = keine Schätzung. Bei Tageskursen steht sie am Abend fest und
    /// gehandelt wird zum Schlusskurs; in allen anderen Takten gilt die vom Vortag (wie in KiPruefung.cs).
    /// </summary>
    internal static double[]? Reihe(IReadOnlyList<Kerze> k, string symbol, string takt)
    {
        if (KiTraining.Schaetzung(symbol, k) is not { } r) return null;
        var (aus, z) = (new double[k.Count], 0);
        for (var i = 0; i < aus.Length; i++)
        {
            var tag = Math.Floor(k[i].Ts / 86400) - (takt == "1d" ? 0 : 1);
            while (z + 5 < r.Length && r[z + 3] <= tag) z += 3;
            aus[i] = r[z] <= tag && tag - r[z] <= 7 && r[z + 1] > 0 ? r[z + 1] : double.NaN;
        }
        return aus;
    }

    /// <summary>Hängt die Schätzungen an diese Kursreihe, falls ein Schalter an ist.</summary>
    internal static void Anhaengen(List<Kerze> k, string symbol, string takt)
    {
        if (!Wissen && Bremse == "aus") return;
        Lagen.AddOrUpdate(k, Reihe(k, symbol, takt) ?? throw new BoersenFehler("Die KI kennt diese Aktie nicht"));
    }

    internal static double[]? Lage(IReadOnlyList<Kerze> k) => Lagen.TryGetValue(k, out var x) ? x : null;

    /// <summary>
    /// Die Schwankung, mit der das Kursbild eingeteilt wird. Aus der Erwartung der KI wird ein Wert in der passenden Klasse (ruhig, üblich, unruhig; im
    /// Tiefentraining vier Klassen). Ohne Schätzung bleibt die gemessene.
    /// </summary>
    internal static double[] Merkmale(double[] m, double lage, BoersenGrenzen g)
    {
        if (double.IsNaN(lage)) return m;
        var neu = (double[])m.Clone();
        neu[3] = lage < 0.85 ? g.Vola1 * 0.5 : lage < 1 ? g.Vola1 * 0.75 + g.Vola2 * 0.25 : lage < 1.18 ? g.Vola1 * 0.25 + g.Vola2 * 0.75 : g.Vola2 * 2;
        return neu;
    }
}

public sealed partial class BoersenSpiel
{
    /// <summary>Was die KI allein im Prüfteil desselben Trainings gemacht hätte, und was sie am letzten Tag davor erwartete. null vor 2024, das wäre
    /// nicht ehrlich, und bei Aktien, die sie nicht kennt.</summary>
    internal async Task<(double Ertrag, double Lage)?> KiTeilnehmerAsync(string nutzer, JsonObject d)
    {
        var g = await TrainingLadenAsync(nutzer, d);
        if (BoersenKi.Reihe(g.Kerzen, g.Sym, g.Takt.Schluessel) is not { } reihe || g.Kerzen[g.Grenze].Ts < KiUnbekanntAb || double.IsNaN(reihe[g.Grenze - 1])) return null;
        // Verglichen wird mit den Versuchen, und die zählen nur bis zur zweiten Prüfung.
        var kerzen = MessZweit && BoersenZweitpruefung.Ab(g.Kerzen[g.Grenze].Ts, g.Kerzen[^1].Ts) is { } ab ? g.Kerzen.FindAll(k => k.Ts <= ab) : g.Kerzen;
        var ki = JsonSerializer.SerializeToNode(KiPruefen(g.S, g.Sym, "", kerzen, g.Grenze, g.StartGanz, g.Takt))!;
        return ki["ertrag"] is { } e ? ((double)e, reihe[g.Grenze - 1]) : null;
    }
}
