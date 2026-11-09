using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("api")]
public class LoeschenModel : PageModel
{
    private readonly AppDbContext _db;

    private readonly IWebHostEnvironment _umgebung;

    public LoeschenModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    public Notiz? Notiz { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Notiz = await NotizZugriff.Eigene(_db, HttpContext).FirstOrDefaultAsync(n => n.Id == id);
        if (Notiz is null)
            return NotFound();

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var notiz = await NotizZugriff.Eigene(_db, HttpContext).FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is null)
            return NotFound();

        _db.NotizVersionen.RemoveRange(_db.NotizVersionen.Where(v => v.NotizId == id && v.UserId == notiz.UserId));
        var pdf = notiz.PdfDatei;
        _db.Notizen.Remove(notiz);
        await _db.SaveChangesAsync();
        PdfSpeicher.Loeschen(pdf, _umgebung);

        return RedirectToPage("/Notizen/Index");
    }
}
