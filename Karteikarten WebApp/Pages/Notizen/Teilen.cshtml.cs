using System.Security.Cryptography;
using System.ComponentModel.DataAnnotations;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>Besitzer legt fest, ob und wie eine Notiz geteilt wird, und beschreibt ihren Inhalt.</summary>
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("api")]
public class TeilenModel : PageModel
{
    private readonly AppDbContext _db;

    public TeilenModel(AppDbContext db) => _db = db;

    public Notiz Notiz { get; set; } = default!;

    [BindProperty]
    public int Freigabe { get; set; }

    [BindProperty]
    public string Beschreibung { get; set; } = "";

    [BindProperty]
    [Range(1, 90, ErrorMessage = "Bitte eine Ablaufzeit zwischen 1 und 90 Tagen wählen.")]
    public int AblaufTage { get; set; } = 7;

    public bool IstGast => NotizZugriff.IstGast(HttpContext);

    /// <summary>Bei Notizen mit PDF: Bestätigung, dass der Nutzer die Rechte zur Weitergabe hat.</summary>
    [BindProperty]
    public bool RechteBestaetigt { get; set; }

    /// <summary>Gruppe für die öffentliche Liste (nur bei „Öffentlich“ als Sichtbarkeit Pflicht).</summary>
    [BindProperty]
    public string? GruppeWahl { get; set; }

    [BindProperty]
    public string? NeuerGruppenName { get; set; }

    public List<Gruppe> Gruppen { get; set; } = new();
    public string? GruppeFehler { get; set; }

    [TempData]
    public string? Meldung { get; set; }

    private string Benutzer => User.Identity?.Name ?? "";

    public string? LinkUrl => string.IsNullOrEmpty(Notiz.FreigabeToken)
        ? null
        : $"{Request.Scheme}://{Request.Host}/notizen/geteilt/{Notiz.FreigabeToken}";

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        Freigabe = Notiz.Freigabe;
        Beschreibung = Notiz.Beschreibung;
        RechteBestaetigt = Notiz.Freigabe != Notiz.Privat;
        GruppeWahl = Notiz.GruppeId?.ToString();
        AblaufTage = Notiz.FreigabeBis is { } bis
            ? Math.Clamp((int)Math.Ceiling((bis - DateTime.UtcNow).TotalDays), 1, 90) : 7;
        return Page();
    }

    public async Task<IActionResult> OnPostSpeichernAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        var beschreibung = Bereinigt(Beschreibung);
        if (Freigabe is < Notiz.Privat or > Notiz.Oeffentlich || (IstGast && Freigabe == Notiz.Oeffentlich))
            ModelState.AddModelError(nameof(Freigabe), "Für Gäste sind nur private Notizen und Freigaben per Link möglich.");
        if (!ModelState.IsValid)
            return Page();

        if (Freigabe != Notiz.Privat && beschreibung.Length < Notiz.BeschreibungMinLaenge)
        {
            ModelState.AddModelError(nameof(Beschreibung),
                $"Bitte beschreibe kurz, was die Notiz enthält (mindestens {Notiz.BeschreibungMinLaenge} Zeichen).");
            Notiz.Beschreibung = beschreibung;
            return Page();
        }

        if (Freigabe != Notiz.Privat && Notiz.HatPdf && !RechteBestaetigt)
        {
            ModelState.AddModelError(nameof(RechteBestaetigt),
                "Bitte bestätige, dass du die PDF weitergeben darfst.");
            Notiz.Beschreibung = beschreibung;
            return Page();
        }

        if (Freigabe == Notiz.Oeffentlich)
        {
            var (gruppe, fehler) = await GruppenDienst.AufloesenAsync(_db, Benutzer, GruppeWahl, NeuerGruppenName);
            if (gruppe is null)
            {
                GruppeFehler = fehler;
                Notiz.Beschreibung = beschreibung;
                return Page();
            }
            Notiz.Gruppe = gruppe;
        }

        Notiz.Beschreibung = beschreibung;
        Notiz.Freigabe = Freigabe;
        Notiz.FreigabeBis = Freigabe == Notiz.Privat ? null : DateTime.UtcNow.AddDays(AblaufTage);
        if (Freigabe == Notiz.Privat)
            Notiz.FreigabeToken = "";
        else if (string.IsNullOrEmpty(Notiz.FreigabeToken))
            Notiz.FreigabeToken = NeuerToken();

        await _db.SaveChangesAsync();
        Meldung = Freigabe switch
        {
            Notiz.Oeffentlich => "Die Notiz ist jetzt öffentlich sichtbar.",
            Notiz.NurLink => "Die Notiz ist jetzt per Link abrufbar.",
            _ => "Die Notiz ist wieder privat."
        };
        return RedirectToPage(new { id });
    }

    /// <summary>Alter Link wird ungültig, ein neuer Link entsteht.</summary>
    public async Task<IActionResult> OnPostNeuerLinkAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        if (Notiz.Freigabe != Notiz.Privat)
        {
            Notiz.FreigabeToken = NeuerToken();
            await _db.SaveChangesAsync();
            Meldung = "Neuer Link erstellt. Der alte Link funktioniert nicht mehr.";
        }
        return RedirectToPage(new { id });
    }

    /// <summary>Schlägt eine Beschreibung aus dem Anfang des Notiztextes vor.</summary>
    public async Task<IActionResult> OnPostVorschlagAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        Freigabe = Freigabe is >= Notiz.Privat and <= Notiz.Oeffentlich ? Freigabe : Notiz.Freigabe;
        var text = NotizText.AlsText(Notiz.Inhalt).Replace('\n', ' ').Replace('\r', ' ');
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        if (text.Length == 0 && Notiz.HatPdf)
            text = $"PDF-Dokument „{Notiz.PdfName}“";
        Beschreibung = text.Length > 200 ? text[..200].TrimEnd() + " …" : text;
        Notiz.Beschreibung = Beschreibung;
        return Page();
    }

    private async Task<bool> LadenAsync(int id)
    {
        var n = await NotizZugriff.Eigene(_db, HttpContext).FirstOrDefaultAsync(x => x.Id == id);
        if (n is null)
            return false;
        Notiz = n;
        if (!IstGast)
            Gruppen = await GruppenDienst.LadenAsync(_db, Benutzer);
        return true;
    }

    private static string Bereinigt(string? text)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return t.Length > Notiz.BeschreibungMaxLaenge ? t[..Notiz.BeschreibungMaxLaenge] : t;
    }

    private static string NeuerToken()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
}
