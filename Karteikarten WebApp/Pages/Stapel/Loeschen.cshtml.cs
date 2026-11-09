// ### AUSBAUSTAND 2026-10-24-A ###
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Stapel;

public class LoeschenModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;

    public LoeschenModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    public Models.Stapel? Stapel { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Stapel = await _db.Stapel.Include(s => s.Karten)
            .FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (Stapel is null)
            return NotFound();

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var stapel = await _db.Stapel.Include(s => s.Karten)
            .FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        var bilder = stapel.Karten.SelectMany(k => new[] { k.BildVorderseite, k.BildRueckseite }).ToList();

        _db.Karten.RemoveRange(stapel.Karten);
        _db.Stapel.Remove(stapel);
        await _db.SaveChangesAsync();
        // Bilder nur löschen, wenn kein anderer Stapel (z. B. eine Kopie) sie noch nutzt.
        await InhaltPflege.AufraeumenAsync(_db, bilder, _umgebung);

        return RedirectToPage("/Index", new { ansicht = "stapel" });
    }
}
