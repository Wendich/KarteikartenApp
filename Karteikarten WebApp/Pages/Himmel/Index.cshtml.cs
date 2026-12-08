using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Himmel;

public class IndexModel : PageModel
{
    /// <summary>Ein Himmelsereignis mit festem Datum.</summary>
    public record Ereignis(DateOnly Tag, string Anzeige, string Symbol, string Titel, string Text, string? Url);

    /// <summary>Ein Sternschnuppenstrom; das Maximum liegt jedes Jahr etwa am gleichen Tag.</summary>
    record Strom(int Monat, int Tag, string Anzeige, string Name, string Text);

    // Finsternisse. Daten nach timeanddate.de, geprüft im Dezember 2026.
    // Neue Termine einfach unten anfügen – vergangene werden automatisch ausgeblendet.
    static readonly Ereignis[] Finsternisse =
    {
        new(new DateOnly(2027, 2, 6), "6. Februar 2027", "☀️", "Ringförmige Sonnenfinsternis",
            "Von Deutschland aus nicht zu sehen: der Ring zieht über Südamerika, den Atlantik und Afrika.",
            "https://www.timeanddate.de/finsternis/sonne/2027-februar-6"),
        new(new DateOnly(2027, 2, 20), "20./21. Februar 2027", "🌕", "Halbschatten-Mondfinsternis",
            "In Europa sichtbar, aber unauffällig – der Vollmond wird nur ein wenig dunkler.",
            "https://www.timeanddate.de/finsternis/mond/2027-februar-20"),
        new(new DateOnly(2027, 8, 2), "2. August 2027", "🌞", "Totale Sonnenfinsternis – die große",
            "Über Südspanien, Gibraltar, Nordafrika und Ägypten wird es völlig dunkel, in Ägypten über sechs Minuten lang. In Deutschland ist die Sonne teilweise verdeckt.",
            "https://www.timeanddate.de/finsternis/sonne/2027-august-2"),
        new(new DateOnly(2027, 8, 17), "16./17. August 2027", "🌕", "Halbschatten-Mondfinsternis",
            "Im Westen Europas sichtbar, wieder nur eine leichte Verdunkelung.",
            "https://www.timeanddate.de/finsternis/mond/2027-august-17"),
        new(new DateOnly(2028, 1, 12), "11./12. Januar 2028", "🌗", "Partielle Mondfinsternis",
            "In ganz Europa zu sehen: ein Teil des Mondes taucht sichtbar in den Erdschatten.",
            "https://www.timeanddate.de/finsternis/mond/2028-januar-12"),
        new(new DateOnly(2028, 1, 26), "26. Januar 2028", "☀️", "Ringförmige Sonnenfinsternis",
            "Ringförmig über dem Atlantik und der Iberischen Halbinsel, in Süd- und Westeuropa teilweise sichtbar.",
            "https://www.timeanddate.de/finsternis/sonne/2028-januar-26"),
        new(new DateOnly(2028, 7, 6), "6./7. Juli 2028", "🌗", "Partielle Mondfinsternis",
            "In Europa sichtbar.",
            "https://www.timeanddate.de/finsternis/mond/2028-juli-6"),
        new(new DateOnly(2028, 7, 22), "22. Juli 2028", "☀️", "Totale Sonnenfinsternis",
            "Nicht in Europa: der Kernschatten läuft über Australien und den Indischen Ozean.",
            "https://www.timeanddate.de/finsternis/sonne/2028-juli-22"),
        new(new DateOnly(2028, 12, 31), "31. Dezember 2028", "🌑", "Totale Mondfinsternis in der Silvesternacht",
            "In Europa gut sichtbar – der Mond färbt sich kupferrot. Dafür braucht man nur klaren Himmel, kein Fernglas.",
            "https://www.timeanddate.de/finsternis/mond/2028-dezember-31"),
        new(new DateOnly(2029, 6, 12), "12. Juni 2029", "☀️", "Partielle Sonnenfinsternis",
            "In großen Teilen Europas zu sehen.",
            "https://www.timeanddate.de/finsternis/sonne/2029-juni-12"),
        new(new DateOnly(2029, 6, 26), "25./26. Juni 2029", "🌑", "Totale Mondfinsternis",
            "In Europa sichtbar.",
            "https://www.timeanddate.de/finsternis/mond/2029-juni-26"),
    };

