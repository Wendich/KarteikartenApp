namespace Karteikarten_WebApp.Services.Musik;

/// <summary>
/// Die Modelle und Grenzen der Musikerzeugung (ACE-Step 1.5 XL auf der Radeon VII).
///
/// Die Zeitangaben sind gemessen, nicht geschätzt: auf dieser Karte (gfx906, 16 GB,
/// bfloat16, ohne Quantisierung) brauchte XL-Turbo mit 8 Rechenschritten
/// 78,5 s für 60 s Musik und 133,6 s für 180 s Musik. Daraus folgt die Zeit
/// je Rechenschritt ziemlich genau als 6,35 s + 0,0575 s je Sekunde Musik;
/// dazu kommt einmalig etwa eine Minute für das Laden der Modelle.
/// </summary>
public static class MusikModelle
{
    /// <param name="Slug">Kurzname in Adressen und im Auftrag (siehe deploy/acestep/erzeugen.py).</param>
    /// <param name="Name">Was auf dem Reiter steht.</param>
    /// <param name="Beschreibung">Ein Satz zur Wahl.</param>
    /// <param name="SchritteVorgabe">Vorgabe für die Rechenschritte.</param>
    /// <param name="SchritteMax">Obergrenze der Rechenschritte.</param>
    public sealed record Modell(string Slug, string Name, string Beschreibung,
        int SchritteVorgabe, int SchritteMin, int SchritteMax, bool Fuehrung);

    /// <summary>
    /// Nur XL-Turbo ist eingerichtet. Die anderen beiden XL-Fassungen können dasselbe
    /// Abbild laden, brauchen aber 32–64 statt 8 Rechenschritte – auf dieser Karte wären
    /// das für ein Lied von vier Minuten über eine Stunde. Sie stehen hier, damit die
    /// Auswahl später nur noch Modelldateien braucht, und sind bis dahin ausgeblendet.
    /// </summary>
    public static readonly Modell[] Alle =
    [
        new("xl-turbo", "XL-Turbo (4 Mrd.)",
            "Die destillierte Fassung: 8 Rechenschritte reichen. Auf dieser Karte etwas schneller als Echtzeit.",
            8, 1, 20, false),
    ];

    /// <summary>Weitere Fassungen, die das Abbild kennt, aber noch nicht geladen sind.</summary>
    public static readonly Modell[] Spaeter =
    [
        new("xl-base", "XL-Basis (4 Mrd.)",
            "Die unverkürzte Fassung mit Führungsstärke. Braucht 32–64 Rechenschritte und damit ein Vielfaches der Zeit.",
            48, 8, 200, true),
        new("xl-sft", "XL-Nachtrainiert (4 Mrd.)",
            "Wie die Basis, auf Gesang nachtrainiert. Ebenfalls 32–64 Rechenschritte.",
            48, 8, 200, true),
    ];

    public static Modell? Finden(string? slug)
        => Alle.FirstOrDefault(m => m.Slug == slug);

    /// <summary>Die anbietbaren Dateiformate: klein zum Anhören, verlustfrei zum Weiterarbeiten.</summary>
    public static readonly (string Slug, string Name, string Hinweis)[] Formate =
    [
        ("mp3", "MP3", "klein, spielt überall"),
        ("flac", "FLAC", "verlustfrei, etwa zehnmal so groß"),
        ("wav", "WAV", "unkomprimiert, für openDAW und Schnittprogramme"),
    ];

    /// <summary>Sprache des Gesangs – ACE-Step singt den Text in dieser Sprache.</summary>
    public static readonly (string Slug, string Name)[] Sprachen =
    [
        ("de", "Deutsch"), ("en", "Englisch"), ("es", "Spanisch"), ("fr", "Französisch"),
        ("it", "Italienisch"), ("ja", "Japanisch"), ("ko", "Koreanisch"), ("zh", "Chinesisch"),
    ];

    // ---- gemessene Zeitrechnung -------------------------------------------------------------

    /// <summary>Einmaliges Laden der Modelle je Lauf, in Sekunden (gemessen 8–31 s DiT + 26–30 s Textteil).</summary>
    public const double LadenSekunden = 60;

    private const double SchrittGrund = 6.35;      // s je Rechenschritt, unabhängig von der Länge
    private const double SchrittJeSekunde = 0.0575; // s je Rechenschritt und Sekunde Musik

    /// <summary>
    /// Wie lange ein Lauf voraussichtlich dauert. Wird auf dem Reiter angezeigt und ist die
    /// Grundlage der Zeitgrenze – gerade hier soll niemand erst nach 45 Minuten erfahren,
    /// dass es zu lang war.
    /// </summary>
    public static double SchaetzungSekunden(double dauerSekunden, int schritte)
        => LadenSekunden + schritte * (SchrittGrund + SchrittJeSekunde * dauerSekunden);
}
