using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services.Semantik;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Suche;

/// <summary>
/// Eine Suche über alle eigenen Karteikarten und Notizen – nach Bedeutung, nicht nach
/// Buchstaben. „Zellteilung“ findet auch die Karte, auf der nur „Mitose“ steht.
///
/// Zwei Wege laufen immer nebeneinander:
///   • <b>sinngemäß</b> – über die Vektoren aus Services/Semantik/ (nur wenn der
///     Einbettungsdienst läuft und der Index gefüllt ist),
///   • <b>wörtlich</b> – die gewohnte Suche nach Zeichenketten.
/// Beides wird zusammengeführt. So findet die Seite auch eine Vokabel, die noch nicht im Index
/// steht, und auch bei abgeschaltetem Dienst bleibt sie brauchbar.
/// </summary>
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly Einbettungsdienst _dienst;
    private readonly SemantikIndex _index;

    public IndexModel(AppDbContext db, Einbettungsdienst dienst, SemantikIndex index)
    {
        _db = db;
        _dienst = dienst;
        _index = index;
    }

    /// <summary>Höchstzahl angezeigter Treffer je Weg.</summary>
    private const int HoechstTreffer = 25;

    /// <summary>Höchstzahl sinngemäßer Treffer – darunter wird es ohnehin beliebig.</summary>
    private const int HoechstSinngemaess = 10;

    /// <summary>
    /// Untergrenze: Unter diesem Wert passt auch der beste Treffer nicht mehr zur Frage.
    ///
    /// Die Zahlen dieses Modells liegen eng beieinander – gemessen bekommt eine passende Karte
    /// etwa 0,85, eine völlig fremde noch 0,75. Eine feste Schwelle taugt deshalb nicht zum
    /// Aussortieren; entscheidend ist die <see cref="Spanne"/> zum besten Treffer.
    /// </summary>
    private const double Mindestwert = 0.80;

    /// <summary>
    /// Wie weit ein Treffer hinter dem besten zurückliegen darf. Was deutlich schlechter
    /// abschneidet als der Beste, hat mit der Frage nichts mehr zu tun.
    /// </summary>
    private const double Spanne = 0.05;

    [BindProperty(SupportsGet = true, Name = "q")]
    public string Frage { get; set; } = "";

    /// <summary>Ein Treffer in der Ergebnisliste.</summary>
    public sealed record Treffer(string Art, int Id, int StapelId, string Titel, string Auszug,
        double? Aehnlichkeit, bool Woertlich);

    public List<Treffer> Treffers { get; } = new();

    /// <summary>Wie viele Einträge die sinngemäße Suche kennt.</summary>
    public int ImIndex { get; private set; }

    /// <summary>Wie viele Karten und Notizen es insgesamt gibt.</summary>
    public int Gesamt { get; private set; }

    /// <summary>Läuft der Einbettungsdienst?</summary>
    public bool DienstLaeuft { get; private set; }

    /// <summary>Wurde sinngemäß gesucht (oder nur wörtlich)?</summary>
    public bool Sinngemaess { get; private set; }

    /// <summary>Noch offene Einträge aus dem letzten Durchgang des Hintergrunddienstes.</summary>
    public int NochOffen => _index.ZuletztOffen;

    public async Task OnGetAsync(CancellationToken abbruch)
    {
        var benutzer = User.Identity!.Name!;

        ImIndex = await _db.Einbettungen.CountAsync(e => e.UserId == benutzer, abbruch);
        Gesamt = await _db.Karten.CountAsync(k => k.Stapel!.UserId == benutzer, abbruch)
                 + await _db.Notizen.CountAsync(n => n.UserId == benutzer, abbruch);
        DienstLaeuft = await _dienst.ErreichbarAsync(abbruch);

        Frage = (Frage ?? "").Trim();
        if (Frage.Length == 0)
            return;
        if (Frage.Length > 500)
            Frage = Frage[..500];

        if (DienstLaeuft && ImIndex > 0)
            await SinngemaessSuchenAsync(benutzer, abbruch);

        await WoertlichSuchenAsync(benutzer, abbruch);
    }

    /// <summary>Suche über die Bedeutung: Frage einbetten und mit allen Vektoren vergleichen.</summary>
    private async Task SinngemaessSuchenAsync(string benutzer, CancellationToken abbruch)
    {
        var vektoren = await _dienst.RechnenAsync([Frage], frage: true, abbruch);
        if (vektoren is null || vektoren.Length == 0)
            return;

        var gesucht = vektoren[0];

        // Alle eigenen Vektoren holen und vergleichen. Bei einigen tausend Einträgen ist das
        // eine Sache von Millisekunden – eine echte Vektordatenbank wäre hier übertrieben.
        var zeilen = await _db.Einbettungen.AsNoTracking()
            .Where(e => e.UserId == benutzer)
            .Select(e => new { e.Art, e.FremdId, e.Vektor })
            .ToListAsync(abbruch);

        var beste = new List<(string Art, int Id, double Wert)>();
        foreach (var zeile in zeilen)
        {
            var zahlen = new Models.Einbettung { Vektor = zeile.Vektor }.AlsZahlen();
            var wert = Einbettungsdienst.Aehnlichkeit(gesucht, zahlen);
            if (wert >= Mindestwert)
                beste.Add((zeile.Art, zeile.FremdId, wert));
        }

        if (beste.Count == 0)
        {
            Sinngemaess = true;
            return;
        }

        // Nicht nach einer festen Schwelle aussortieren, sondern am besten Treffer messen.
        var grenze = beste.Max(b => b.Wert) - Spanne;
        foreach (var fund in beste.Where(b => b.Wert >= grenze)
                     .OrderByDescending(b => b.Wert).Take(HoechstSinngemaess))
        {
            var treffer = await TrefferLadenAsync(fund.Art, fund.Id, benutzer, fund.Wert, false, abbruch);
            if (treffer is not null)
                Treffers.Add(treffer);
        }

        Sinngemaess = true;
    }

    /// <summary>Die gewohnte Suche nach Zeichenketten – ergänzt die sinngemäße.</summary>
    private async Task WoertlichSuchenAsync(string benutzer, CancellationToken abbruch)
    {
        var schonDa = Treffers.Select(t => (t.Art, t.Id)).ToHashSet();

        // Contains statt Like: Dann kümmert sich EF Core um die Sonderzeichen. Mit einem selbst
        // gebauten Like-Muster wäre ein eingetipptes % ein Platzhalter und fände alles.
        var karten = await _db.Karten.AsNoTracking()
            .Where(k => k.Stapel!.UserId == benutzer
                && (k.Inhalt!.Vorderseite.Contains(Frage)
                    || k.Inhalt!.Rueckseite.Contains(Frage)))
            .OrderBy(k => k.Id)
            .Take(HoechstTreffer)
            .Select(k => new Treffer(SemantikTexte.ArtKarte, k.Id, k.StapelId,
                k.Inhalt!.Vorderseite, k.Inhalt!.Rueckseite, null, true))
            .ToListAsync(abbruch);

        var notizen = await _db.Notizen.AsNoTracking()
            .Where(n => n.UserId == benutzer
                && (n.Titel.Contains(Frage)
                    || n.Tags.Contains(Frage)
                    || n.Inhalt.Contains(Frage)))
            .OrderByDescending(n => n.Geaendert)
            .Take(HoechstTreffer)
            .Select(n => new Treffer(SemantikTexte.ArtNotiz, n.Id, 0, n.Titel, n.Beschreibung, null, true))
            .ToListAsync(abbruch);

        foreach (var treffer in karten.Concat(notizen))
        {
            if (schonDa.Contains((treffer.Art, treffer.Id)))
                continue;
            Treffers.Add(treffer with { Auszug = Kuerzen(treffer.Auszug) });
        }
    }

    /// <summary>Anzeigedaten zu einem sinngemäßen Treffer nachladen (und Besitz prüfen).</summary>
    private async Task<Treffer?> TrefferLadenAsync(string art, int id, string benutzer,
        double wert, bool woertlich, CancellationToken abbruch)
    {
        if (art == SemantikTexte.ArtKarte)
        {
            var karte = await _db.Karten.AsNoTracking()
                .Where(k => k.Id == id && k.Stapel!.UserId == benutzer)
                .Select(k => new { k.StapelId, k.Inhalt!.Vorderseite, k.Inhalt!.Rueckseite })
                .FirstOrDefaultAsync(abbruch);
            return karte is null
                ? null
                : new Treffer(art, id, karte.StapelId, Kuerzen(karte.Vorderseite),
                    Kuerzen(karte.Rueckseite), wert, woertlich);
        }

        var notiz = await _db.Notizen.AsNoTracking()
            .Where(n => n.Id == id && n.UserId == benutzer)
            .Select(n => new { n.Titel, n.Beschreibung })
            .FirstOrDefaultAsync(abbruch);
        return notiz is null
            ? null
            : new Treffer(art, id, 0, Kuerzen(notiz.Titel), Kuerzen(notiz.Beschreibung), wert, woertlich);
    }

    private static string Kuerzen(string? text)
    {
        var sauber = (text ?? "").ReplaceLineEndings(" ").Trim();
        return sauber.Length > 160 ? sauber[..160] + "…" : sauber;
    }
}
