using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Karteikarten_WebApp.Services;

/// <summary>Eine einzelne Meldung aus einem Feed.</summary>
public record Schlagzeile(string Titel, string Link, string Text, DateTimeOffset? Zeit);

/// <summary>
/// Liest die offiziellen RSS-/Atom-Feeds der Nachrichten- und Wissenschaftsseiten.
/// Die Seiten selbst lassen sich nicht einbetten (X-Frame-Options), deshalb zeigen wir
/// die Schlagzeilen hier und verlinken auf den Artikel beim Anbieter.
/// Zwischenspeicher für alle Besucher gemeinsam, damit die Anbieter nicht belastet werden.
/// </summary>
public static partial class NachrichtenFeeds
{
    private const double Ttl = 600;              // 10 Minuten
    private const int MaxZeichen = 240;          // Länge der Kurzbeschreibung

    private static readonly HttpClient Http = ErzeugeClient();
    private static readonly ConcurrentDictionary<string, (double Ts, List<Schlagzeile> Liste)> Cache = new();

    private static HttpClient ErzeugeClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (kompatibler Feed-Leser)");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml, text/xml");
        return c;
    }

    private static double Jetzt() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Leerraum();

    /// <summary>Holt die neuesten Meldungen eines Feeds. Leere Liste, wenn der Anbieter nicht antwortet.</summary>
    public static async Task<List<Schlagzeile>> HolenAsync(string feedUrl, int anzahl, CancellationToken ct = default)
    {
        if (Cache.TryGetValue(feedUrl, out var treffer) && Jetzt() - treffer.Ts < Ttl)
            return treffer.Liste.Take(anzahl).ToList();

        List<Schlagzeile> liste;
        try
        {
            var xml = await Http.GetStringAsync(feedUrl, ct);
            liste = Auswerten(xml);
        }
        catch (Exception)
        {
            // Anbieter nicht erreichbar: alten Stand weiterverwenden, sonst leer melden.
            return treffer.Liste is { Count: > 0 } ? treffer.Liste.Take(anzahl).ToList() : new List<Schlagzeile>();
        }

        if (liste.Count > 0)
            Cache[feedUrl] = (Jetzt(), liste);
        return liste.Take(anzahl).ToList();
    }

    /// <summary>Zerlegt RSS 2.0 und Atom. Die Namen werden ohne Namensraum verglichen.</summary>
    private static List<Schlagzeile> Auswerten(string xml)
    {
        var ergebnis = new List<Schlagzeile>();
        var dok = XDocument.Parse(xml);
        foreach (var eintrag in dok.Descendants().Where(e => e.Name.LocalName is "item" or "entry"))
        {
            var titel = Text(Kind(eintrag, "title"));
            var link = LinkLesen(eintrag);
            if (titel.Length == 0 || link.Length == 0) continue;

            var text = Text(Kind(eintrag, "description") ?? Kind(eintrag, "summary"));
            if (text.Length > MaxZeichen) text = text[..MaxZeichen].TrimEnd() + " …";

            ergebnis.Add(new Schlagzeile(titel, link, text, ZeitLesen(eintrag)));
        }
        return ergebnis;
    }

    private static XElement? Kind(XElement eltern, string name) =>
        eltern.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>RSS hat die Adresse im Elementtext, Atom im Attribut href.</summary>
    private static string LinkLesen(XElement eintrag)
    {
        foreach (var e in eintrag.Elements().Where(e => e.Name.LocalName == "link"))
        {
            var rel = (string?)e.Attribute("rel");
            if (rel is not null && rel != "alternate") continue;
            var wert = ((string?)e.Attribute("href") ?? e.Value).Trim();
            if (wert.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || wert.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return wert;
        }
        return "";
    }

    private static DateTimeOffset? ZeitLesen(XElement eintrag)
    {
        foreach (var name in new[] { "pubDate", "published", "updated", "date" })
        {
            var rohwert = Kind(eintrag, name)?.Value.Trim();
            if (string.IsNullOrEmpty(rohwert)) continue;
            if (DateTimeOffset.TryParse(rohwert, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var zeit))
                return zeit;
        }
        return null;
    }

    /// <summary>Tags entfernen, Sonderzeichen auflösen, Leerraum zusammenfassen.</summary>
    private static string Text(XElement? e)
    {
        if (e is null) return "";
        var roh = WebUtility.HtmlDecode(e.Value) ?? "";
        roh = HtmlTags().Replace(roh, " ");
        roh = WebUtility.HtmlDecode(roh) ?? "";
        return Leerraum().Replace(roh, " ").Trim();
    }
}
