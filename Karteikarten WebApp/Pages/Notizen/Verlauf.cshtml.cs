using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>Versionsverlauf einer Notiz: ansehen und wiederherstellen.</summary>
public class VerlaufModel : PageModel
{
    private readonly AppDbContext _db;

    public VerlaufModel(AppDbContext db) => _db = db;

    public Notiz? Notiz { get; set; }
    public List<NotizVersion> Versionen { get; set; } = new();
    public NotizVersion? Gewaehlt { get; set; }
    public string GewaehlterText { get; set; } = "";

    [TempData]
    public string? Meldung { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task<IActionResult> OnGetAsync(int id, int? version)
    {
        Notiz = await _db.Notizen.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id && n.UserId == Benutzer);
        if (Notiz is null)
            return NotFound();

        Versionen = await _db.NotizVersionen.AsNoTracking()
            .Where(v => v.NotizId == id && v.UserId == Benutzer)
            .OrderByDescending(v => v.Erstellt)
            .ToListAsync();

        Gewaehlt = Versionen.FirstOrDefault(v => v.Id == version);
        if (Gewaehlt is not null)
            GewaehlterText = NotizText.AlsText(Gewaehlt.Inhalt);
        return Page();
    }

    public async Task<IActionResult> OnPostWiederherstellenAsync(int id, int versionId)
    {
        var notiz = await _db.Notizen.FirstOrDefaultAsync(n => n.Id == id && n.UserId == Benutzer);
        var version = await _db.NotizVersionen.FirstOrDefaultAsync(v => v.Id == versionId && v.NotizId == id && v.UserId == Benutzer);
        if (notiz is null || version is null)
            return NotFound();

        // Der aktuelle Stand bleibt als Version erhalten, damit nichts verloren geht.
        await NotizVerlauf.SichernAsync(_db, notiz, version.Titel, version.Inhalt, version.Tags, auto: false);
        notiz.Titel = version.Titel;
        notiz.Inhalt = version.Inhalt;
        notiz.Tags = version.Tags;
        notiz.Geaendert = DateTime.Now;
        await _db.SaveChangesAsync();

        Meldung = $"🕘 Fassung vom {version.Erstellt:dd.MM.yyyy HH:mm} wiederhergestellt.";
        return RedirectToPage("/Notizen/Bearbeiten", new { id });
    }
}
