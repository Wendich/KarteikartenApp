using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>Schreibgeschützte Ansicht einer geteilten Notiz (Link oder öffentlich), auch ohne Konto.</summary>
[AllowAnonymous]
[EnableRateLimiting("api")]
public class GeteiltModel : PageModel
{
    private readonly AppDbContext _db;

    private readonly IWebHostEnvironment _umgebung;

    public GeteiltModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    public Notiz Notiz { get; set; } = default!;

    public string InhaltSicher { get; set; } = "";

    public bool IstBesitzer => NotizZugriff.IstBesitzer(Notiz, HttpContext);

    [TempData]
    public string? Meldung { get; set; }

    public async Task<IActionResult> OnGetAsync(string token)
    {
        if (!await LadenAsync(token))
            return NotFound();
        return Page();
    }

    /// <summary>PDF der geteilten Notiz anzeigen oder herunterladen (nur wenn die Notiz freigegeben ist).</summary>
    public async Task<IActionResult> OnGetPdfAsync(string token, bool herunterladen)
    {
        if (!await LadenAsync(token) || !Notiz.HatPdf)
            return NotFound();

        var pfad = PdfSpeicher.AuslieferungVorbereiten(Notiz, _umgebung, Response);
        if (pfad is null)
            return NotFound();
        return new PhysicalFileResult(pfad, "application/pdf") { FileDownloadName = herunterladen ? Notiz.PdfName : null, EnableRangeProcessing = true };
    }

    /// <summary>Kopiert die geteilte Notiz in die eigenen Notizen des angemeldeten Nutzers.</summary>
    public async Task<IActionResult> OnPostKopierenAsync(string token)
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToPage("/Konto/Login", new { returnUrl = $"/notizen/geteilt/{token}" });

        if (!await LadenAsync(token))
            return NotFound();

        var pdfKopie = Notiz.HatPdf ? PdfSpeicher.Kopieren(Notiz.PdfDatei, _umgebung) : null;
        var kopie = new Notiz
        {
            PdfDatei = pdfKopie ?? "",
            PdfName = pdfKopie is null ? "" : Notiz.PdfName,
            PdfGroesse = pdfKopie is null ? 0 : Notiz.PdfGroesse,
            Titel = Notiz.Titel.Length > 190 ? Notiz.Titel[..190] : Notiz.Titel,
            Inhalt = InhaltSicher,
            Tags = Notiz.Tags,
            Farbe = Notiz.Farbe,
            UserId = User.Identity.Name!,
            Erstellt = DateTime.Now,
            Geaendert = DateTime.Now
        };
        _db.Notizen.Add(kopie);
        await _db.SaveChangesAsync();
        return RedirectToPage("/Notizen/Bearbeiten", new { id = kopie.Id });
    }

    private async Task<bool> LadenAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64)
            return false;

        // Groß-/Kleinschreibung egal: erzeugte Links werden kleingeschrieben, ältere Schlüssel waren gemischt.
        var klein = token.ToLowerInvariant();
        var jetzt = DateTime.UtcNow;
        var n = await _db.Notizen.AsNoTracking()
            .FirstOrDefaultAsync(x => x.FreigabeToken.ToLower() == klein && x.Freigabe != Notiz.Privat
                && (x.FreigabeBis == null || x.FreigabeBis > jetzt)
                && (x.GastBesitzHash == "" || (x.Freigabe == Notiz.NurLink && x.FreigabeBis != null)));
        if (n is null)
            return false;

        Notiz = n;
        InhaltSicher = HtmlBereinigung.Bereinigen(n.Inhalt);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        // Nur-Link-Notizen sollen nicht in Suchmaschinen landen.
        if (n.Freigabe == Notiz.NurLink)
            ViewData["Robots"] = "noindex, nofollow";
        return true;
    }
}
