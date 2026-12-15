using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Positivlisten-Bereinigung für geteilte Notizen: Erlaubt werden nur die Tags, die der
/// Notiz-Editor erzeugt. Skripte, Ereignis-Attribute und fremde Links fallen weg.
/// </summary>
public static class HtmlBereinigung
{
    private static readonly HashSet<string> ErlaubteTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "b", "strong", "i", "em", "u", "s", "strike", "del", "mark", "h1", "h2", "h3", "h4",
        "ul", "ol", "li", "blockquote", "pre", "code", "a", "hr", "div", "span", "font", "sub", "sup", "img"
    };

    private static readonly HashSet<string> LeereTags = new(StringComparer.OrdinalIgnoreCase) { "br", "hr", "img" };

    /// <summary>
    /// Bildquellen: ausschließlich eigene Dateien unterhalb von /uploads. Fremde Adressen,
    /// data:-URLs und Pfade mit „..“ fallen weg – sonst könnte eine geteilte Notiz fremde
    /// Server anfunken oder auf Dateien außerhalb der Bildordner zeigen.
    /// </summary>
    private static readonly Regex BildQuelle = new(
        @"^/uploads/(karten|notizen)/[a-zA-Z0-9/_-]+\.(png|jpe?g|gif|webp|bmp)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GefaehrlicheBloecke = new(
        @"<(script|style|iframe|object|embed|svg|math|template|noscript|textarea|title)\b[\s\S]*?</\1\s*>|<!--[\s\S]*?-->",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Tag = new(
        @"<(/?)([a-zA-Z][a-zA-Z0-9]*)((?:\s+[^\s""'<>/=]+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s""'=<>`]+))?)*)\s*/?>",
        RegexOptions.Compiled);

    private static readonly Regex Attribut = new(
        @"([^\s""'<>/=]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?",
        RegexOptions.Compiled);

    private static readonly Regex Breite = new(@"^(100|[1-9]?[0-9])(\.[0-9]+)?%$", RegexOptions.Compiled);

    private static readonly Regex Farbe = new(
        @"^(#[0-9a-fA-F]{3,8}|rgba?\([\d\s.,%]+\)|[a-zA-Z]+)$", RegexOptions.Compiled);

    public static string Bereinigen(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";

        html = GefaehrlicheBloecke.Replace(html, "");
        var sb = new StringBuilder(html.Length);
        var pos = 0;
        foreach (Match m in Tag.Matches(html))
        {
            sb.Append(Text(html[pos..m.Index]));
            pos = m.Index + m.Length;

            var name = m.Groups[2].Value.ToLowerInvariant();
            if (!ErlaubteTags.Contains(name))
                continue;

            if (m.Groups[1].Value == "/")
            {
                if (!LeereTags.Contains(name))
                    sb.Append("</").Append(name).Append('>');
                continue;
            }

            sb.Append('<').Append(name).Append(Attribute(name, m.Groups[3].Value)).Append('>');
        }
        sb.Append(Text(html[pos..]));
        return sb.ToString();
    }

    private static string Text(string t) => t.Replace("<", "&lt;").Replace(">", "&gt;");

    private static string Attribute(string tag, string roh)
    {
        var sb = new StringBuilder();
        foreach (Match a in Attribut.Matches(roh))
        {
            var key = a.Groups[1].Value.ToLowerInvariant();
            var wert = WebUtility.HtmlDecode(a.Groups[2].Success ? a.Groups[2].Value
                : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value).Trim();

            switch (key)
            {
                case "href" when tag == "a" && Regex.IsMatch(wert, @"^https?://", RegexOptions.IgnoreCase):
                    sb.Append(" href=\"").Append(WebUtility.HtmlEncode(wert)).Append("\" target=\"_blank\" rel=\"noopener noreferrer nofollow\"");
                    break;
                case "src" when tag == "img" && !wert.Contains("..") && BildQuelle.IsMatch(wert):
                    sb.Append(" src=\"").Append(WebUtility.HtmlEncode(wert)).Append("\" loading=\"lazy\"");
                    break;
                case "alt" when tag == "img":
                    sb.Append(" alt=\"").Append(WebUtility.HtmlEncode(wert.Length > 200 ? wert[..200] : wert)).Append('"');
                    break;
                case "class":
                    var klassen = wert.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Where(k => k is "checkliste" or "erledigt"
                                      or "bild-klein" or "bild-mittel" or "bild-gross"
                                      or "bild-links" or "bild-mitte" or "bild-rechts").ToArray();
                    if (klassen.Length > 0)
                        sb.Append(" class=\"").Append(string.Join(' ', klassen)).Append('"');
                    break;
                case "color" when tag == "font" && Farbe.IsMatch(wert):
                    sb.Append(" color=\"").Append(WebUtility.HtmlEncode(wert)).Append('"');
                    break;
                case "style":
                    var stil = Stil(wert);
                    if (stil.Length > 0)
                        sb.Append(" style=\"").Append(WebUtility.HtmlEncode(stil)).Append('"');
                    break;
            }
        }
        return sb.ToString();
    }

    private static string Stil(string css)
    {
        var teile = new List<string>();
        foreach (var deklaration in css.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = deklaration.IndexOf(':');
            if (i < 0) continue;
            var eigenschaft = deklaration[..i].Trim().ToLowerInvariant();
            var wert = deklaration[(i + 1)..].Trim();
            if ((eigenschaft is "color" or "background-color") && Farbe.IsMatch(wert))
                teile.Add($"{eigenschaft}: {wert}");
            else if (eigenschaft == "text-align" && wert is "left" or "center" or "right" or "justify")
                teile.Add($"text-align: {wert}");
            // Breite nur in Prozent und nur im erlaubten Bereich: damit lassen sich Bilder
            // stufenlos ziehen, ohne dass jemand absurde Werte ins HTML schreiben kann.
            else if (eigenschaft == "width" && Breite.IsMatch(wert))
                teile.Add($"width: {wert}");
        }
        return string.Join("; ", teile);
    }
}
