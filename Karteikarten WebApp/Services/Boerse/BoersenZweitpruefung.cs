namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Die zweite Prüfung: Die letzten zwei Monate bleiben beim Aussuchen verschlossen. Wer unter vielen Versuchen den besten Prüfteil nimmt, sucht Glück
/// mit aus (28.12.2026, 176 Aktien: bester Prüfteil +11,3, Schnitt aller Versuche −9,4). Erst Tage, die auch dabei niemand kannte, sagen etwas.
///
/// <para>Im Massentest ist sie ein eigener Prüfzeitraum am Ende.</para>
/// </summary>
/// <param name="Halten">Was Halten in diesen Tagen brachte, wie Pruef in Prozent.</param>
/// <param name="Fair">Abstand zu „genauso viel Geld im Markt, aber einfach gehalten“.</param>
public sealed record BoersenZweitpruefung(double Pruef, double Halten, double Fair, int Handel)
{
    public const int Tage = 61;
    public double Abstand => Pruef - Halten;
    /// <summary>Besser als Halten und auch besser als gleich viel Geld gehalten: Sonst bestätigte schon ein fallender Kurs jeden, der wenig kauft.</summary>
    public bool Ok => Abstand > 0 && Fair > 0;
    public string Text => Ok ? "Zweite Prüfung über die letzten 2 Monate: bestätigt." : "Zweite Prüfung über die letzten 2 Monate: nicht bestätigt.";
}
