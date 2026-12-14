// ### AUSBAUSTAND 2026-10-24-A ###
using System.ComponentModel.DataAnnotations;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Karten;

public class BearbeitenModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;

    public BearbeitenModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    [BindProperty]
    public Karte Karte { get; set; } = new();

    /// <summary>Neues Bild für die Vorderseite (ersetzt das bisherige).</summary>
    [BindProperty]
    public IFormFile? BildVorne { get; set; }

    /// <summary>Neues Bild für die Rückseite (ersetzt das bisherige).</summary>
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

    [BindProperty]
    [Display(Name = "Bild entfernen")]
    public bool BildVorneEntfernen { get; set; }

    [BindProperty]
    [Display(Name = "Bild entfernen")]
    public bool BildHintenEntfernen { get; set; }

    /// <summary>Bisher gespeichertes Bild (für die Anzeige im Formular).</summary>
    public string? AktuellBildVorne { get; set; }
    public string? AktuellBildHinten { get; set; }

    public string? StapelName { get; set; }
    public int StapelId { get; set; }
    public string VokabelKartenJson { get; private set; } = "[]";

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var karte = await _db.Karten.Include(k => k.Stapel)
            .FirstOrDefaultAsync(k => k.Id == id && k.Stapel!.UserId == User.Identity!.Name!);
        if (karte is null)
            return NotFound();

        Karte = karte;
        StapelId = karte.StapelId;
        StapelName = (await _db.Stapel.FirstOrDefaultAsync(s => s.Id == karte.StapelId))?.Name;
        AktuellBildVorne = karte.BildVorderseite;
        AktuellBildHinten = karte.BildRueckseite;
        await VokabelKartenLadenAsync(karte.StapelId, karte.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var existing = await _db.Karten.Include(k => k.Stapel)
            .FirstOrDefaultAsync(k => k.Id == Karte.Id && k.Stapel!.UserId == User.Identity!.Name!);
        if (existing is null)
            return NotFound();

        StapelId = existing.StapelId;
        StapelName = (await _db.Stapel.FirstOrDefaultAsync(s => s.Id == StapelId))?.Name;
        AktuellBildVorne = existing.BildVorderseite;
        AktuellBildHinten = existing.BildRueckseite;
        await VokabelKartenLadenAsync(StapelId, existing.Id);

        // Neue Bilder einlesen (Upload hat Vorrang vor der Adresse).
        string? neuVorne;
        string? neuHinten;
        try
        {
            // Reihenfolge: zugeschnittenes Bild aus dem Browser, sonst die
            // Originaldatei, sonst die angegebene Bild-Adresse.
            neuVorne = await BildSpeicher.SpeichereDatenUrlAsync(BildVorneDaten, _umgebung)
                       ?? await BildSpeicher.SpeichereUploadAsync(BildVorne, _umgebung)
                       ?? await BildSpeicher.LadeVonUrlAsync(BildVorneUrl, _umgebung);
            neuHinten = await BildSpeicher.SpeichereDatenUrlAsync(BildHintenDaten, _umgebung)
                        ?? await BildSpeicher.SpeichereUploadAsync(BildHinten, _umgebung)
                        ?? await BildSpeicher.LadeVonUrlAsync(BildHintenUrl, _umgebung);
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }

        // So sähe die Karte nach dem Speichern aus – daraus ergibt sich die Pflichtprüfung.
        var bildVorneDanach = neuVorne ?? (BildVorneEntfernen ? "" : existing.BildVorderseite);
        var bildHintenDanach = neuHinten ?? (BildHintenEntfernen ? "" : existing.BildRueckseite);

        if (string.IsNullOrWhiteSpace(Karte.Vorderseite) && string.IsNullOrWhiteSpace(bildVorneDanach))
            ModelState.AddModelError("Karte.Vorderseite", "Bitte einen Text oder ein Bild für die Vorderseite angeben.");
        if (string.IsNullOrWhiteSpace(Karte.Rueckseite) && string.IsNullOrWhiteSpace(bildHintenDanach))
            ModelState.AddModelError("Karte.Rueckseite", "Bitte einen Text oder ein Bild für die Rückseite angeben.");

        if (!ModelState.IsValid)
        {
            BildSpeicher.LoescheAlle(new[] { neuVorne, neuHinten }, _umgebung);
            return Page();
        }

        existing.Vorderseite = Karte.Vorderseite ?? "";
        existing.Rueckseite = Karte.Rueckseite ?? "";
        existing.SpracheVorne = Karte.SpracheVorne;
        existing.SpracheHinten = Karte.SpracheHinten;

        // Altes Bild nur löschen, wenn es ersetzt oder entfernt wurde und kein anderer Inhalt es nutzt.
        var alteBilder = new List<string?>();
        if (bildVorneDanach != existing.BildVorderseite)
        {
            alteBilder.Add(existing.BildVorderseite);
            existing.BildVorderseite = bildVorneDanach;
        }
        if (bildHintenDanach != existing.BildRueckseite)
        {
            alteBilder.Add(existing.BildRueckseite);
            existing.BildRueckseite = bildHintenDanach;
        }

        // Lern-Gruppe geändert? Dann den Lernstand an die neue Gruppe anpassen: Die Gruppe gibt
        // die Stabilität vor, FSRS rechnet von dort aus weiter (wie beim Einstufen im Lernmodus).
        var neueBox = KarteGruppe.BoxKlammern(Karte.Box);
        if (neueBox != existing.Box)
        {
            existing.Box = neueBox;
            existing.Stabilitaet = KarteGruppe.StabilitaetFuerBox(neueBox);
            if (existing.Schwierigkeit <= 0)
                existing.Schwierigkeit = 5;
            existing.NaechsteFaelligkeit = DateTime.Now.AddDays(Fsrs.AbstandTage(existing.Stabilitaet));
        }

        await _db.SaveChangesAsync();
        await InhaltPflege.AufraeumenAsync(_db, alteBilder, _umgebung);

        return RedirectToPage("/Stapel/Detail", new { id = StapelId });
    }

    private async Task VokabelKartenLadenAsync(int stapelId, int aktuelleKarteId)
    {
        var karten = await _db.Karten
            .Where(k => k.StapelId == stapelId && k.Id != aktuelleKarteId)
            .OrderByDescending(k => k.Id)
            .Take(5000)
            .Select(k => new { front = k.Inhalt!.Vorderseite, back = k.Inhalt.Rueckseite })
            .ToListAsync();
        VokabelKartenJson = System.Text.Json.JsonSerializer.Serialize(karten);
    }
}
