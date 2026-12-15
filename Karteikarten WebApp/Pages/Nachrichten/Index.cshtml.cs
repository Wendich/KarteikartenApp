using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Nachrichten;

public class IndexModel : PageModel
{
    /// <summary>Eine Quelle mit Feed: erscheint als Reiter über der Meldungsliste.</summary>
    /// <param name="Gruppe">„Nachrichten“ oder „Wissenschaft“ – bestimmt die Reiterzeile.</param>
    public record Quelle(string Slug, string Name, string Feed, string Seite, string Text, string Gruppe);

    public const string Nachrichten = "Nachrichten";
    public const string Wissenschaft = "Wissenschaft";

    /// <summary>Reihenfolge der Reiter. Erste Nachrichtenquelle ist die Voreinstellung.</summary>
    public static readonly Quelle[] Alle =
    {
        new("tagesschau", "tagesschau", "https://www.tagesschau.de/infoservices/alle-meldungen-100~rss2.xml",
            "https://www.tagesschau.de/archiv/allemeldungen",
            "Alle Meldungen von ARD-aktuell, neueste zuerst.", Nachrichten),
        new("zdfheute", "ZDFheute", "https://www.zdf.de/rss/zdf/nachrichten",
            "https://www.zdfheute.de/",
            "Nachrichten des ZDF.", Nachrichten),
        new("dlf", "Deutschlandfunk", "https://www.deutschlandfunk.de/nachrichten-100.rss",
            "https://www.deutschlandfunk.de/nachrichten-100.html",
            "Nachrichtenlage im Stundentakt, sachlich und knapp.", Nachrichten),
        new("dw", "DW", "https://rss.dw.com/xml/rss-de-all",
            "https://www.dw.com/de/",
            "Deutsche Welle: Weltnachrichten und Blick von außen auf Deutschland.", Nachrichten),
        new("nzz", "NZZ", "https://www.nzz.ch/recent.rss",
            "https://www.nzz.ch/",
            "Neue Zürcher Zeitung, Schweizer Sicht auf Europa (Artikel teils kostenpflichtig).", Nachrichten),

        new("spektrum", "Spektrum", "https://www.spektrum.de/alias/rss/spektrum-de-rss-feed/996406",
            "https://www.spektrum.de/",
            "Spektrum der Wissenschaft: Forschung aus allen Fachgebieten, gründlich erklärt.", Wissenschaft),
        new("wissenschaft-de", "wissenschaft.de", "https://www.wissenschaft.de/feed/",
            "https://www.wissenschaft.de/",
            "Neue Forschungsergebnisse, verständlich zusammengefasst (bild der wissenschaft).", Wissenschaft),
        new("scinexx", "scinexx", "https://www.scinexx.de/feed/",
            "https://www.scinexx.de/",
            "Wissensmagazin: Entdeckungen aus Natur, Technik und Weltraum.", Wissenschaft),
        new("ingenieur", "ingenieur.de", "https://www.ingenieur.de/feed/",
            "https://www.ingenieur.de/",
            "Technik und Erfindungen: neue Werkstoffe, Energie, Fahrzeuge, Patente (VDI).", Wissenschaft),
        new("trends", "Trends der Zukunft", "https://www.trendsderzukunft.de/feed/",
            "https://www.trendsderzukunft.de/",
            "Erfindungen und Neuerungen, von denen man noch wenig gehört hat.", Wissenschaft),
        new("heise", "heise online", "https://www.heise.de/rss/heise-atom.xml",
            "https://www.heise.de/",
            "Computer, Internet und Digitalpolitik – ausführlich und kritisch.", Wissenschaft),
        new("golem", "Golem.de", "https://www.golem.de/rss.php?feed=RSS2.0",
            "https://www.golem.de/",
            "IT-Nachrichten für Technikinteressierte.", Wissenschaft),
    };

    /// <summary>Läuft als Video- oder Radiostream direkt beim Anbieter, ohne Konto.</summary>
    public record Stream(string Symbol, string Name, string Url, string Text);

    public static readonly Stream[] Streams =
    {
        new("📺", "tagesschau24", "https://www.tagesschau.de/multimedia/livestreams",
            "Der Nachrichtenkanal der ARD rund um die Uhr, dazu alle Sendungen zum Nachsehen."),
        new("📺", "ZDFheute live", "https://www.zdfheute.de/video/zdfheute-live",
            "Nachrichtenstream des ZDF: aktuelle Lage und Einordnung durch Korrespondenten."),
        new("📻", "Deutschlandfunk", "https://www.deutschlandfunk.de/livestream-100.html",
            "Werbefreies Nachrichtenradio zum Mithören."),
    };

    /// <summary>Gewählter Reiter aus der Adresse (?quelle=…); leer = erste Quelle.</summary>
    [BindProperty(Name = "quelle", SupportsGet = true)]
    public string? Gewaehlt { get; set; }

    public Quelle Aktuell { get; private set; } = Alle[0];

    /// <summary>Nachbarn im Wischband oben („Infasivview“); laeuft am Ende wieder vorn weiter.</summary>
    public Quelle Vorherige { get; private set; } = Alle[^1];
    public Quelle Naechste { get; private set; } = Alle[1];

    public IReadOnlyList<Schlagzeile> Meldungen { get; private set; } = Array.Empty<Schlagzeile>();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(Gewaehlt))
        {
            var quelle = Alle.FirstOrDefault(q => q.Slug == Gewaehlt);
            if (quelle is null) return NotFound();
            Aktuell = quelle;
        }

        var stelle = Array.IndexOf(Alle, Aktuell);
        Vorherige = Alle[(stelle - 1 + Alle.Length) % Alle.Length];
        Naechste = Alle[(stelle + 1) % Alle.Length];

        Meldungen = await NachrichtenFeeds.HolenAsync(Aktuell.Feed, 30, ct);
        return Page();
    }
}
