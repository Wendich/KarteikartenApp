using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>Öffentliche Karteikarten-Stapel (links) und Notizen (rechts), jeweils nach Gruppen aufklappbar.</summary>
[AllowAnonymous]
[EnableRateLimiting("api")]
public class OeffentlichModel : PageModel
{
    /// <summary>Höchstzahl je Spalte; darüber hilft die Suche.</summary>
    public const int MaxProSpalte = 300;
    private const string OhneGruppe = "Allgemein";

    private readonly AppDbContext _db;

    public OeffentlichModel(AppDbContext db) => _db = db;

    public sealed record StapelEintrag(int Id, string Name, string? Beschreibung, int KartenAnzahl, string? Gruppe);
    public sealed record KartenTreffer(int StapelId, string StapelName, string Vorderseite, string Rueckseite);
    public const int MaxKartenTreffer = 40;
    public sealed record GruppenBlock<T>(string Name, List<T> Eintraege);

    [Microsoft.AspNetCore.Mvc.BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    public List<GruppenBlock<StapelEintrag>> StapelGruppen { get; set; } = new();
    public List<GruppenBlock<Notiz>> NotizGruppen { get; set; } = new();
    public List<KartenTreffer> KartenInhalte { get; set; } = new();
    public int StapelAnzahl { get; set; }
    public int NotizAnzahl { get; set; }

    public Task OnGetAsync() => LadenAsync();

    public async Task LadenAsync(bool kartenLaden = true, bool notizenLaden = true)
    {
        var q = (Q ?? "").Trim();
        if (q.Length > 100)
            q = q[..100];
        Q = q;
        var muster = $"%{q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

        var basis = _db.Stapel.AsNoTracking()
            .Where(s => s.Oeffentlich && s.Karten.Count >= Models.Stapel.MindestKartenZumVeroeffentlichen);
        var stapel = basis;
        var jetzt = DateTime.UtcNow;
        var notizen = _db.Notizen.AsNoTracking().Where(n => n.Freigabe == Notiz.Oeffentlich && !n.Archiviert
            && n.GastBesitzHash == "" && (n.FreigabeBis == null || n.FreigabeBis > jetzt));

        if (q.Length > 0)
        {
            stapel = stapel.Where(s => EF.Functions.Like(s.Name, muster, "\\")
                || (s.Beschreibung != null && EF.Functions.Like(s.Beschreibung, muster, "\\"))
                || (s.Tags != null && EF.Functions.Like(s.Tags, muster, "\\"))
                || (s.Gruppe != null && EF.Functions.Like(s.Gruppe.Name, muster, "\\")));
            notizen = notizen.Where(n => EF.Functions.Like(n.Titel, muster, "\\")
                || EF.Functions.Like(n.Beschreibung, muster, "\\")
                || EF.Functions.Like(n.Tags, muster, "\\"));
        }

        StapelAnzahl = kartenLaden ? await stapel.CountAsync() : 0;
        NotizAnzahl = notizenLaden ? await notizen.CountAsync() : 0;

        var stapelListe = kartenLaden ? await stapel.OrderBy(s => s.Name).Take(MaxProSpalte)
            .Select(s => new StapelEintrag(s.Id, s.Name, s.Beschreibung, s.Karten.Count, s.Gruppe == null ? null : s.Gruppe.Name))
            .ToListAsync() : new List<StapelEintrag>();
        var notizListe = notizenLaden
            ? await notizen.Include(n => n.Gruppe).OrderByDescending(n => n.Geaendert).Take(MaxProSpalte).ToListAsync()
            : new List<Notiz>();

        if (kartenLaden && q.Length > 0)
        {
            // Suche in den Karteninhalten (Vorder- und Rückseite) aller öffentlichen Stapel.
            var ids = await basis.Select(s => s.Id).ToListAsync();
            KartenInhalte = await _db.Karten.AsNoTracking()
                .Where(k => ids.Contains(k.StapelId)
                    && (EF.Functions.Like(k.Inhalt!.Vorderseite, muster, "\\") || EF.Functions.Like(k.Inhalt.Rueckseite, muster, "\\")))
                .OrderBy(k => k.Stapel!.Name).ThenBy(k => k.Inhalt!.Vorderseite)
                .Take(MaxKartenTreffer)
                .Select(k => new KartenTreffer(k.StapelId, k.Stapel!.Name, k.Inhalt!.Vorderseite, k.Inhalt.Rueckseite))
                .ToListAsync();
        }

        StapelGruppen = Gruppieren(stapelListe, s => s.Gruppe);
        NotizGruppen = Gruppieren(notizListe, n => n.Gruppe?.Name);
    }

    /// <summary>Fasst Einträge nach Gruppenname zusammen (ohne Beachtung der Schreibweise); Einträge ohne Gruppe stehen unter „Allgemein“ am Ende.</summary>
    private static List<GruppenBlock<T>> Gruppieren<T>(List<T> eintraege, Func<T, string?> gruppe)
    {
        return eintraege
            .GroupBy(e => GruppenDienst.Bereinigen(gruppe(e)) is { Length: > 0 } n ? n : OhneGruppe,
                StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new GruppenBlock<T>(g.Key, g.ToList()))
            .OrderBy(g => GruppenDienst.Gleich(g.Name, OhneGruppe) ? 1 : 0)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
