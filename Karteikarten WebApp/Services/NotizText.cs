using System.Net;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Hilfen, um den HTML-Inhalt einer Notiz (aus dem Rich-Text-Editor) in reinen
/// Text umzuwandeln – z. B. für den Text-Export oder um daraus Karteikarten zu erzeugen.
/// </summary>
public static class NotizText
{
    /// <summary>Wandelt HTML in Text um und erhält dabei die Zeilenstruktur.</summary>
    public static string AlsText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";

        var text = html;
        // Zeilenumbrüche an Block-Grenzen setzen, bevor die Tags entfernt werden.
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</(p|div|li|h[1-6]|blockquote|pre|tr)>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<li[^>]*>", "• ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<hr[^>]*>", "\n――――――\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]*>", "");
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');

        var zeilen = text.Split('\n').Select(z => z.TrimEnd());
        text = string.Join("\n", zeilen);
        return Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
    }

    /// <summary>Ein aus einer Notiz erkanntes Frage-Antwort-Paar.</summary>
    public sealed record KartenPaar(string Frage, string Antwort);

    /// <summary>Unterstützte Trennzeichen für „Frage ⟶ Antwort“ pro Zeile.</summary>
    public static readonly (string Schluessel, string Zeichen, string Name)[] Trenner =
    {
        ("doppelpunkt2", "::", "Frage :: Antwort"),
        ("pfeil", "->", "Frage -> Antwort"),
        ("gleich", "=", "Frage = Antwort"),
        ("strich", " - ", "Frage - Antwort"),
        ("doppelpunkt", ":", "Frage: Antwort"),
        ("tab", "\t", "Frage [Tab] Antwort"),
    };

    /// <summary>Wählt das Trennzeichen, mit dem die meisten Karten erkannt werden (bei Gleichstand das weiter oben stehende).</summary>
    public static string TrennerErkennen(string? html)
    {
        var bester = Trenner[0].Schluessel;
        var meiste = 0;
        foreach (var t in Trenner)
        {
            var anzahl = KartenErkennen(html, t.Schluessel).Count;
            if (anzahl > meiste)
            {
                meiste = anzahl;
                bester = t.Schluessel;
            }
        }
        return bester;
    }

    /// <summary>Sucht in jeder Zeile nach dem gewählten Trennzeichen (erstes Vorkommen).</summary>
    public static List<KartenPaar> KartenErkennen(string? html, string? trennerSchluessel)
    {
        var trenner = Trenner.FirstOrDefault(t => t.Schluessel == trennerSchluessel).Zeichen ?? "::";
        var liste = new List<KartenPaar>();

        foreach (var roh in AlsText(html).Split('\n'))
        {
            var zeile = roh.Trim();
            if (zeile.StartsWith("• "))
                zeile = zeile[2..].Trim();
            if (zeile.Length == 0)
                continue;

            var pos = zeile.IndexOf(trenner, StringComparison.Ordinal);
            if (pos <= 0)
                continue;

            var frage = zeile[..pos].Trim();
            var antwort = zeile[(pos + trenner.Length)..].Trim();
            if (frage.Length == 0 || antwort.Length == 0)
                continue;

            liste.Add(new KartenPaar(
                frage.Length > 1000 ? frage[..1000] : frage,
                antwort.Length > 2000 ? antwort[..2000] : antwort));
        }

        return liste;
    }
}
