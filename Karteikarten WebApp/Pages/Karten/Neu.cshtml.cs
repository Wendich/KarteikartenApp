// ### AUSBAUSTAND 2026-10-24-A ###
using System.ComponentModel.DataAnnotations;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Karten;

public class NeuModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;

    public NeuModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    [BindProperty(SupportsGet = true)]
    public int StapelId { get; set; }

    [BindProperty]
    public Karte Karte { get; set; } = new();

    /// <summary>Hochgeladenes Bild für die Vorderseite (optional).</summary>
    [BindProperty]
    public IFormFile? BildVorne { get; set; }

    /// <summary>Hochgeladenes Bild für die Rückseite (optional).</summary>
    [BindProperty]
    public IFormFile? BildHinten { get; set; }

    /// <summary>Alternative zum Upload: Bild-Adresse für die Vorderseite.</summary>
    [BindProperty]
    public string? BildVorneUrl { get; set; }

    /// <summary>Alternative zum Upload: Bild-Adresse für die Rückseite.</summary>
    [BindProperty]
    public string? BildHintenUrl { get; set; }

    /// <summary>
    /// Vom Browser auf Karteikartenformat (3:2) gebrachtes Bild als Daten-URL.
    /// Wird vom Skript in site.js gefüllt und hat Vorrang vor der Originaldatei.
    /// </summary>
    [BindProperty]
    public string? BildVorneDaten { get; set; }

    /// <summary>Wie <see cref="BildVorneDaten"/>, nur für die Rückseite.</summary>
    [BindProperty]
    public string? BildHintenDaten { get; set; }

    /// <summary>Einpass-Art der Vorderseite: contain / cover / original.</summary>
    [BindProperty]
    [Display(Name = "Einpassen")]
    public string BildVorneModus { get; set; } = "contain";

    /// <summary>Einpass-Art der Rückseite: contain / cover / original.</summary>
    [BindProperty]
    [Display(Name = "Einpassen")]
    public string BildHintenModus { get; set; } = "contain";

    public string? StapelName { get; set; }
    public string VokabelKartenJson { get; private set; } = "[]";

    public async Task<IActionResult> OnGetAsync(int stapelId)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == stapelId && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        StapelId = stapelId;
        StapelName = stapel.Name;
        await VokabelKartenLadenAsync(stapelId);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == StapelId && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        StapelName = stapel.Name;

        var kartenAnzahl = await _db.Karten.CountAsync(k => k.StapelId == StapelId);
        if (kartenAnzahl >= Models.Stapel.MaxKartenProStapel)
        {
            ModelState.AddModelError(string.Empty, $"Der Stapel hat bereits das Maximum von {Models.Stapel.MaxKartenProStapel:N0} Karten erreicht. Bitte lege einen neuen Stapel an.");
            await VokabelKartenLadenAsync(StapelId);
            return Page();
        }

        await VokabelKartenLadenAsync(StapelId);

        // Bilder zuerst speichern – so wissen wir, ob eine Seite ohne Text gültig ist.
        string? bildVorne;
        string? bildHinten;
        try
        {
            // Reihenfolge: zugeschnittenes Bild aus dem Browser, sonst die
            // Originaldatei, sonst die angegebene Bild-Adresse.
            bildVorne = await BildSpeicher.SpeichereDatenUrlAsync(BildVorneDaten, _umgebung)
                        ?? await BildSpeicher.SpeichereUploadAsync(BildVorne, _umgebung)
                        ?? await BildSpeicher.LadeVonUrlAsync(BildVorneUrl, _umgebung);
            bildHinten = await BildSpeicher.SpeichereDatenUrlAsync(BildHintenDaten, _umgebung)
                         ?? await BildSpeicher.SpeichereUploadAsync(BildHinten, _umgebung)
                         ?? await BildSpeicher.LadeVonUrlAsync(BildHintenUrl, _umgebung);
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }

        // Leere Textfelder kommen als null an – Datenbankspalten sind NOT NULL.
        Karte.Vorderseite ??= "";
        Karte.Rueckseite ??= "";
        Karte.Hinweis ??= "";

        if (string.IsNullOrWhiteSpace(Karte.Vorderseite) && string.IsNullOrWhiteSpace(bildVorne))
            ModelState.AddModelError("Karte.Vorderseite", "Bitte einen Text oder ein Bild für die Vorderseite angeben.");
        if (string.IsNullOrWhiteSpace(Karte.Rueckseite) && string.IsNullOrWhiteSpace(bildHinten))
            ModelState.AddModelError("Karte.Rueckseite", "Bitte einen Text oder ein Bild für die Rückseite angeben.");

        if (!ModelState.IsValid)
        {
            // Bereits gespeicherte Dateien wieder entfernen, damit nichts verwaist.
            BildSpeicher.LoescheAlle(new[] { bildVorne, bildHinten }, _umgebung);
            return Page();
        }

        Karte.StapelId = StapelId;
        Karte.BildVorderseite = bildVorne ?? "";
        Karte.BildRueckseite = bildHinten ?? "";
        Karte.Box = 1;
        Karte.NaechsteFaelligkeit = DateTime.Now;
        Karte.Erstellt = DateTime.Now;

        _db.Karten.Add(Karte);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Stapel/Detail", new { id = StapelId });
    }

    private async Task VokabelKartenLadenAsync(int stapelId)
    {
        var karten = await _db.Karten
            .Where(k => k.StapelId == stapelId)
            .OrderByDescending(k => k.Id)
            .Take(5000)
            .Select(k => new { front = k.Inhalt!.Vorderseite, back = k.Inhalt.Rueckseite })
            .ToListAsync();
        VokabelKartenJson = System.Text.Json.JsonSerializer.Serialize(karten);
    }
}
