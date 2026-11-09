// ### AUSBAUSTAND 2026-10-24-A ###
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Karten;

public class LoeschenModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;

    public LoeschenModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    public Karte? Karte { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Karte = await _db.Karten.Include(k => k.Stapel)
            .FirstOrDefaultAsync(k => k.Id == id && k.Stapel!.UserId == User.Identity!.Name!);
        if (Karte is null)
            return NotFound();

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var karte = await _db.Karten.Include(k => k.Stapel)
            .FirstOrDefaultAsync(k => k.Id == id && k.Stapel!.UserId == User.Identity!.Name!);
        if (karte is null)
            return NotFound();

        var stapelId = karte.StapelId;

        var bilder = new[] { karte.BildVorderseite, karte.BildRueckseite };

        _db.Karten.Remove(karte);
        await _db.SaveChangesAsync();
        // Bilder nur löschen, wenn kein anderer Stapel (z. B. eine Kopie) sie noch nutzt.
        await InhaltPflege.AufraeumenAsync(_db, bilder, _umgebung);

        return RedirectToPage("/Stapel/Detail", new { id = stapelId });
    }
}
