using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Stapel;

/// <summary>Gruppierungen der eigenen Stapel anlegen, umbenennen und löschen.</summary>
public class GruppenModel : PageModel
{
    private readonly AppDbContext _db;

    public GruppenModel(AppDbContext db) => _db = db;

    public sealed record Zeile(int Id, string Name, int Stapel, int Notizen);

    public List<Zeile> Gruppen { get; set; } = new();

    [TempData]
    public string? Meldung { get; set; }

    [TempData]
    public string? Fehler { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task OnGetAsync()
    {
        Gruppen = await _db.Gruppen.AsNoTracking()
            .Where(g => g.UserId == Benutzer)
            .OrderBy(g => g.Name)
            .Select(g => new Zeile(g.Id, g.Name, g.Stapel.Count, g.Notizen.Count))
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostAnlegenAsync(string? neuerGruppenName)
    {
        var (gruppe, fehler) = await GruppenDienst.AufloesenAsync(_db, Benutzer, GruppenDienst.NeuWert, neuerGruppenName);
        if (gruppe is null)
        {
            Fehler = fehler;
            return RedirectToPage();
        }

        await _db.SaveChangesAsync();
        Meldung = $"Kategorie „{gruppe.Name}“ ist angelegt.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostUmbenennenAsync(int id, string? name)
    {
        var gruppe = await _db.Gruppen.FirstOrDefaultAsync(g => g.Id == id && g.UserId == Benutzer);
        if (gruppe is null)
            return NotFound();

        var neu = GruppenDienst.Bereinigen(name);
        if (neu.Length == 0)
        {
            Fehler = "Der Name darf nicht leer sein.";
            return RedirectToPage();
        }

        var andere = await _db.Gruppen.Where(g => g.UserId == Benutzer && g.Id != id).ToListAsync();
        if (andere.Any(g => GruppenDienst.Gleich(g.Name, neu)))
        {
            Fehler = $"Es gibt schon eine Kategorie „{neu}“.";
            return RedirectToPage();
        }

        gruppe.Name = neu;
        await _db.SaveChangesAsync();
        Meldung = "Kategorie umbenannt.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLoeschenAsync(int id)
    {
        var gruppe = await _db.Gruppen.FirstOrDefaultAsync(g => g.Id == id && g.UserId == Benutzer);
        if (gruppe is null)
            return NotFound();

        if (await _db.Stapel.AnyAsync(s => s.GruppeId == id) || await _db.Notizen.AnyAsync(n => n.GruppeId == id))
        {
            Fehler = $"Die Kategorie „{gruppe.Name}“ enthält noch Stapel oder öffentliche Notizen. Verschiebe sie zuerst (Stapel → ✏️ Bearbeiten) in eine andere Kategorie.";
            return RedirectToPage();
        }

        _db.Gruppen.Remove(gruppe);
        await _db.SaveChangesAsync();
        Meldung = $"Kategorie „{gruppe.Name}“ gelöscht.";
        return RedirectToPage();
    }
}
