using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Nachrichten;

public class IndexModel : PageModel
{
    /// <summary>Woher die Meldungen kommen: aus einem Feed oder aus einer Nachrichten-Sitemap.</summary>
    public enum Feedart
    {
        /// <summary>Gewöhnlicher RSS- oder Atom-Feed.</summary>
        Feed,
        /// <summary>Nachrichten-Sitemap für Suchmaschinen – für Anbieter ohne Feed (Digg).</summary>
        Karte
    }

    /// <summary>Eine Quelle mit Feed: erscheint als Reiter über der Meldungsliste.</summary>
    /// <param name="Gruppe">Nachrichten, Wissenschaft, International, Film oder Finanzen – steht klein unter dem Namen.</param>
    /// <param name="Art">Feed oder Nachrichten-Sitemap.</param>
    /// <param name="Thema">Nur bei der Sitemap: der Abschnitt in der Adresse, leer = alle Abschnitte.</param>
    /// <param name="Kennung">
    /// Nur wenn der Anbieter die uebliche Kennung abweist: eigene Kennung fuer diesen Feed.
    /// Leer bedeutet die Standardkennung des Dienstes.
    /// </param>
    public record Quelle(string Slug, string Name, string Feed, string Seite, string Text, string Gruppe,
        Feedart Art = Feedart.Feed, string Thema = "", string Kennung = "");

    public const string Nachrichten = "Nachrichten";
    public const string Wissenschaft = "Wissenschaft";
    public const string Software = "Software";
    public const string International = "International";
    public const string Film = "Film";
    public const string Finanzen = "Finanzen";

    /// <summary>
    /// Digg hat keinen Feed, veröffentlicht aber eine Nachrichten-Sitemap mit allen Abschnitten.
    /// Alle Digg-Reiter lesen dieselbe Karte; geladen wird sie dadurch nur einmal.
    /// </summary>
    private const string DiggKarte = "https://digg.com/news-sitemap.xml";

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

        // Software: Beitraege der Form „Programm X – und das kann es“. Geprueft am 16.12.2026;
        // die Kategorie-Feeds sind Absicht, die Hauptfeeds dieser Seiten waeren viel breiter.
        new("caschy", "Caschys Blog", "https://stadt-bremerhaven.de/category/software-co/feed/",
            "https://stadt-bremerhaven.de/category/software-co/",
            "Rubrik „Software & Co“: die dichteste deutsche Quelle für „App X kann jetzt Y“. "
            + "Voller Artikeltext im Feed, dafür 15–20 Beiträge am Tag.", Software),
        new("deskmodder", "Deskmodder", "https://www.deskmodder.de/blog/category/software/feed/",
            "https://www.deskmodder.de/blog/category/software/",
            "Rubrik „Software & Updates“: Windows-Programme und neue Programmstände, sachlich und "
            + "tagesaktuell. Nur Anrisstext.", Software),
        new("linuxnews", "LinuxNews.de", "https://linuxnews.de/feed/",
            "https://linuxnews.de/",
            "Deutschsprachige Linux-Nachrichten; etwa die Hälfte sind echte Programmvorstellungen. "
            + "Nur Anrisstext.", Software),
        new("gnulinux-ch", "GNU/Linux.ch", "https://gnulinux.ch/rss.xml",
            "https://gnulinux.ch/",
            "Ruhige Schweizer Quelle, stellt einzelne Linux-Programme ausführlich vor. "
            + "Wenige Beiträge, nur Anrisstext.", Software),
        new("itsfoss", "It's FOSS", "https://feed.itsfoss.com/",
            "https://itsfoss.com/",
            "Englisch. Die beste Quelle für quelloffene Programme am Linux-Schreibtisch, mit "
            + "Funktionslisten. Voller Artikeltext im Feed.", Software, Feedart.Feed, "",
            NachrichtenFeeds.KennungOhneBrowser),
        new("linuxlinks", "LinuxLinks", "https://www.linuxlinks.com/category/reviews/feed/",
            "https://www.linuxlinks.com/category/reviews/",
            "Englisch. Je Beitrag ein Programm, die Funktion steht schon im Titel. "
            + "Eine Programmdatenbank in Feedform.", Software),
        new("alternativeto", "AlternativeTo", "https://alternativeto.net/feeds/news/",
            "https://alternativeto.net/news/",
            "Englisch. Programm- und Versionsmeldungen für alle Systeme, jeweils mit "
            + "Funktionsbeschreibung – faktisch Volltext.", Software),
        new("portableapps", "PortableApps", "https://portableapps.com/node/feed",
            "https://portableapps.com/apps",
            "Englisch. Windows-Programme zum Mitnehmen: jede Veröffentlichung mit Kurzbeschreibung "
            + "und Änderungsprotokoll.", Software),
        new("flathub", "Flathub", "https://flathub.org/api/v2/feed/new",
            "https://flathub.org/apps/collection/recently-added",
            "Englisch. Neu eingetragene Linux-Programme mit vollständiger Funktionsbeschreibung, "
            + "Lizenz und Version.", Software),
        new("openalternative", "OpenAlternative", "https://openalternative.co/rss.xml",
            "https://openalternative.co/",
            "Englisch. Eine quelloffene Anwendung je Eintrag mit ein bis drei Sätzen Funktion – "
            + "auch ältere, bewährte Programme.", Software),
        new("selfhst", "selfh.st", "https://selfh.st/rss/",
            "https://selfh.st/",
            "Englisch. „Self-Host Weekly“, freitags: der beste Wochenüberblick über selbst "
            + "betreibbare Software. Voller Text im Feed.", Software),
        new("chippin", "chipp.in", "https://chipp.in/feed/",
            "https://chipp.in/",
            "Englisch. Martin Brinkmann, Gründer von gHacks, schreibt hier weiter über Windows, "
            + "Datenschutz und freie Software. Voller Text, zwei bis drei Beiträge je Woche.", Software),

