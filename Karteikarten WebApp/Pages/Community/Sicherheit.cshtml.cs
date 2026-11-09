using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Community;

/// <summary>Eigene Meldungen, Blockierliste und – nur für konfigurierte Moderatoren – die Meldungsverwaltung.</summary>
public class SicherheitModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _konfiguration;

    public SicherheitModel(AppDbContext db, IConfiguration konfiguration)
    {
        _db = db;
        _konfiguration = konfiguration;
    }

    public record EigeneMeldung(string Vorschau, string Grund, string Status, string Zeit);

    public record BlockZeile(int BenutzerId, string Name);

    public record ModMeldung(int BerichtId, int NachrichtId, string Autor, string Melder, string Inhalt, string Grund,
                             string Status, bool Verborgen, string Zeit);

    public List<EigeneMeldung> Meldungen { get; set; } = new();
    public List<BlockZeile> Blockierte { get; set; } = new();
    public List<ModMeldung> ModMeldungen { get; set; } = new();
    public bool IstModerator { get; set; }

    [BindProperty] public int BerichtId { get; set; }
    [BindProperty] public int BenutzerIdZiel { get; set; }
    [BindProperty] public int NachrichtId { get; set; }

    private string Ich => User.Identity!.Name!;

    public async Task OnGetAsync()
    {
        IstModerator = CommunityRegeln.IstModerator(_konfiguration, Ich);

        var konten = await _db.Benutzer.AsNoTracking().ToDictionaryAsync(b => b.Benutzername);
        string Name(string u) => konten.TryGetValue(u, out var k) && !string.IsNullOrWhiteSpace(k.AnzeigeName) ? k.AnzeigeName : u;
        static string Kurz(string t) => t.Length > 120 ? t[..120] + "…" : t;

        var blockiertNamen = await _db.CommunityBlockierungen.AsNoTracking()
            .Where(b => b.BlockiererId == Ich).Select(b => b.BlockierterId).ToListAsync();
        Blockierte = blockiertNamen.Where(konten.ContainsKey)
            .Select(u => new BlockZeile(konten[u].Id, Name(u))).OrderBy(b => b.Name).ToList();

        // Nur eigene Meldungen; der Nachrichtentext nur, wenn er für mich sichtbar ist.
        var eigene = await _db.CommunityBerichte.AsNoTracking()
            .Where(b => b.MelderId == Ich).OrderByDescending(b => b.Id).Take(50).ToListAsync();
        var eigeneIds = eigene.Select(b => b.NachrichtId).ToList();
        var sichtbar = (await _db.CommunityNachrichten.AsNoTracking()
                .Where(n => eigeneIds.Contains(n.Id) && !n.Verborgen && !blockiertNamen.Contains(n.UserId)).ToListAsync())
            .ToDictionary(n => n.Id);
        Meldungen = eigene.Select(b => new EigeneMeldung(
            sichtbar.TryGetValue(b.NachrichtId, out var n) ? Kurz(n.Inhalt) : "(nicht mehr sichtbar)",
            b.Grund, b.Status, b.Erstellt.ToString("dd.MM.yyyy HH:mm"))).ToList();

        if (!IstModerator)
            return;

        var berichte = await _db.CommunityBerichte.AsNoTracking()
            .OrderBy(b => b.Status == CommunityBericht.Offen ? 0 : 1).ThenByDescending(b => b.Id).Take(100).ToListAsync();
        var ids = berichte.Select(b => b.NachrichtId).ToList();
        var nachrichten = (await _db.CommunityNachrichten.AsNoTracking().Where(n => ids.Contains(n.Id)).ToListAsync())
            .ToDictionary(n => n.Id);
        ModMeldungen = berichte.Where(b => nachrichten.ContainsKey(b.NachrichtId)).Select(b =>
        {
            var n = nachrichten[b.NachrichtId];
            return new ModMeldung(b.Id, n.Id, Name(n.UserId), Name(b.MelderId), Kurz(n.Inhalt), b.Grund,
                b.Status, n.Verborgen, b.Erstellt.ToString("dd.MM.yyyy HH:mm"));
        }).ToList();
    }

    public async Task<IActionResult> OnPostEntblockierenAsync()
    {
        var ziel = await _db.Benutzer.AsNoTracking().FirstOrDefaultAsync(b => b.Id == BenutzerIdZiel);
        if (ziel is not null)
        {
            var eintrag = await _db.CommunityBlockierungen
                .FirstOrDefaultAsync(b => b.BlockiererId == Ich && b.BlockierterId == ziel.Benutzername);
            if (eintrag is not null)
            {
                _db.CommunityBlockierungen.Remove(eintrag);
                await _db.SaveChangesAsync();
            }
        }
        return RedirectToPage();
    }

    public Task<IActionResult> OnPostVerbergenAsync() => ModerierenAsync(true);

    public Task<IActionResult> OnPostWiederherstellenAsync() => ModerierenAsync(false);

    private async Task<IActionResult> ModerierenAsync(bool verbergen)
    {
        if (!CommunityRegeln.IstModerator(_konfiguration, Ich))
            return Forbid();

        var nachricht = await _db.CommunityNachrichten.FirstOrDefaultAsync(n => n.Id == NachrichtId);
        if (nachricht is not null)
        {
            nachricht.Verborgen = verbergen;
            nachricht.VerborgenVon = verbergen ? Ich : null;
            nachricht.VerborgenAm = verbergen ? DateTime.Now : null;

            var berichte = await _db.CommunityBerichte.Where(b => b.NachrichtId == nachricht.Id).ToListAsync();
            foreach (var b in berichte)
            {
                b.Status = verbergen ? CommunityBericht.Erledigt : CommunityBericht.Offen;
                b.BearbeitetVon = verbergen ? Ich : null;
                b.BearbeitetAm = verbergen ? DateTime.Now : null;
            }
            await _db.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostErledigenAsync()
    {
        if (!CommunityRegeln.IstModerator(_konfiguration, Ich))
            return Forbid();

        var bericht = await _db.CommunityBerichte.FirstOrDefaultAsync(b => b.Id == BerichtId);
        if (bericht is not null)
        {
            bericht.Status = CommunityBericht.Erledigt;
            bericht.BearbeitetVon = Ich;
            bericht.BearbeitetAm = DateTime.Now;
            await _db.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
