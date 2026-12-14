using System.Security.Cryptography;
using System.Text;

namespace Karteikarten_WebApp.Services.Semantik;

/// <summary>
/// Legt fest, welcher Text einer Karte oder Notiz eingebettet wird – und damit, was die Suche
/// überhaupt finden kann.
///
/// Warum eine eigene Klasse: Der Hintergrunddienst rechnet die Vektoren, die Suchseite zeigt
/// die Treffer. Beide müssen sich über denselben Text einig sein, sonst stimmt der
/// Änderungs-Hash nicht mehr und es würde ewig neu gerechnet.
/// </summary>
public static class SemantikTexte
{
    /// <summary>Kennung für Karteikarten in <see cref="Models.Einbettung.Art"/>.</summary>
    public const string ArtKarte = "karte";

    /// <summary>Kennung für Notizen.</summary>
    public const string ArtNotiz = "notiz";

    /// <summary>
    /// Höchstlänge des eingebetteten Textes. Das Modell fasst ohnehin nur rund 512 Wortstücke;
    /// alles darüber hinaus würde abgeschnitten, ohne etwas zu verbessern.
    /// </summary>
    public const int HoechstZeichen = 1500;

    /// <summary>Beide Seiten einer Karte – gesucht werden darf nach Frage wie nach Antwort.</summary>
    public static string VonKarte(string? vorderseite, string? rueckseite)
        => Kuerzen(((vorderseite ?? "") + "\n" + (rueckseite ?? "")).Trim());

    /// <summary>Titel, Schlagwörter und Textanfang einer Notiz.</summary>
    public static string VonNotiz(string? titel, string? tags, string? inhaltHtml)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(titel))
            text.Append(titel.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(tags))
            text.Append(tags.Trim()).Append('\n');
        text.Append(NotizText.AlsText(inhaltHtml));
        return Kuerzen(text.ToString().Trim());
    }

    private static string Kuerzen(string text)
        => text.Length > HoechstZeichen ? text[..HoechstZeichen] : text;

    /// <summary>
    /// Prüfsumme des eingebetteten Textes. Ändert sich der Text, ändert sich der Hash und der
    /// Hintergrunddienst rechnet die Zeile neu.
    /// </summary>
    public static string Pruefsumme(string text)
        => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
