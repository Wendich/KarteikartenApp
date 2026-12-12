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
        // Obergrenze 8, nicht hoeher: ACE-Step kappt bei der Turbo-Fassung alles darueber
        // selbst auf 8 ("infer_steps 10 exceeds maximum 8, clamping to 8"). Ein Schieber bis 20
        // haette nur laengere Wartezeit ohne jeden Unterschied im Klang versprochen.
        new("xl-turbo", "XL-Turbo (4 Mrd.)",
            "Die destillierte Fassung: 8 Rechenschritte sind das Beste, was sie kann. Auf dieser Karte etwas schneller als Echtzeit.",
            8, 1, 8, false),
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

    /// <summary>
    /// Fertige Bausteine für das Feld „Wie soll es klingen?“ – zum Anklicken statt Tippen.
    /// Name ist das kurze Schild auf dem Tag, Text landet im Feld. Mehrere lassen sich
    /// mischen; das Anklicken schaltet sie an und wieder aus (siehe wwwroot/js/liedumbau.js).
    ///
    /// Die Texte sind absichtlich Stichpunkte aus Instrument, Stimmung und Tempo: genau das,
    /// was ACE-Step aus der Beschreibung liest. Deutsch genügt, das Textmodell versteht es.
    /// Keiner der Texte darf in einem anderen enthalten sein – das Skript erkennt den
    /// eingeschalteten Tag daran, dass sein Text im Feld steht.
    /// </summary>
    public static readonly (string Name, string Text)[] Stilvorlagen =
    [
        ("Akustikgitarre",  "akustische Gitarre, warm, ruhig, nah aufgenommen"),
        ("Klavierballade",  "Klavier allein, langsam, gefühlvoll"),
        ("Streicher",       "großes Streichorchester, filmisch, weit"),
        ("Chor und Orgel",  "Kirchenorgel und Chor, feierlich, viel Hall"),
        ("Rockband",        "E-Gitarre, Bass und Schlagzeug, treibend"),
        ("Metal",           "tief gestimmte verzerrte Gitarren, doppelte Bassdrum, düster"),
        ("Punk",            "schnell, laut, roh, kurze Gitarrenakkorde"),
        ("Blues",           "Slide-Gitarre, Mundharmonika, langsamer Shuffle"),
        ("Jazz-Trio",       "Klavier, Kontrabass und Besen auf der Snare, gedämpft"),
        ("Bigband",         "Bläsersatz, Swing, schwungvoll"),
        ("Funk",            "trockener Bass, Wah-Gitarre, enger Groove"),
        ("Soul",            "Bläser, Tamburin und warme Orgel wie in den 60ern"),
        ("Reggae",          "Offbeat-Gitarre, tiefer Bass, entspannt"),
        ("Country",         "Steelgitarre, Fiddle, Lagerfeuerstimmung"),
        ("Blasmusik",       "Tuba, Trompeten und Akkordeon, zünftig"),
        ("Schlager",        "einfache Melodie, Schlagzeugmaschine, gute Laune"),
        ("HipHop-Beat",     "harte Drums, tiefe 808-Bässe, langsam"),
        ("Techno",          "Vier-Viertel-Bassdrum, Synthesizerflächen, 128 bpm"),
        ("Synthwave",       "Analogsynthesizer und Drumcomputer der 80er, neonhell"),
        ("Lo-Fi",           "verstimmtes Klavier, Knistern, langsamer Beat, verträumt"),
    ];

    // ---- gemessene Zeitrechnung -------------------------------------------------------------

    /// <summary>Einmaliges Laden der Modelle je Lauf, in Sekunden (gemessen 8–31 s DiT + 26–30 s Textteil).</summary>
    public const double LadenSekunden = 60;

    /// <summary>
    /// Laden ohne Textmodell: Coverversion und Abschnitt hängen am Ausgangslied, dafür
    /// überspringt ACE-Step das Textmodell ganz (DIRECT_CONDITIONING_TASKS in
    /// acestep/inference.py). Gemessen 7,4 s bis 22,9 s – je nachdem, ob die Modelldateien
    /// noch im Zwischenspeicher der Platte liegen. 25 s ist die obere Schranke.
    /// </summary>
    public const double LadenOhneTextSekunden = 25;

    // Umbau eines bestehenden Liedes (cover/repaint): gemessen auf dieser Karte mit
    // 8 Rechenschritten – Quelle 20 s → 21,0 s, 60 s → 37,2 s, 120 s → 61,5 s,
    // 300 s → 142,7 s Rechenzeit. Daraus je Rechenschritt 1,40 s + 0,0546 s je Sekunde
    // Musik. Deutlich billiger als ein neues Lied, weil die Phase des Textmodells wegfällt.
    // Der Grafikspeicher reicht auch für die vollen fünf Minuten (Spitze 14,79 GB von 16) –
    // aber nur mit PYTORCH_CUDA_ALLOC_CONF=expandable_segments, siehe deploy/acestep/Dockerfile.
    private const double UmbauSchrittGrund = 1.40;
    private const double UmbauSchrittJeSekunde = 0.0546;

    private const double SchrittGrund = 6.35;      // s je Rechenschritt, unabhängig von der Länge
    private const double SchrittJeSekunde = 0.0575; // s je Rechenschritt und Sekunde Musik

    /// <summary>
    /// Wie lange ein Lauf voraussichtlich dauert. Wird auf dem Reiter angezeigt und ist die
    /// Grundlage der Zeitgrenze – gerade hier soll niemand erst nach 45 Minuten erfahren,
    /// dass es zu lang war.
    /// </summary>
    public static double SchaetzungSekunden(double dauerSekunden, int schritte,
        bool mitTextmodell = true)
        => mitTextmodell
            ? LadenSekunden + schritte * (SchrittGrund + SchrittJeSekunde * dauerSekunden)
            : LadenOhneTextSekunden
              + schritte * (UmbauSchrittGrund + UmbauSchrittJeSekunde * dauerSekunden);
}
