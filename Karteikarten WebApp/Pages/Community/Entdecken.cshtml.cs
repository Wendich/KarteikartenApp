using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Community;

/// <summary>Community-Inhalte entdecken: Mitglieder und öffentliche Stapel (mind. 10 Karten).</summary>
public class EntdeckenModel : PageModel
{
    private readonly AppDbContext _db;

    public EntdeckenModel(AppDbContext db) => _db = db;

    public record MitgliedZeile(int Id, string AnzeigeName, string Initial, int AvatarFarbe, int OeffentlicheStapel);

    public record StapelZeile(int Id, string Name, string? Beschreibung, int KartenAnzahl, int BesitzerId, string BesitzerName);

    [BindProperty(SupportsGet = true)]
    public string Q { get; set; } = "";

    public List<MitgliedZeile> Mitglieder { get; set; } = new();
    public List<StapelZeile> Stapel { get; set; } = new();

    public async Task OnGetAsync()
    {
        var ich = User.Identity!.Name!;
        Q = (Q ?? "").Trim();
        if (Q.Length > 60)
            Q = Q[..60];

        var blockiert = await _db.CommunityBlockierungen.Where(b => b.BlockiererId == ich)
            .Select(b => b.BlockierterId).ToListAsync();
        var konten = await _db.Benutzer.AsNoTracking().Where(b => !blockiert.Contains(b.Benutzername)).ToListAsync();
        var namen = konten.ToDictionary(k => k.Benutzername, k => string.IsNullOrWhiteSpace(k.AnzeigeName) ? k.Benutzername : k.AnzeigeName);

        var stapel = await _db.Stapel.AsNoTracking()
            .Where(s => s.Oeffentlich && s.Karten.Count >= Models.Stapel.MindestKartenZumVeroeffentlichen)
            .OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, s.Beschreibung, Anzahl = s.Karten.Count, s.UserId })
            .ToListAsync();

        var konto = konten.ToDictionary(k => k.Benutzername);
        Stapel = stapel
            .Where(s => konto.ContainsKey(s.UserId))
            .Where(s => Q.Length == 0
                || s.Name.Contains(Q, StringComparison.CurrentCultureIgnoreCase)
                || (s.Beschreibung?.Contains(Q, StringComparison.CurrentCultureIgnoreCase) ?? false)
                || namen[s.UserId].Contains(Q, StringComparison.CurrentCultureIgnoreCase))
            .Take(60)
            .Select(s => new StapelZeile(s.Id, s.Name, s.Beschreibung, s.Anzahl, konto[s.UserId].Id, namen[s.UserId]))
            .ToList();

        var proBesitzer = stapel.GroupBy(s => s.UserId).ToDictionary(g => g.Key, g => g.Count());
        Mitglieder = konten
            .Where(k => Q.Length == 0 || namen[k.Benutzername].Contains(Q, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(k => proBesitzer.GetValueOrDefault(k.Benutzername))
            .ThenBy(k => namen[k.Benutzername], StringComparer.CurrentCultureIgnoreCase)
            .Take(40)
            .Select(k => new MitgliedZeile(k.Id, namen[k.Benutzername],
                namen[k.Benutzername][..1].ToUpper(), IndexModel.AvatarFarbeFuer(k.Benutzername),
                proBesitzer.GetValueOrDefault(k.Benutzername)))
            .ToList();
    }
}
