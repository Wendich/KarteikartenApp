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
        "ul", "ol", "li", "blockquote", "pre", "code", "a", "hr", "div", "span", "font", "sub", "sup"
    };

    private static readonly HashSet<string> LeereTags = new(StringComparer.OrdinalIgnoreCase) { "br", "hr" };

    private static readonly Regex GefaehrlicheBloecke = new(
        @"<(script|style|iframe|object|embed|svg|math|template|noscript|textarea|title)\b[\s\S]*?</\1\s*>|<!--[\s\S]*?-->",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Tag = new(
        @"<(/?)([a-zA-Z][a-zA-Z0-9]*)((?:\s+[^\s""'<>/=]+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s""'=<>`]+))?)*)\s*/?>",
        RegexOptions.Compiled);

    private static readonly Regex Attribut = new(
        @"([^\s""'<>/=]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?",
        RegexOptions.Compiled);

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
                case "class":
                    var klassen = wert.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Where(k => k is "checkliste" or "erledigt").ToArray();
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
        }
        return string.Join("; ", teile);
    }
}
