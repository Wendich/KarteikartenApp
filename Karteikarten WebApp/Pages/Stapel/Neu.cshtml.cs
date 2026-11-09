using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Stapel;

[AllowAnonymous]
public class NeuModel : PageModel
{
    private readonly AppDbContext _db;

    public NeuModel(AppDbContext db) => _db = db;

    [BindProperty]
    public Models.Stapel Stapel { get; set; } = new();

    /// <summary>Statusmeldung (z. B. nach einem PDF-Import) – überlebt den Redirect.</summary>
    [TempData]
    public string? Meldung { get; set; }

    /// <summary>Welcher Reiter beim Rendern geöffnet ist („manuell“ oder „pdf“).</summary>
    public string AktiverTab { get; set; } = "manuell";

    /// <summary>Die hochgeladene Quizlet-PDF für den direkten Stapel-Import.</summary>
    [BindProperty]
    public IFormFile? PdfDatei { get; set; }

    private const long MaxPdfBytes = 20 * 1024 * 1024;

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToPage("/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        var benutzer = User.Identity!.Name!;
        if (!ModelState.IsValid)
        {
            _db.ChangeTracker.Clear();
            return Page();
        }

        Stapel.OrganisationBereinigen();
        Stapel.UserId = benutzer;
        _db.Stapel.Add(Stapel);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Stapel/Detail", new { id = Stapel.Id });
    }

    /// <summary>Legt einen neuen Stapel direkt aus einer Quizlet-PDF an (Titelseite und Kopf-/Fußzeilen werden übersprungen).</summary>
    public async Task<IActionResult> OnPostPdfImportAsync()
    {
        AktiverTab = "pdf";

        if (User.Identity?.IsAuthenticated != true)
            return Challenge();

        if (PdfDatei is null || PdfDatei.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst eine PDF-Datei auswählen.";
            return Page();
        }
        if (PdfDatei.Length > MaxPdfBytes)
        {
            Meldung = "⚠️ Die PDF-Datei darf höchstens 20 MB groß sein.";
            return Page();
        }

        QuizletPdf.Ergebnis ergebnis;
        try
        {
            using var ms = new MemoryStream();
            await PdfDatei.CopyToAsync(ms);
            ms.Position = 0;
            ergebnis = QuizletPdf.Lesen(ms);
        }
        catch (Exception)
        {
            Meldung = "⚠️ Die PDF konnte nicht gelesen werden. Bitte ein Quizlet-Set über „Drucken → Als PDF speichern“ erzeugen.";
            return Page();
        }

        if (ergebnis.Karten.Count == 0)
        {
            Meldung = "⚠️ In der PDF wurden keine Karten gefunden. Erwartet wird ein Quizlet-Set mit der Liste „Terms in this set“.";
            return Page();
        }

        if (ergebnis.Karten.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Import abgelehnt: Die PDF enthält {ergebnis.Karten.Count:N0} Karten, erlaubt sind höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. Bitte das Set vor dem Drucken in mehrere kleinere Sets aufteilen.";
            return Page();
        }

        var name = ergebnis.Titel.Trim();
        if (name.Length == 0)
            name = "Quizlet-Import";
        if (name.Length > 200)
            name = name[..200];

        var stapel = new Models.Stapel
        {
            Name = name,
            UserId = User.Identity!.Name!
        };
        stapel.OrganisationBereinigen();
        _db.Stapel.Add(stapel);
        await _db.SaveChangesAsync();

        var importErgebnis = await KartenImport.KartenHinzufuegenAsync(_db, stapel.Id, ergebnis.Karten);

        Meldung = $"✅ Stapel „{name}“ mit {importErgebnis.Importiert} {KartenImport.KartenText(importErgebnis.Importiert)} aus der Quizlet-PDF angelegt.";
        Meldung += KartenImport.DuplikateSatz(importErgebnis.DuplikateUebersprungen);

        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }
}
