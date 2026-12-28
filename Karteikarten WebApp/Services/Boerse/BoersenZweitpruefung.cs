using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Die zweite Prüfung: Die letzten zwei Monate bleiben beim Aussuchen verschlossen. Wer unter vielen Versuchen den besten Prüfteil nimmt, sucht Glück
/// mit aus (28.12.2026, 176 Aktien: bester Prüfteil +11,3, Schnitt aller Versuche −9,4). Erst Tage, die auch dabei niemand kannte, sagen etwas.
///
/// <para>Im Marathon wird der Prüfteil geteilt: dieselben Regeln, derselbe Lauf, nur zählt fürs Aussuchen das Stück davor. Im Massentest
/// ist es ein eigener Prüfzeitraum am Ende.</para>
/// </summary>
/// <param name="Halten">Was Halten in diesen Tagen brachte, wie Pruef in Prozent.</param>
/// <param name="Fair">Abstand zu „genauso viel Geld im Markt, aber einfach gehalten“.</param>
public sealed record BoersenZweitpruefung(double Pruef, double Halten, double Fair, int Handel)
{
    public const int Tage = 61, MindestTage = 120;
    public double Abstand => Pruef - Halten;
    /// <summary>Besser als Halten und auch besser als gleich viel Geld gehalten: Sonst bestätigte schon ein fallender Kurs jeden, der wenig kauft.</summary>
    public bool Ok => Abstand > 0 && Fair > 0;
    public string Text => Ok ? "Zweite Prüfung über die letzten 2 Monate: bestätigt." : "Zweite Prüfung über die letzten 2 Monate: nicht bestätigt.";

    /// <summary>Ab wann die Tage verschlossen sind. Null, wenn davor nicht noch einmal so viel Prüfteil bliebe.</summary>
    internal static double? Ab(double von, double bis) => bis - von >= MindestTage * 86400.0 ? bis - Tage * 86400.0 : null;

    /// <summary>Teilt den Prüfteil. <paramref name="grund"/> ist der Anteil des Grundstocks (0 bis 1), <paramref name="handel"/> der Zeitpunkt jedes Handels im Prüfteil.</summary>
    internal static (BoersenZweitpruefung Vorn, BoersenZweitpruefung Zwei, int Schnitt)? Teilen(List<(double Ts, double Wert, double Anteil, double Kurs)> weg, double grund, double[] handel)
    {
        if (weg.Count < 8 || Ab(weg[0].Ts, weg[^1].Ts) is not { } ab) return null;
        var schnitt = weg.FindLastIndex(x => x.Ts <= ab);
        if (schnitt < 3 || weg.Count - schnitt < 4) return null;
        // Das ganze Geld: der Lerner und der Grundstock, der von Anfang an gehalten wird
        double Lerner(int i) => (1 - grund) * weg[i].Wert / weg[0].Wert;
        double Stock(int i) => grund * weg[i].Kurs / weg[0].Kurs;
        BoersenZweitpruefung Stueck(int a, int b)
        {
            var (pruef, halten) = (((Lerner(b) + Stock(b)) / (Lerner(a) + Stock(a)) - 1) * 100, (weg[b].Kurs / weg[a].Kurs - 1) * 100);
            var markt = Enumerable.Range(a, b - a).Average(i => (Lerner(i) * weg[i].Anteil + Stock(i)) / (Lerner(i) + Stock(i)));
            return new(pruef, halten, pruef - halten * markt, handel.Count(t => (a == 0 || t > weg[a].Ts) && t <= weg[b].Ts));
        }
        return (Stueck(0, schnitt), Stueck(schnitt, weg.Count - 1), schnitt);
    }

    internal static double[] HandelZeiten(JsonNode? diagramm) => [.. (diagramm?["papiere"]?[0]?["handel"] as JsonArray ?? []).Where(x => x?["pruef"]?.GetValue<bool>() == true).Select(x => x!["ts"]!.GetValue<double>())];
}
