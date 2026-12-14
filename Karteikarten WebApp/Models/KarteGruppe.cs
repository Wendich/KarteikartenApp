namespace Karteikarten_WebApp.Models;

/// <summary>
/// Lern-Gruppen für Karteikarten: Neu → Gesehen → Gelernt → Geläufig → Verstanden.
///
/// Die Gruppe ist seit der Umstellung auf FSRS nur noch die <b>Anzeige</b> des Lernstands:
/// Sie wird aus der Stabilität der Karte abgelesen (siehe <see cref="BoxAusStabilitaet"/>),
/// nicht mehr umgekehrt. Den Abstand bis zur nächsten Abfrage rechnet <see cref="Fsrs"/> aus.
///
/// Sortiert der Benutzer eine Karte von Hand in eine Gruppe ein, läuft es andersherum:
/// <see cref="StabilitaetFuerBox"/> setzt die Stabilität auf einen passenden Wert, damit FSRS
/// von dort aus sinnvoll weiterrechnet. Beide Tabellen gehören zusammen und müssen
/// zueinander passen.
/// </summary>
public static class KarteGruppe
{
    public const int Anzahl = 5;

    private static readonly (string Name, string Emoji, string Css)[] Gruppen =
    {
        ("Neu",        "🆕", "gruppe-1"),
        ("Gesehen",    "👀", "gruppe-2"),
        ("Gelernt",    "✅", "gruppe-3"),
        ("Geläufig",   "🔁", "gruppe-4"),
        ("Verstanden", "🎓", "gruppe-5"),
    };

    /// <summary>Box in den gültigen Bereich (1–5) bringen.</summary>
    public static int BoxKlammern(int box) => Math.Clamp(box, 1, Anzahl);

    /// <summary>Name der Gruppe, z. B. „Geläufig“.</summary>
    public static string Name(int box) => Gruppen[BoxKlammern(box) - 1].Name;

    /// <summary>Passendes Emoji zur Gruppe.</summary>
    public static string Emoji(int box) => Gruppen[BoxKlammern(box) - 1].Emoji;

    /// <summary>CSS-Klasse für die Gruppen-Farbe.</summary>
    public static string Css(int box) => Gruppen[BoxKlammern(box) - 1].Css;

    /// <summary>Emoji + Name kombiniert, z. B. „🔁 Geläufig“.</summary>
    public static string Titel(int box) => Emoji(box) + " " + Name(box);

    /// <summary>
    /// Stabilität (in Tagen), die eine von Hand in diese Gruppe einsortierte Karte bekommt.
    /// Die Werte sind so gewählt, dass <see cref="BoxAusStabilitaet"/> dieselbe Gruppe wieder
    /// zurückliefert – sonst würde die Karte gleich nach dem Einsortieren woanders stehen.
    /// </summary>
    public static double StabilitaetFuerBox(int box) => BoxKlammern(box) switch
    {
        1 => 1,
        2 => 3,
        3 => 10,
        4 => 30,
        _ => 90
    };

    /// <summary>
    /// Die Gruppe, in der eine Karte mit dieser Stabilität steht. Gelesen als: „Wie weit sitzt
    /// die Karte?“ – unter 2 Tagen ist sie neu, ab 60 Tagen gilt sie als verstanden.
    /// </summary>
    public static int BoxAusStabilitaet(double stabilitaet) => stabilitaet switch
    {
        < 2 => 1,
        < 7 => 2,
        < 21 => 3,
        < 60 => 4,
        _ => 5
    };

    public enum Bewertung { Nochmal = 1, Schwer = 2, Gut = 3, Leicht = 4 }

    /// <summary>Kurzer Text für die Bewertungs-Knöpfe, z. B. „10 Min.“ oder „3 Tage“.</summary>
    public static string AbstandText(TimeSpan abstand)
    {
        if (abstand <= TimeSpan.Zero) return "gleich";
        if (abstand < TimeSpan.FromHours(1)) return $"{(int)Math.Ceiling(abstand.TotalMinutes)} Min.";
        if (abstand < TimeSpan.FromDays(1)) return $"{(int)Math.Round(abstand.TotalHours)} Std.";
        var tage = (int)Math.Round(abstand.TotalDays);
        return tage == 1 ? "1 Tag" : $"{tage} Tage";
    }
}
