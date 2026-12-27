using System.Collections.Concurrent;
using System.Globalization;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Kaufsätze neben dem Q-Lerner (seit 27.12.2026). Zwei Arten: „auch“ kauft zusätzlich, wenn der Satz zutrifft und der Lerner nur
/// abwarten will; „nur“ lässt einen Kauf des Lerners bloß zu, wenn der Satz zutrifft. Verkaufen, Pause, Sturmwarnung und Notbremse
/// bleiben, wie sie sind. Training und echter Agent fragen dieselbe Stelle (<see cref="Anwenden"/>).
///
/// <para>Ein Satz heißt „art|stärke|tage|auch“. Die Stärke ist ein Vielfaches der üblichen Bewegung des Papiers, die Prozentzahl
/// entsteht erst daraus: Fünf Prozent Rückgang sind bei einem ruhigen Papier viel und bei einem unruhigen nichts. Eine negative Stärke
/// ist die fertige Prozentzahl; so steht der Satz bei Fonds und Agenten (<see cref="Fest"/>).</para>
/// </summary>
internal static class BoersenKaufSatz
{
    // Zehn im Kauftraining, fünfundzwanzig im Tiefentraining; bis zum 27.12.2026 probierte keines einen.
    private static readonly string[] Kauf =
    [
        "hoch|0.5|0", "hoch|1|0", "hoch|2|0", "hoch|3|0",
        "fall|1|7", "fall|2|7", "fall|1|30",
        "stieg|1|7", "stieg|1|30", "stieg|1|90",
    ];
    private static readonly string[] Tief =
    [
        "hoch|0.25|0", "hoch|0.5|0", "hoch|1|0", "hoch|1.5|0", "hoch|2|0", "hoch|3|0", "hoch|4|0",
        .. from a in new[] { "fall", "stieg" }
           from x in new[] { "1|3", "2|3", "1|7", "2|7", "1|14", "2|14", "1|30", "2|30", "1|90" }
           select $"{a}|{x}",
    ];
    /// <summary>Welche Arten antreten. „nur“ gewann im Lernteil oft und brachte im Prüfteil nichts (−1,1 ±3,9 Punkte), „auch“ half.</summary>
    internal static string[] Arten = ["auch"];

    public static string[] Alle => [.. from x in BoersenTief.Wahl(Kauf, Tief) from a in Arten select $"{x}|{a}"];

    private static (string Art, double Staerke, int Tage, bool Nur) Lesen(string id)
    {
        var t = id.Split('|');
        return (t[0], double.Parse(t[1], CultureInfo.InvariantCulture), int.Parse(t[2], CultureInfo.InvariantCulture), t[3] == "nur");
    }

    public static bool Nur(string id) => id.EndsWith("|nur", StringComparison.Ordinal);

    /// <summary>Die Prozentzahl des Satzes für dieses Papier; die übliche Bewegung stammt nur aus Kursen vor <paramref name="messBis"/>.</summary>
    public static double Prozent(string id, IReadOnlyList<Kerze> kerzen, int messBis)
    {
        var (_, staerke, tage, _) = Lesen(id);
        if (staerke < 0) return -staerke;
        messBis = Math.Clamp(messBis, 2, kerzen.Count);
        double summe = 0; var n = 0;
        for (var i = 1; i < messBis; i++)
            if (kerzen[i].Close > 0 && kerzen[i - 1].Close > 0) { var r = Math.Log(kerzen[i].Close / kerzen[i - 1].Close); summe += r * r; n++; }
        var proTag = Math.Sqrt(summe / Math.Max(1, (kerzen[messBis - 1].Ts - kerzen[0].Ts) / 86400));
        return Math.Clamp(Math.Round(staerke * proTag * Math.Sqrt(tage > 0 ? tage : 30) * 200, MidpointRounding.AwayFromZero) / 2, 0.5, 80);
    }

