using System.Security.Claims;
using System.Security.Cryptography;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Konto;

public sealed class PcBrueckeModel(AppDbContext db, PcBrueckeVermittlung vermittlung,
    IWebHostEnvironment umgebung) : PageModel
{
    public string? NeuerSchluessel { get; private set; }
    public DateTime? SchluesselErstellt { get; private set; }
    public bool Verbunden { get; private set; }
    public string VerbindungsInfo { get; private set; } = "";
    public Dictionary<string, (long Groesse, string Sha256)> Dateien { get; } = new();

    /// <summary>Konten, die auf diesem Server die Website entwickeln (wie ENTWICKLER in
    /// deploy/librechat/drei_modelle_aktivieren.py). Sie sehen die Befehle für den Ordner ~/bh-entwicklung.</summary>
    public static readonly string[] Entwickler = ["test", "adm"];

    public const string EntwicklungsOrdner = "~/bh-entwicklung";

    public bool IstEntwickler => Entwickler.Contains(User.Identity?.Name ?? "", StringComparer.OrdinalIgnoreCase);

    private int? BenutzerId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (BenutzerId is null)
            return RedirectToPage("/Konto/Login");
        await LadenAsync();
        return Page();
    }

    public IActionResult OnGetStatus()
    {
        if (BenutzerId is not { } id)
            return Unauthorized();
        Response.Headers.CacheControl = "no-store";
        var verbunden = vermittlung.IstVerbunden(id, out var info);
        return new JsonResult(new { verbunden, info = verbunden ? info : "" });
    }

    public async Task<IActionResult> OnPostNeuAsync()
    {
        if (BenutzerId is not { } id)
            return RedirectToPage("/Konto/Login");
        NeuerSchluessel = await PcBruecke.NeuerSchluesselAsync(db, id);
        vermittlung.Trennen(id);
        Response.Headers.CacheControl = "no-store";
        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostWiderrufenAsync()
    {
        if (BenutzerId is not { } id)
            return RedirectToPage("/Konto/Login");
        await db.PcBrueckeSchluessel.Where(p => p.BenutzerId == id).ExecuteDeleteAsync();
        vermittlung.Trennen(id);
        return RedirectToPage();
    }

    private async Task LadenAsync()
    {
        var id = BenutzerId!.Value;
        SchluesselErstellt = (await db.PcBrueckeSchluessel.AsNoTracking()
            .SingleOrDefaultAsync(p => p.BenutzerId == id))?.Erstellt;
        Verbunden = vermittlung.IstVerbunden(id, out var info);
        VerbindungsInfo = info;
        foreach (var (system, name) in PcBruecke.Downloads)
        {
            var pfad = Path.Combine(PcBruecke.DownloadOrdner(umgebung), name);
            if (!System.IO.File.Exists(pfad))
                continue;
            var pruefsummeDatei = pfad + ".sha256";
            var summe = System.IO.File.Exists(pruefsummeDatei)
                ? System.IO.File.ReadAllText(pruefsummeDatei).Split(' ')[0].Trim()
                : "";
            Dateien[system] = (new FileInfo(pfad).Length, summe);
        }
    }
}