    // Sternschnuppen: jedes Jahr am gleichen Datum, deshalb aus Monat und Tag berechnet.
    static readonly Strom[] Stroeme =
    {
        new(1, 3, "3./4. Januar", "Quadrantiden", "Kurzes, kräftiges Maximum von nur wenigen Stunden."),
        new(4, 22, "22./23. April", "Lyriden", "Etwa 20 Sternschnuppen in der Stunde, beste Zeit nach Mitternacht."),
        new(8, 12, "12./13. August", "Perseiden", "Der bekannteste Strom: bis zu 100 Sternschnuppen in der Stunde bei warmen Nächten."),
        new(10, 21, "21./22. Oktober", "Orioniden", "Staub des Kometen Halley, etwa 20 pro Stunde."),
        new(11, 17, "17./18. November", "Leoniden", "Meist ruhig, in manchen Jahren ein regelrechter Regen."),
        new(12, 13, "13./14. Dezember", "Geminiden", "Der zuverlässigste Strom des Jahres, bis zu 120 pro Stunde – nur sehr kalt."),
    };

    /// <summary>Die nächsten Termine, nach Datum sortiert. Vergangenes fällt von selbst heraus.</summary>
    public IReadOnlyList<Ereignis> NaechsteTermine { get; private set; } = Array.Empty<Ereignis>();

    public void OnGet()
    {
        var heute = DateOnly.FromDateTime(DateTime.Today);

        var sternschnuppen = Stroeme.Select(s =>
        {
            // Das Maximum dieses Jahres oder, wenn es vorbei ist, das des nächsten Jahres.
            var tag = new DateOnly(heute.Year, s.Monat, s.Tag);
            if (tag < heute) tag = new DateOnly(heute.Year + 1, s.Monat, s.Tag);
            return new Ereignis(tag, $"{s.Anzeige} {tag.Year}", "💫", s.Name + " (Sternschnuppen)", s.Text,
                "https://www.timeanddate.de/astronomie/sternschnuppe/");
        });

        NaechsteTermine = Finsternisse.Where(e => e.Tag >= heute)
            .Concat(sternschnuppen)
            .OrderBy(e => e.Tag)
            .Take(10)
            .ToList();
    }

    /// <summary>Webseiten zum Weiterschauen.</summary>
    public record Quelle(string Symbol, string Name, string Url, string Text);

    public static readonly Quelle[] Seiten =
    {
        new("🌘", "timeanddate: Finsternisse", "https://www.timeanddate.de/finsternis/",
            "Jede Sonnen- und Mondfinsternis von 1900 bis 2199, mit Karte und Zeiten für den eigenen Wohnort."),
        new("📅", "timeanddate: Himmelsereignisse", "https://www.timeanddate.de/astronomie/himmelsereignisse",
            "Jahresübersicht: Finsternisse, Planeten, Supermonde und besondere Konstellationen."),
        new("🌌", "timeanddate: Sternenhimmel heute", "https://www.timeanddate.de/astronomie/nachthimmel/",
            "Welche Planeten und Sterne heute Nacht über dem eigenen Ort stehen."),
        new("🗺️", "Stellarium Web", "https://stellarium-web.org/",
            "Drehbare Sternkarte im Browser: Standort und Uhrzeit einstellen und den Himmel ansehen."),
        new("🛰️", "Heavens-Above", "https://heavens-above.com/",
            "Wann die Raumstation ISS und andere Satelliten über den eigenen Ort fliegen (englisch)."),
        new("🔭", "In-The-Sky.org", "https://in-the-sky.org/",
            "Terminkalender für alles am Himmel, sehr ausführlich (englisch)."),
        new("💫", "IMO – Meteorschauer-Kalender", "https://www.imo.net/",
            "Der offizielle Kalender der Internationalen Meteor-Organisation (englisch)."),
        new("🌞", "NASA: Eclipses", "https://science.nasa.gov/eclipses/",
            "Erklärungen und Vorhersagen der NASA zu Sonnen- und Mondfinsternissen (englisch)."),
        new("📚", "NASA-Finsterniskatalog", "https://eclipse.gsfc.nasa.gov/eclipse.html",
            "Der große Katalog über fünf Jahrtausende, die Quelle hinter fast allen Finsternis-Seiten (englisch)."),
        new("🟢", "Polarlicht-Vorhersage", "https://www.polarlicht-vorhersage.de/",
            "Zeigt, ob Nordlichter auch in Deutschland eine Chance haben."),
        new("👓", "Vereinigung der Sternfreunde", "https://www.sternfreunde.de/",
            "Deutscher Amateurastronomie-Verband: Veranstaltungen, Sternwarten in der Nähe und Einsteigertipps."),
        new("💬", "astronomie.de", "https://www.astronomie.de/",
            "Deutschsprachiges Portal mit Forum, Grundlagenkursen und Teleskopberatung."),
        new("☁️", "meteoblue Seeing", "https://www.meteoblue.com/de/wetter/outdoorsports/seeing/",
            "Spezielle Wettervorhersage fürs Beobachten: Wolken, Luftruhe und Durchsicht."),
        new("🌙", "Clear Outside", "https://clearoutside.com/",
            "Stundengenaue Wolkenvorhersage für Sternenbeobachter (englisch)."),
    };
}
