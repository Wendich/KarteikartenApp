namespace Karteikarten_WebApp.Services.Stems;

/// <summary>
/// Die Modelle, mit denen die Website einen Song in Spuren zerlegt, und die Namen der Spuren.
/// Reine Datenklasse ohne Logik: die Seite zeigt sie an, <see cref="StemAuftraege"/> rechnet damit.
/// </summary>
public static class StemModelle
{
    /// <param name="Datei">Dateiname für audio-separator (--model_filename).</param>
    /// <param name="Slug">Kurzkennung in Adressen und Formularen.</param>
    /// <param name="Kurz">Name in der Auswahl.</param>
    /// <param name="Spuren">Spuren in der Ausgabe, deutsch.</param>
    /// <param name="Hinweis">Wofür das Modell taugt.</param>
    /// <param name="Faktor">Grobe Rechenzeit im Verhältnis zur Songlänge (Erfahrungswert, nur für die Anzeige).</param>
    public record Modell(string Datei, string Slug, string Kurz, string[] Spuren, string Hinweis, double Faktor);

    /// <summary>Englische Spurnamen von audio-separator → deutsche Beschriftung.</summary>
    public static readonly Dictionary<string, string> SpurNamen = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Vocals"] = "Gesang",
        ["Instrumental"] = "Instrumental",
        ["Drums"] = "Schlagzeug",
        ["Bass"] = "Bass",
        ["Guitar"] = "Gitarre",
        ["Piano"] = "Klavier",
        ["Other"] = "Rest"
    };

    /// <summary>Die Auswahl auf der Seite. Das erste Modell ist voreingestellt.</summary>
    public static readonly Modell[] Alle =
    [
        new("model_bs_roformer_ep_317_sdr_12.9755.ckpt", "roformer", "BS-Roformer – Gesang + Instrumental",
            ["Gesang", "Instrumental"],
            "Trennt nur Gesang und Rest, das aber sehr sauber. Richtig, wenn du ein Playback oder eine reine Gesangsspur brauchst.",
            1.0),
        new("htdemucs_ft.yaml", "htdemucs-ft", "Demucs 4 feingetunt – beste Qualität",
            ["Gesang", "Schlagzeug", "Bass", "Rest"],
            "Beste Qualität der vier Demucs-Modelle. Es rechnet vier Modelle hintereinander und dauert deshalb ungefähr viermal so lange.",
            4.0),
        new("htdemucs.yaml", "htdemucs", "Demucs 4 Standard – schneller",
            ["Gesang", "Schlagzeug", "Bass", "Rest"],
            "Dieselben vier Spuren wie das feingetunte Modell, nur schneller und etwas gröber.",
            1.0),
        new("htdemucs_6s.yaml", "htdemucs-6s", "Demucs 4 mit sechs Spuren",
            ["Gesang", "Schlagzeug", "Bass", "Gitarre", "Klavier", "Rest"],
            "Sechs Spuren statt vier. Gitarre und besonders Klavier gelingen deutlich weniger zuverlässig als die vier Hauptspuren.",
            1.2),
        new("hdemucs_mmi.yaml", "hdemucs-mmi", "Demucs 3 (MMI) – älter",
            ["Gesang", "Schlagzeug", "Bass", "Rest"],
            "Das ältere Hybrid-Demucs, auf einem größeren Datensatz trainiert. Beim Bass gelegentlich angenehmer – zum Vergleichen gedacht.",
            1.0)
    ];

    /// <summary>Liefert das Modell zu einer Kennung aus dem Formular, sonst null.</summary>
    public static Modell? Finden(string? slug)
        => Alle.FirstOrDefault(m => string.Equals(m.Slug, slug, StringComparison.Ordinal));

    /// <summary>Ausgabeformate zur Auswahl: Kennung → (audio-separator-Name, Dateiendung, Beschriftung).</summary>
    public static readonly Dictionary<string, (string Name, string Endung, string Text)> Formate = new(StringComparer.Ordinal)
    {
        ["flac"] = ("FLAC", ".flac", "FLAC – verlustfrei, große Dateien"),
        ["mp3"] = ("MP3", ".mp3", "MP3 – klein, zum schnellen Anhören"),
        ["wav"] = ("WAV", ".wav", "WAV – unkomprimiert, für Schnittprogramme")
    };
}
