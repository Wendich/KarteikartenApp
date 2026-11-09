using Karteikarten_WebApp.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Werkzeuge;

public class LernplanModel : PageModel
{
    private readonly AppDbContext _db;

    public LernplanModel(AppDbContext db) => _db = db;

    public record Zeile(int Id, string Name, int Gesamt, int Faellig, DateTime? Naechste);

    public List<Zeile> Stapel { get; set; } = new();

    public async Task OnGetAsync()
    {
        var jetzt = DateTime.Now;
        var benutzer = User.Identity!.Name!;
        var stapel = await _db.Stapel.Where(s => s.UserId == benutzer).OrderBy(s => s.Name).ToListAsync();
        var ids = stapel.Select(s => s.Id).ToList();
        var karten = await _db.Karten.Where(k => ids.Contains(k.StapelId))
            .Select(k => new { k.StapelId, k.NaechsteFaelligkeit }).ToListAsync();

        Stapel = stapel.Select(s =>
        {
            var k = karten.Where(x => x.StapelId == s.Id).ToList();
            var zukunft = k.Where(x => x.NaechsteFaelligkeit > jetzt).Select(x => (DateTime?)x.NaechsteFaelligkeit).Min();
            return new Zeile(s.Id, s.Name, k.Count, k.Count(x => x.NaechsteFaelligkeit <= jetzt), zukunft);
        }).OrderByDescending(z => z.Faellig).ToList();
    }
}
