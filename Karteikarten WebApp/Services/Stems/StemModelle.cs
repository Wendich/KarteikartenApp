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
    /// <param name="Faktor">
    /// Rechenzeit im Verhältnis zur Spielzeit des Liedes, auf diesem Server gemessen (CPU, 16 Kerne).
    /// Danach richtet sich, was die Seite ankündigt und welche Länge die Zeitgrenze noch zulässt –
    /// nicht die Anzahl der Durchgänge, dafür ist <paramref name="Durchgaenge"/> da.
    /// </param>
    /// <param name="Durchgaenge">
    /// Wie oft das Programm seinen Fortschrittsbalken von vorn beginnt. Nur das feingetunte Demucs
    /// rechnet vier Modelle hintereinander; alle anderen laufen einmal durch.
    /// </param>
    public record Modell(string Datei, string Slug, string Kurz, string[] Spuren, string Hinweis,
        double Faktor, int Durchgaenge = 1);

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

    /// <summary>
    /// Die Auswahl auf der Seite. Das erste Modell ist voreingestellt.
    ///
    /// Faktor und Durchgaenge sind am 10.12.2026 auf diesem Server gemessen, nicht geschätzt:
    /// 30 Sekunden Testaudio, reine CPU, 16 Threads auf 16 Kernen eines NUMA-Knotens.
    /// Gemessene Wanduhr – Demucs 3 MMI 18,1 s · Demucs 4 Standard 22,2 s · sechs Spuren 22,6 s ·
    /// Demucs 4 feingetunt 72,0 s · BS-Roformer 251 s (auf 24 s Audio).
    /// Mehr Kerne bringen nichts: dasselbe feingetunte Demucs braucht mit 48 Threads auf 48 Kernen
    /// 81,6 s statt 72,0 s – dreifache CPU, 13 Prozent mehr Zeit.
    /// </summary>
    public static readonly Modell[] Alle =
    [
        new("model_bs_roformer_ep_317_sdr_12.9755.ckpt", "roformer", "BS-Roformer – Gesang + Instrumental",
            ["Gesang", "Instrumental"],
            "Trennt nur Gesang und Rest, das aber sehr sauber. Richtig, wenn du ein Playback oder eine reine Gesangsspur brauchst. Mit Abstand das langsamste Modell hier.",
            10.5),
        new("htdemucs_ft.yaml", "htdemucs-ft", "Demucs 4 feingetunt – beste Qualität",
            ["Gesang", "Schlagzeug", "Bass", "Rest"],
            "Beste Qualität der vier Demucs-Modelle. Es rechnet vier Modelle hintereinander und dauert deshalb ungefähr dreimal so lange wie das Standardmodell.",
            2.4, Durchgaenge: 8),
        new("htdemucs.yaml", "htdemucs", "Demucs 4 Standard – schneller",
            ["Gesang", "Schlagzeug", "Bass", "Rest"],
            "Dieselben vier Spuren wie das feingetunte Modell, nur schneller und etwas gröber.",
            0.8, Durchgaenge: 2),
        new("htdemucs_6s.yaml", "htdemucs-6s", "Demucs 4 mit sechs Spuren",
            ["Gesang", "Schlagzeug", "Bass", "Gitarre", "Klavier", "Rest"],
            "Sechs Spuren statt vier. Gitarre und besonders Klavier gelingen deutlich weniger zuverlässig als die vier Hauptspuren.",
            0.8, Durchgaenge: 2),
        new("hdemucs_mmi.yaml", "hdemucs-mmi", "Demucs 3 (MMI) – älter",
            ["Gesang", "Schlagzeug", "Bass", "Rest"],
            "Das ältere Hybrid-Demucs, auf einem größeren Datensatz trainiert. Beim Bass gelegentlich angenehmer – zum Vergleichen gedacht.",
            0.7, Durchgaenge: 2)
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
