namespace Karteikarten_WebApp.Services.Noten;

/// <summary>
/// Die Auswahlmöglichkeiten des Reiters „Noten erkennen“. Reine Datenklasse ohne Logik:
/// die Seite zeigt sie an, <see cref="NotenAuftraege"/> rechnet damit.
/// </summary>
public static class NotenVorgaben
{
    /// <param name="Slug">Kurzkennung im Formular.</param>
    /// <param name="Name">Name in der Auswahl.</param>
    /// <param name="Tiefste">Tiefster erlaubter Ton in Hertz, null = keine Grenze.</param>
    /// <param name="Hoechste">Höchster erlaubter Ton in Hertz, null = keine Grenze.</param>
    /// <param name="Hinweis">Wofür die Vorgabe gedacht ist.</param>
    public record Tonumfang(string Slug, string Name, double? Tiefste, double? Hoechste, string Hinweis);

    /// <summary>
    /// Der Tonumfang grenzt ein, welche Töne überhaupt in der MIDI-Datei landen dürfen. Das ist
    /// der wirksamste Hebel gegen Unsinn: Ein Klavierstück hat keine Töne unter A0, und eine
    /// Gesangsspur hat keine unter etwa 80 Hz – alles darunter ist Rauschen oder Bass, der aus
    /// einer anderen Spur durchklingt. Die Grenzen sind die üblichen Tonumfänge der Instrumente.
    /// </summary>
    public static readonly Tonumfang[] Umfaenge =
    [
        new("alle", "Alles aufnehmen", null, null,
            "Keine Grenze. Richtig, wenn du nicht weißt, was in der Aufnahme steckt – findet aber auch Töne, die keine sind."),
        new("klavier", "Klavier (A0–C8)", 27.5, 4186.0,
            "Der Umfang einer Klaviatur. Gute erste Wahl für Klavier, Keyboard und ganze Lieder."),
        new("gesang", "Gesang (E2–C6)", 82.0, 1046.5,
            "Menschliche Singstimmen. Passt zur Gesangsspur aus der Rhythmus-Separierung."),
        new("bass", "Bass (E1–G3)", 41.2, 196.0,
            "Bassgitarre und Kontrabass. Schneidet alles Hohe ab."),
        new("gitarre", "Gitarre (E2–E6)", 82.0, 1318.5,
            "Gitarre und ähnliche Zupfinstrumente.")
    ];

    /// <summary>Die Vorgabe zu einer Kennung, oder die erste (keine Grenze).</summary>
    public static Tonumfang Finden(string? slug)
        => Umfaenge.FirstOrDefault(u => u.Slug == slug) ?? Umfaenge[0];

    /// <summary>
    /// Was die Seite als Regler anbietet, mit den Vorgaben von Basic Pitch selbst.
    /// Höhere Werte bedeuten weniger, dafür sicherere Noten.
    /// </summary>
    public const double AnschlagVorgabe = 0.5;
    public const double TonschwelleVorgabe = 0.3;
    public const double MindestlaengeVorgabe = 127.7;
}
