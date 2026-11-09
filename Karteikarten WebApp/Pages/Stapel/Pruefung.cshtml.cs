using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Stapel;

/// <summary>Prüfungsmodus und Druckbogen: laden den eigenen Stapel, alles Weitere passiert im Browser.</summary>
public class PruefungModel : PageModel
{
    private readonly AppDbContext _db;

    public PruefungModel(AppDbContext db) => _db = db;

    public Models.Stapel? Stapel { get; set; }
    public List<Karte> Karten { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (Stapel is null)
            return NotFound();

        Karten = await _db.Karten.Where(k => k.StapelId == id).OrderBy(k => k.Id).ToListAsync();
        return Page();
    }

    public string KartenJson() => System.Text.Json.JsonSerializer.Serialize(
        Karten.Select(k => new { v = k.Vorderseite, r = k.Rueckseite }));
}