    /// <summary>Derselbe Satz mit fertiger Prozentzahl, für Fonds und Agent.</summary>
    public static string Fest(string id, IReadOnlyList<Kerze> kerzen, int messBis)
    {
        if (id.Length == 0) return "";
        var (art, _, tage, nur) = Lesen(id);
        return string.Create(CultureInfo.InvariantCulture, $"{art}|-{Prozent(id, kerzen, messBis)}|{tage}|{(nur ? "nur" : "auch")}");
    }

    /// <summary>Prüft einen Satz aus einer Anfrage; Unlesbares wird abgelehnt, leer heißt keiner.</summary>
    public static string Pruefen(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        var t = id.Split('|');
        return t is [("hoch" or "fall" or "stieg"), _, _, ("auch" or "nur")]
            && double.TryParse(t[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && p is <= -0.5 and >= -80
            && int.TryParse(t[2], NumberStyles.None, CultureInfo.InvariantCulture, out var tage) && tage <= 365 && (tage > 0 || t[0] == "hoch")
            ? id : throw new BoersenFehler("Dieser Kaufsatz ist nicht lesbar");
    }

    /// <summary>In welchen Takten der Satz zutrifft, jeder nur aus Kursen bis dahin.</summary>
    public static bool[] Trifft(string id, IReadOnlyList<Kerze> kerzen, int messBis)
    {
        var (art, _, tage, _) = Lesen(id);
        var p = Prozent(id, kerzen, messBis) / 100;
        var aus = new bool[kerzen.Count];
        if (art == "hoch")
        {
            // Größter Wert der letzten 365 Tage mit einer absteigenden Schlange: ein Durchgang statt vieler
            var schlange = new LinkedList<int>();
            for (var i = 0; i < aus.Length; i++)
            {
                while (schlange.Last is { } l && kerzen[l.Value].High <= kerzen[i].High) schlange.RemoveLast();
                schlange.AddLast(i);
                while (kerzen[i].Ts - kerzen[schlange.First!.Value].Ts > 365 * 86400) schlange.RemoveFirst();
                var hoch = Math.Max(kerzen[schlange.First!.Value].High, kerzen[i].Close);
                aus[i] = hoch > 0 && kerzen[i].Close <= hoch * (1 - p);
            }
            return aus;
        }
        for (int i = 0, ab = -1; i < aus.Length; i++)
        {
            while (ab + 1 < i && kerzen[ab + 1].Ts <= kerzen[i].Ts - tage * 86400) ab++;
            if (ab < 0 || kerzen[ab].Close <= 0) continue;
            var diff = kerzen[i].Close / kerzen[ab].Close - 1;
            aus[i] = art == "fall" ? diff <= -p : diff >= p;
        }
        return aus;
    }

    /// <summary>Was der Satz aus der Entscheidung des Lerners macht (0 warten, 1 kaufen, 2 verkaufen).</summary>
    public static int Anwenden(int aktion, bool trifft, bool nur) =>
        nur ? aktion == 1 && !trifft ? 0 : aktion : aktion == 0 && trifft ? 1 : aktion;

    /// <summary>Der Satz, wie ihn auch der Agent liest (<see cref="BoersenAgentSatz"/>).</summary>
    public static string Text(string id, IReadOnlyList<Kerze> kerzen, int messBis)
    {
        var (art, _, tage, _) = Lesen(id);
        var p = Prozent(id, kerzen, messBis).ToString("0.0", CultureInfo.GetCultureInfo("de-DE"));
        return art == "hoch" ? $"Kaufen, wenn der Kurs {p} Prozent unter dem 52-Wochen-Hoch liegt"
            : $"Kaufen, wenn der Kurs in den letzten {tage} Tagen um {p} Prozent {(art == "fall" ? "gefallen" : "gestiegen")} ist";
    }
}

/// <summary>Merkt sich je Papier, wann welcher Kaufsatz zutrifft.</summary>
internal sealed class BoersenKaufSatzSpeicher(IReadOnlyList<Kerze> kerzen, int messBis)
{
    private readonly ConcurrentDictionary<string, bool[]> _liste = new();
    public bool[]? Fuer(string? id) => string.IsNullOrEmpty(id) ? null : _liste.GetOrAdd(id, x => BoersenKaufSatz.Trifft(x, kerzen, messBis));
}
