namespace Karteikarten_WebApp.Services.Sprachausgabe;

/// <summary>
/// Die Stimmen, mit denen der Server vorliest – eine je Sprache, die eine Karteikarte kennt
/// (<see cref="Models.Karte.SpracheVorne"/>: de, en, es, fr).
///
/// Reine Datenklasse ohne Logik: <see cref="Sprachausgabe"/> rechnet damit, die Seite zeigt
/// höchstens den Namen an. Die Dateinamen müssen zu deploy/piper/einrichten.sh passen –
/// steht hier eine Stimme, die das Skript nicht herunterlädt, meldet der Dienst sich als
/// nicht einsatzbereit und die Seite liest wieder mit der Browserstimme vor.
/// </summary>
public static class Stimmen
{
    /// <param name="Sprache">Sprachkürzel wie in den Sprachfeldern der Karte (de, en, es, fr).</param>
    /// <param name="Datei">Name der Stimme ohne Endung; die Dateien heißen Datei.onnx und Datei.onnx.json.</param>
    /// <param name="Name">Was ein Mensch dazu sagt.</param>
    public record Stimme(string Sprache, string Datei, string Name);

    /// <summary>
    /// Alle eingerichteten Stimmen. Die erste ist die Rückfallstimme: Sie spricht alles,
    /// wofür keine eigene Stimme da ist, und die Website ist deutsch.
    ///
    /// Die Auswahl ist die jeweils beste Stufe („high“, sonst „medium“), die es bei Piper für
    /// die Sprache gibt – zusammen rund 340 MB. Mehr Stufen gäbe es nicht: Deutsch und
    /// Englisch haben „high“, Spanisch und Französisch hören bei „medium“ auf.
    /// </summary>
    public static readonly Stimme[] Alle =
    [
        new("de", "de_DE-thorsten-high", "Thorsten (Deutsch)"),
        new("en", "en_US-lessac-high", "Lessac (Englisch)"),
        new("es", "es_ES-davefx-medium", "DaveFX (Spanisch)"),
        new("fr", "fr_FR-siwis-medium", "Siwis (Französisch)")
    ];

    /// <summary>Die Stimme, die spricht, wenn die Sprache unbekannt oder „auto“ ist.</summary>
    public static Stimme Rueckfall => Alle[0];

    /// <summary>
    /// Passende Stimme zu einem Sprachkürzel. Nimmt „de“ ebenso wie „de-DE“ oder „DE“,
    /// und gibt bei allem Unbekannten (auch bei „auto“ und leer) die Rückfallstimme.
    /// </summary>
    public static Stimme Fuer(string? sprache)
    {
        var kurz = (sprache ?? "").Trim();
        if (kurz.Length >= 2)
        {
            kurz = kurz[..2].ToLowerInvariant();
            foreach (var stimme in Alle)
                if (stimme.Sprache == kurz)
                    return stimme;
        }
        return Rueckfall;
    }
}
