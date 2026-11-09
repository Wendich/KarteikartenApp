namespace Karteikarten_WebApp.Models;

/// <summary>
/// Lern-Gruppen für Karteikarten: Neu → Gesehen → Gelernt → Geläufig → Verstanden.
/// Die Gruppe wird direkt aus der Leitner-Box (1–5) abgeleitet. So steuert das
/// Einsortieren in eine Gruppe automatisch auch das Wiederholungsintervall mit –
/// es gibt keinen zweiten, widersprüchlichen Zustand.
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

    /// <summary>Tage bis zur nächsten Fälligkeit je Gruppe (1 = sofort, 5 = 14 Tage).</summary>
    public static int TageFuerBox(int box) => BoxKlammern(box) switch
    {
        1 => 0,
        2 => 1,
        3 => 3,
        4 => 7,
        _ => 14
    };

    public enum Bewertung { Nochmal = 1, Schwer = 2, Gut = 3, Leicht = 4 }

    /// <summary>Neue Box und Wartezeit bis zur nächsten Wiederholung nach einer Selbstbewertung.</summary>
    public static (int Box, TimeSpan Abstand) Bewerten(int box, Bewertung bewertung)
    {
        box = BoxKlammern(box);
        switch (bewertung)
        {
            case Bewertung.Nochmal:
                return (1, TimeSpan.Zero);
            case Bewertung.Schwer:
                return (box, box == 1 ? TimeSpan.FromMinutes(10) : TimeSpan.FromDays(TageFuerBox(box)) / 2);
            case Bewertung.Gut:
            {
                var neu = BoxKlammern(box + 1);
                return (neu, TimeSpan.FromDays(TageFuerBox(neu)));
            }
            default:
            {
                var neu = BoxKlammern(box + 2);
                return (neu, TimeSpan.FromDays(Math.Max(TageFuerBox(neu), 4)));
            }
        }
    }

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