        new("hackernews", "Hacker News", "https://news.ycombinator.com/rss",
            "https://news.ycombinator.com/",
            "Englisch. Die Startseite von Hacker News: Technik, Forschung und Gründungen, "
            + "von den Lesern selbst nach vorn gewählt. Unter dem Titel steht, woher der Artikel stammt.",
            International),

        new("digg", "Digg", DiggKarte, "https://digg.com/",
            "Englisch. Alle Abschnitte von Digg zusammen, neueste zuerst.", International, Feedart.Karte),
        new("digg-ai", "Digg KI", DiggKarte, "https://digg.com/ai",
            "Englisch. Digg-Abschnitt „AI“: künstliche Intelligenz.", International, Feedart.Karte, "ai"),
        new("digg-tech", "Digg Technik", DiggKarte, "https://digg.com/tech",
            "Englisch. Digg-Abschnitt „Tech“: Technik und Internet.", International, Feedart.Karte, "tech"),
        new("digg-welt", "Digg Welt", DiggKarte, "https://digg.com/world-business",
            "Englisch. Digg-Abschnitt „World & Business“: Weltlage und Wirtschaft.", International, Feedart.Karte,
            "world-business"),
        new("digg-wissenschaft", "Digg Wissenschaft", DiggKarte, "https://digg.com/science",
            "Englisch. Digg-Abschnitt „Science“: Forschung und Weltraum.", International, Feedart.Karte, "science"),
        new("digg-gaming", "Digg Spiele", DiggKarte, "https://digg.com/gaming",
            "Englisch. Digg-Abschnitt „Gaming“: Computer- und Videospiele.", International, Feedart.Karte, "gaming"),
        new("digg-unterhaltung", "Digg Unterhaltung", DiggKarte, "https://digg.com/entertainment",
            "Englisch. Digg-Abschnitt „Entertainment“: Film, Fernsehen und Musik, auch Promi-Meldungen.",
            International, Feedart.Karte, "entertainment"),
        new("digg-sport", "Digg Sport", DiggKarte, "https://digg.com/sports",
            "Englisch. Digg-Abschnitt „Sports“.", International, Feedart.Karte, "sports"),

        new("moviepilot", "Moviepilot", "https://www.moviepilot.de/news.rss",
            "https://www.moviepilot.de/news",
            "Nachrichten zu Kinofilmen und Serien: Starttermine, Besetzungen, Trailer.", Film),
        new("quotenmeter", "Quotenmeter", "https://www.quotenmeter.de/xml/kino.rss",
            "https://www.quotenmeter.de/kino",
            "Kino-Nachrichten: Einspielergebnisse, Preisverleihungen, Branche. Ohne Zeitangabe im Feed, "
            + "neueste Meldung steht oben.", Film),
        new("filmdienst", "Filmdienst", "https://www.filmdienst.de/rss/aktuelle-kinokritiken",
            "https://www.filmdienst.de/kinokritiken",
            "Besprechungen der aktuellen Kinostarts, ausführlich und ohne Werbeton.", Film),

        new("tagesschau-wirtschaft", "tagesschau Wirtschaft",
            "https://www.tagesschau.de/wirtschaft/index~rss2.xml",
            "https://www.tagesschau.de/wirtschaft",
            "Wirtschaft und Börse bei ARD-aktuell: Lage, Zahlen und was dahintersteckt.", Finanzen),
        new("faz-finanzen", "FAZ Finanzen", "https://www.faz.net/rss/aktuell/finanzen/",
            "https://www.faz.net/aktuell/finanzen/",
            "Finanzteil der Frankfurter Allgemeinen: Märkte, Geldanlage, Unternehmen "
            + "(Artikel teils kostenpflichtig).", Finanzen),
        new("ntv-wirtschaft", "n-tv Wirtschaft", "https://www.n-tv.de/wirtschaft/rss",
            "https://www.n-tv.de/wirtschaft/",
            "Wirtschaftsnachrichten im Nachrichtentakt, dazu Börsenkurse und Verbraucherthemen.", Finanzen),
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

    /// <summary>
    /// Der Titel dieser Zeitung, ohne den Zusatz des Rahmens. Steht hier und nicht in der
    /// Seite, weil ihn auch das Teilstueck braucht: beim Drehen der Trommel laedt das Skript
    /// nur die Tafel nach, findet darin kein &lt;title&gt; und nimmt den Titel aus deren
    /// Merkmal <c>data-titel</c>.
    /// </summary>
    public string Seitentitel => Aktuell.Slug == "tagesschau"
        ? "Nachrichten: alle Meldungen und Wissenschaft"
        : "Nachrichten: " + Aktuell.Name;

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

        Meldungen = Aktuell.Art == Feedart.Karte
            ? await NachrichtenFeeds.HolenAusKarteAsync(Aktuell.Feed, Aktuell.Thema, 30, ct)
            : await NachrichtenFeeds.HolenAsync(Aktuell.Feed, 30, ct, Aktuell.Kennung);

        // Nur das Tafelstueck? Dann ohne Rahmen, Stilblock und Skript antworten. Das Skript
        // der Nachrichtenseite holt damit die Nachbarzeitungen vor: frueher lud es dafuer
        // zweimal die ganze Seite (je rund 187 kB), jetzt sind es ein paar Kilobyte.
        if (Request.Query["teil"] == "tafel") return Partial("_Tafel", this);

        return Page();
    }
}
