using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Stapel;

public class BearbeitenModel : PageModel
{
    private readonly AppDbContext _db;

    public BearbeitenModel(AppDbContext db) => _db = db;

    [BindProperty]
    public Models.Stapel Stapel { get; set; } = new();

    [BindProperty]
    public string? GruppeWahl { get; set; }

    [BindProperty]
    public string? NeuerGruppenName { get; set; }

    public List<Gruppe> Gruppen { get; set; } = new();
    public string? GruppeFehler { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        Stapel = stapel;
        GruppeWahl = stapel.GruppeId?.ToString();
        Gruppen = await GruppenDienst.LadenAsync(_db, stapel.UserId);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var benutzer = User.Identity!.Name!;
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == Stapel.Id && s.UserId == benutzer);
        if (stapel is null)
            return NotFound();

        var (gruppe, fehler) = await GruppenDienst.AufloesenAsync(_db, benutzer, GruppeWahl, NeuerGruppenName);
        if (!ModelState.IsValid || gruppe is null)
        {
            GruppeFehler = fehler;
            _db.ChangeTracker.Clear();
            Gruppen = await GruppenDienst.LadenAsync(_db, benutzer);
            return Page();
        }

        stapel.Name = Stapel.Name;
        stapel.Beschreibung = Stapel.Beschreibung;
        stapel.Favorit = Stapel.Favorit;
        stapel.Gruppe = gruppe;
        stapel.OrganisationBereinigen();
        await _db.SaveChangesAsync();

        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }
}
