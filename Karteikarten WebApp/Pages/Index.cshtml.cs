using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages;

/// <summary>Karteikarten anlegen, öffentliche Inhalte entdecken und eigene Stapel verwalten.</summary>
[AllowAnonymous]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("api")]
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;

    public IndexModel(AppDbContext db)
    {
        _db = db;
        NeuerStapel = new(db);
    }

    public Stapel.NeuModel NeuerStapel { get; }

    [BindProperty(SupportsGet = true)]
    public string? OeffentlichQ { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    public List<Models.Stapel> Stapel { get; set; } = new();
    [TempData]
    public string? Meldung { get; set; }

    /// <summary>Sortierung der eigenen Stapel: name, neu, karten, faellig, fortschritt.</summary>
    [BindProperty(SupportsGet = true)]
    public string Sortierung { get; set; } = "name";

    [BindProperty(SupportsGet = true)]
    public bool NurFavoriten { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Ansicht { get; set; }

    /// <summary>Nur Stapel dieser Kategorie zeigen (null = alle).</summary>
    [BindProperty(SupportsGet = true)]
    public int? Kategorie { get; set; }

    /// <summary>Kategorien des Benutzers für den Filter.</summary>
    public List<Gruppe> Kategorien { get; set; } = new();

    public LernFortschritt.Stand? Lernstand { get; set; }

    /// <summary>Heute gelernte Karten je Stapel-Id.</summary>
    public Dictionary<int, int> HeuteGelerntProStapel { get; set; } = new();

    public static readonly (string Wert, string Text)[] Sortierungen =
    {
        ("name", "Name (A–Z)"),
        ("neu", "Neueste zuerst"),
        ("karten", "Meiste Karten"),
        ("faellig", "Meiste fällige Karten"),
        ("fortschritt", "Geringster Fortschritt heute"),
    };

    public async Task<IActionResult> OnPostFavoritAsync(int id)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();

        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity.Name);
        if (stapel is null)
            return NotFound();

        stapel.Favorit = !stapel.Favorit;
        await _db.SaveChangesAsync();
        return RedirectToPage(new { ansicht = "stapel", Q, Kategorie, Sortierung, NurFavoriten });
    }

    public async Task<IActionResult> OnGetAsync()
    {
        // Alte Links auf die öffentliche Suche führen zum eigenen Reiter.
        if (!string.IsNullOrWhiteSpace(OeffentlichQ))
            return RedirectToPage("/Karten/Oeffentlich", new { Q = OeffentlichQ });
        if (User.Identity?.IsAuthenticated == true)
        {
            NeuerStapel.PageContext = PageContext;
            NeuerStapel.OnGet();
            await NeuerStapel.GruppenLadenAsync();
            Kategorien = NeuerStapel.Gruppen;

            var userId = User.Identity.Name!;
            var alle = await _db.Stapel
                .Where(s => s.UserId == userId)
                .Include(s => s.Karten)
                .Include(s => s.Gruppe)
                .ToListAsync();

            Lernstand = await LernFortschritt.LadenAsync(_db, userId);

            var heute = DateTime.Today;
            HeuteGelerntProStapel = alle.ToDictionary(
                s => s.Id,
                s => s.Karten.Count(k => k.ZuletztGelernt >= heute));

            IEnumerable<Models.Stapel> liste = alle;
            Q = (Q ?? "").Trim();
            if (Q.Length > 0)
                liste = liste.Where(s => s.Name.Contains(Q, StringComparison.OrdinalIgnoreCase)
                    || (s.Beschreibung?.Contains(Q, StringComparison.OrdinalIgnoreCase) ?? false));
            if (NurFavoriten)
                liste = liste.Where(s => s.Favorit);
            if (Kategorie is not null)
                liste = liste.Where(s => s.GruppeId == Kategorie);

            var jetzt = DateTime.Now;
            var sortiert = liste.OrderByDescending(s => s.Favorit);
            sortiert = Sortierung switch
            {
                "neu" => sortiert.ThenByDescending(s => s.Id),
                "karten" => sortiert.ThenByDescending(s => s.Karten.Count),
                "faellig" => sortiert.ThenByDescending(s => s.Karten.Count(k => k.NaechsteFaelligkeit <= jetzt)),
                "fortschritt" => sortiert.ThenBy(s => s.Karten.Count == 0 ? 1.0 : HeuteGelerntProStapel[s.Id] / (double)s.Karten.Count),
                _ => sortiert,
            };
            Stapel = sortiert.ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        return Page();
    }

    public async Task<IActionResult> OnPostSichtbarkeitAsync(int id)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();

        var stapel = await _db.Stapel
            .Include(s => s.Karten)
            .FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity.Name);
        if (stapel is null)
            return NotFound();

        if (!stapel.Oeffentlich
            && stapel.Karten.Count < Models.Stapel.MindestKartenZumVeroeffentlichen)
        {
            Meldung = $"Zum Veröffentlichen braucht ein Stapel mindestens {Models.Stapel.MindestKartenZumVeroeffentlichen} Karteikarten. Dieser Stapel hat {stapel.Karten.Count}.";
            return RedirectToPage(new { ansicht = "stapel", Q, Kategorie, Sortierung, NurFavoriten });
        }

        stapel.Oeffentlich = !stapel.Oeffentlich;
        await _db.SaveChangesAsync();

        return RedirectToPage(new { ansicht = "stapel", Q, Kategorie, Sortierung, NurFavoriten });
    }
}
