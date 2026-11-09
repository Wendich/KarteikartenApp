using System.ComponentModel.DataAnnotations;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>Legt eine Notiz an, die nur aus einer PDF besteht (zum Aufbewahren oder Veröffentlichen).</summary>
[RequestSizeLimit(PdfSpeicher.MaxBytes + 1024 * 1024)]
public class PdfNeuModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;

    public PdfNeuModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    [BindProperty]
    [StringLength(200)]
    public string? Titel { get; set; }

    [BindProperty]
    public IFormFile? Pdf { get; set; }

    [BindProperty]
    public bool Veroeffentlichen { get; set; }

    public string? Fehler { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var benutzer = User.Identity!.Name!;
        try
        {
            var (datei, name, groesse) = await PdfSpeicher.SpeichernAsync(Pdf, benutzer, _db, _umgebung);
            var titel = (Titel ?? "").Trim();
            if (titel.Length == 0)
                titel = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
            if (titel.Length > 200)
                titel = titel[..200];

            var notiz = new Notiz
            {
                Titel = titel,
                Inhalt = "",
                UserId = benutzer,
                PdfDatei = datei,
                PdfName = name,
                PdfGroesse = groesse,
                Erstellt = DateTime.Now,
                Geaendert = DateTime.Now
            };
            _db.Notizen.Add(notiz);
            await _db.SaveChangesAsync();

            // Zum Veröffentlichen geht es direkt weiter zur Freigabe (dort Beschreibung und Sichtbarkeit).
            return Veroeffentlichen
                ? RedirectToPage("/Notizen/Teilen", new { id = notiz.Id })
                : RedirectToPage("/Notizen/Bearbeiten", new { id = notiz.Id });
        }
        catch (InvalidOperationException ex)
        {
            Fehler = ex.Message;
            return Page();
        }
    }
}
