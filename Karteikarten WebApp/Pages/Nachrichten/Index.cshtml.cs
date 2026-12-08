using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Nachrichten;

public class IndexModel : PageModel
{
    /// <summary>Eine Nachrichtenquelle. Url zeigt immer direkt auf das Angebot des Senders oder Verlags.</summary>
    public record Quelle(string Symbol, string Name, string Url, string Text);

    /// <summary>Läuft als Video- oder Radiostream direkt beim Anbieter, ohne Konto und ohne Anmeldung.</summary>
    public static readonly Quelle[] Streams =
    {
        new("📺", "tagesschau24", "https://www.tagesschau.de/multimedia/livestreams",
            "Der Nachrichtenkanal der ARD rund um die Uhr, dazu alle tagesschau-Sendungen zum Nachsehen."),
        new("📺", "ZDFheute live", "https://www.zdfheute.de/video/zdfheute-live",
            "Nachrichtenstream des ZDF: aktuelle Lage, Pressekonferenzen und Einordnung durch Korrespondenten."),
        new("📺", "phoenix", "https://www.phoenix.de/livestream-s-100.html",
            "Ereignis- und Dokumentationskanal von ARD und ZDF: Debatten, Bundestag und Hintergrund in voller Länge."),
        new("📻", "Deutschlandfunk", "https://www.deutschlandfunk.de/livestream-100.html",
            "Werbefreies Nachrichtenradio zum Mithören, zur Stunde Nachrichten und ausführliche Berichte."),
    };

    /// <summary>Zum Lesen – seriöse Nachrichtenseiten, kein Klatsch und keine Promi-Meldungen.</summary>
    public static readonly Quelle[] Seiten =
    {
        new("🗞️", "tagesschau.de", "https://www.tagesschau.de/",
            "Nachrichtenseite der ARD-aktuell-Redaktion, kostenlos und ohne Bezahlschranke."),
        new("🗞️", "ZDFheute", "https://www.zdfheute.de/",
            "Nachrichtenseite des ZDF mit Videos aus den heute-Sendungen."),
        new("🗞️", "Deutschlandfunk Nachrichten", "https://www.deutschlandfunk.de/nachrichten-100.html",
            "Kurze Nachrichtenlage im Stundentakt, sachlich und knapp."),
        new("🗞️", "BR24", "https://www.br.de/nachrichten/",
            "Nachrichten des Bayerischen Rundfunks, mit viel Regionalem aus Bayern."),
        new("🌍", "DW – Deutsche Welle", "https://www.dw.com/de/",
            "Der deutsche Auslandsrundfunk: Weltnachrichten und Blick von außen auf Deutschland."),
        new("🌍", "Neue Zürcher Zeitung", "https://www.nzz.ch/",
            "Schweizer Tageszeitung, nüchterne Sicht auf deutsche und europäische Themen (teils kostenpflichtig)."),
    };
}
