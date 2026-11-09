using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Community;

/// <summary>
/// Mini-Profil eines Kontos. Zeigt absichtlich nur den Anzeigenamen und öffentliche
/// Stapel – keine weiteren Kontodaten (Privatsphäre).
/// </summary>
public class ProfilModel : PageModel
{
    private readonly AppDbContext _db;

    public ProfilModel(AppDbContext db) => _db = db;

    public string? AnzeigeName { get; set; }
    public string Initial { get; set; } = "?";
    public int AvatarFarbe { get; set; }
    public int ProfilId { get; set; }
    public bool Eigenes { get; set; }
    public bool Blockiert { get; set; }
    public List<(int Id, string Name, int Anzahl)> Stapel { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var benutzer = await _db.Benutzer.FirstOrDefaultAsync(b => b.Id == id);
        if (benutzer is null)
            return Page(); // AnzeigeName bleibt null → Hinweis im View

        AnzeigeName = string.IsNullOrWhiteSpace(benutzer.AnzeigeName)
            ? benutzer.Benutzername
            : benutzer.AnzeigeName;
        Initial = AnzeigeName.Length > 0 ? AnzeigeName[..1].ToUpper() : "?";
        AvatarFarbe = IndexModel.AvatarFarbeFuer(benutzer.Benutzername);
        ProfilId = benutzer.Id;

        var ich = User.Identity!.Name!;
        Eigenes = benutzer.Benutzername == ich;
        Blockiert = await _db.CommunityBlockierungen
            .AnyAsync(b => b.BlockiererId == ich && b.BlockierterId == benutzer.Benutzername);

        // Nur öffentliche Stapel mit Mindestkartenzahl (wie in der öffentlichen Suche).
        Stapel = (await _db.Stapel.AsNoTracking()
                .Where(s => s.UserId == benutzer.Benutzername && s.Oeffentlich
                            && s.Karten.Count >= Models.Stapel.MindestKartenZumVeroeffentlichen)
                .OrderBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, Anzahl = s.Karten.Count })
                .ToListAsync())
            .Select(s => (s.Id, s.Name, s.Anzahl)).ToList();

        return Page();
    }
}
