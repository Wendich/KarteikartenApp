namespace Karteikarten_WebApp.Models;

/// <summary>
/// Vollständige Modellauswahl für den AI-Chat – inklusive der Claude-5.x-Varianten
/// sowie gebräuchlicher OpenAI-Modelle – und die verfügbaren Chat-Parameter.
/// </summary>
public static class AiModellKatalog
{
    /// <summary>Claude-Modelle der aktuellen Generation (5.5- und 5.0-Reihe).</summary>
    public static readonly string[] Claude =
    {
        "claude-opus-5-5",
        "claude-sonnet-5-5",
        "claude-haiku-5-5",
        "claude-fable-5-1",
        "claude-opus-5",
        "claude-sonnet-5",
        "claude-fable-5",
    };

    /// <summary>Gebräuchliche OpenAI-Modelle.</summary>
    public static readonly string[] OpenAi =
    {
        "gpt-5",
        "gpt-5-mini",
        "gpt-5-nano",
        "gpt-4o",
        "gpt-4o-mini",
        "gpt-4.1",
        "gpt-4.1-mini",
        "gpt-4.1-nano",
        "o4-mini",
        "o3",
        "o3-mini",
        "o1",
        "o1-mini",
    };

    /// <summary>Stufen des Denkaufwands (Thinking Effort) inkl. Anzeige.</summary>
    public static readonly (string Wert, string Name, string Beschreibung)[] DenkStufen =
    {
        ("aus",     "Aus",     "Kein zusätzliches Nachdenken – schnellste Antwort"),
        ("minimal", "Minimal", "Sehr kurzes Nachdenken"),
        ("niedrig", "Niedrig", "Kurzes Nachdenken"),
        ("mittel",  "Mittel",  "Ausgewogen zwischen Tempo und Gründlichkeit"),
        ("hoch",    "Hoch",    "Gründliches Nachdenken bei schwierigen Fragen"),
        ("maximal", "Maximal", "Maximale Denkzeit – langsam, aber am gründlichsten"),
    };

    /// <summary>Auswahl für die maximale Antwortlänge (Tokens).</summary>
    public static readonly int[] MaxTokensStufen = { 1024, 2048, 4096, 8192, 16000, 32000 };

    /// <summary>Auswahl, wie viele der letzten Nachrichten mitgeschickt werden (0 = alle).</summary>
    public static readonly int[] VerlaufStufen = { 0, 4, 10, 20, 50 };

    /// <summary>Anzeigename einer Denkstufe.</summary>
    public static string DenkStufeName(string? wert)
        => DenkStufen.FirstOrDefault(s => s.Wert == wert).Name ?? "Aus";

    /// <summary>Nur bekannte Denkstufen zulassen.</summary>
    public static string DenkStufeBereinigen(string? wert)
        => DenkStufen.Any(s => s.Wert == wert) ? wert! : "aus";
}
