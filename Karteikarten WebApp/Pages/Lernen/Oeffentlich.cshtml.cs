using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Lernen;

/// <summary>Öffentliche Stapel ohne Konto lernen; der Fortschritt bleibt im Browser.</summary>
[AllowAnonymous]
[EnableRateLimiting("api")]
public class OeffentlichModel : PageModel
{
    private readonly AppDbContext _db;

    public OeffentlichModel(AppDbContext db) => _db = db;

    public record KarteDto(int Id, string V, string H, string BV, string BH);

    [BindProperty]
    public string Grund { get; set; } = "";

    [TempData]
    public string? Meldung { get; set; }

    public Models.Stapel? Stapel { get; set; }
    public List<KarteDto> Karten { get; set; } = new();

    /// <summary>Anzahl aller Karten des Stapels (Karten enthält nur den ersten Block).</summary>
    public int Gesamt { get; set; }

    public const int Portion = 100;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Stapel = await _db.Stapel.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && s.Oeffentlich
                && s.Karten.Count >= Models.Stapel.MindestKartenZumVeroeffentlichen);
        if (Stapel is null)
            return NotFound();

        Gesamt = await _db.Karten.CountAsync(k => k.StapelId == id);
        Karten = await KartenAbAsync(id, 0);
        return Page();
    }

    /// <summary>Lädt den nächsten Block Karten (nach der zuletzt bekannten Karten-Id) für das Lernen.</summary>
    public async Task<IActionResult> OnGetKartenAsync(int id, int nach)
    {
        var offen = await _db.Stapel.AsNoTracking().AnyAsync(s => s.Id == id && s.Oeffentlich
            && s.Karten.Count >= Models.Stapel.MindestKartenZumVeroeffentlichen);
        if (!offen)
            return NotFound();

        return new JsonResult(await KartenAbAsync(id, Math.Max(0, nach)),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    }

    private Task<List<KarteDto>> KartenAbAsync(int stapelId, int nachId) => _db.Karten.AsNoTracking()
        .Where(k => k.StapelId == stapelId && k.Id > nachId)
        .OrderBy(k => k.Id)
        .Take(Portion)
        .Select(k => new KarteDto(k.Id, k.Inhalt!.Vorderseite, k.Inhalt.Rueckseite, k.Inhalt.BildVorderseite, k.Inhalt.BildRueckseite))
        .ToListAsync();

    /// <summary>
    /// Kopiert einen öffentlichen Stapel in das eigene Konto. Die Karten verweisen auf dieselben
    /// Inhalte wie das Original (keine doppelte Speicherung); Lernstand und Gruppen beginnen neu.
    /// </summary>
    public async Task<IActionResult> OnPostKopierenAsync(int id)
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToPage("/Konto/Login");

        var benutzer = User.Identity.Name!;
        var quelle = await _db.Stapel.AsNoTracking().Include(s => s.Gruppe).FirstOrDefaultAsync(s => s.Id == id && s.Oeffentlich);
        if (quelle is null)
            return NotFound();

        if (await _db.Stapel.CountAsync(s => s.UserId == benutzer) >= 200)
        {
            Meldung = "Du hast die maximale Anzahl an Stapeln erreicht.";
            return RedirectToPage(new { id });
        }

        var vorlagen = await _db.Karten.AsNoTracking()
            .Where(k => k.StapelId == id)
            .OrderBy(k => k.Id)
            .Select(k => new { k.InhaltId, k.SpracheVorne, k.SpracheHinten, k.Hinweis })
            .ToListAsync();

        if (vorlagen.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"Dieser Stapel enthält {vorlagen.Count:N0} Karten und überschreitet damit das Maximum von {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel – Kopieren ist nicht möglich.";
            return RedirectToPage(new { id });
        }

        var kopie = new Models.Stapel
        {
            Name = quelle.Name,
            Beschreibung = quelle.Beschreibung,
            // Kopien landen in einer gleichnamigen eigenen Kategorie (sonst „Allgemein“).
            Gruppe = await GruppenDienst.FindenOderAnlegenAsync(_db, benutzer,
                await _db.Gruppen.Where(g => g.Id == quelle.GruppeId).Select(g => g.Name).FirstOrDefaultAsync() ?? ""),
            Tags = quelle.Tags,
            UserId = benutzer,
            Oeffentlich = false
        };
        kopie.OrganisationBereinigen();

        var jetzt = DateTime.Now;
        foreach (var v in vorlagen)
        {
            kopie.Karten.Add(new Karte
            {
                InhaltId = v.InhaltId,
                SpracheVorne = v.SpracheVorne,
                SpracheHinten = v.SpracheHinten,
                Hinweis = v.Hinweis,
                Box = 1,
                NaechsteFaelligkeit = jetzt,
                Erstellt = jetzt
            });
        }
        _db.Stapel.Add(kopie);
        await _db.SaveChangesAsync();

        TempData["Meldung"] = $"📋 „{kopie.Name}“ wurde mit {vorlagen.Count} Karten in deine Stapel kopiert. Du kannst ihn jetzt bearbeiten.";
        return RedirectToPage("/Stapel/Detail", new { id = kopie.Id });
    }

    /// <summary>Meldet einen öffentlichen Stapel (auch ohne Konto).</summary>
    public async Task<IActionResult> OnPostMeldenAsync(int id)
    {
        var existiert = await _db.Stapel.AnyAsync(s => s.Id == id && s.Oeffentlich);
        if (!existiert)
            return NotFound();

        var grund = (Grund ?? "").Trim();
        if (grund.Length < 3)
        {
            Meldung = "Bitte kurz beschreiben, was nicht in Ordnung ist.";
            return RedirectToPage(new { id });
        }
        if (grund.Length > 500)
            grund = grund[..500];

        var offen = await _db.StapelBerichte.CountAsync(b => b.StapelId == id && b.Status == "offen");
        if (offen < 200)
        {
            _db.StapelBerichte.Add(new Models.StapelBericht
            {
                StapelId = id,
                MelderId = User.Identity?.IsAuthenticated == true ? User.Identity.Name! : "anonym",
                Grund = grund
            });
            await _db.SaveChangesAsync();
        }

        Meldung = "Danke, die Meldung wurde gespeichert und wird geprüft.";
        return RedirectToPage(new { id });
    }
}
