using System.Security.Claims;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.DawWolke;

/// <summary>
/// Reiter „openDAW-Sicherung“: Token für die Sicherung erzeugen und die gesicherten
/// Projekte herunterladen.
///
/// Warum es die Seite gibt: openDAW speichert Projekte sonst nur im privaten Dateispeicher
/// des Browsers (OPFS). Die hängen damit an genau diesem Browser auf genau diesem Rechner –
/// ein zweiter PC sieht nichts, und „Browserdaten löschen“ nimmt sie mit. Über diese Seite
/// liegen sie stattdessen im Konto (siehe <see cref="Services.DawWolke"/>).
///
/// Der Token wird nur als Hash gespeichert und deshalb genau einmal angezeigt – wie beim
/// Schlüssel der PC-Brücke. Wer ihn verliert, erzeugt einen neuen und trägt ihn auf seinen
/// Rechnern neu ein; der alte gilt dann nicht mehr.
/// </summary>
public sealed class IndexModel(AppDbContext db, IConfiguration einstellungen) : PageModel
{
    public string? NeuerToken { get; private set; }
    public DateTime? TokenErstellt { get; private set; }
    public IReadOnlyList<Services.DawWolke.Projekt> Projekte { get; private set; } = [];
    public long BelegtBytes { get; private set; }
    public long KontingentBytes => Services.DawWolke.Kontingent(einstellungen);

    /// <summary>Die Adresse, die in openDAW eingetragen wird – vollständig, zum Kopieren.</summary>
    public string Adresse => $"{Request.Scheme}://{Request.Host}{Services.DawWolke.EndpunktPfad}";

    private int? BenutzerId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (BenutzerId is null) return RedirectToPage("/Konto/Login");
        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostNeuAsync()
    {
        if (BenutzerId is not { } id) return RedirectToPage("/Konto/Login");
        NeuerToken = await Services.DawWolke.NeuerTokenAsync(db, id);
        Response.Headers.CacheControl = "no-store";
        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostWiderrufenAsync()
    {
        if (BenutzerId is not { } id) return RedirectToPage("/Konto/Login");
        await db.DawWolkeSchluessel.Where(d => d.BenutzerId == id).ExecuteDeleteAsync();
        return RedirectToPage();
    }

    /// <summary>Ein einzelnes Projekt als Bündel (.odb), das openDAW wieder öffnen kann.</summary>
    public IActionResult OnGetBuendel(string? id)
    {
        if (BenutzerId is not { } konto) return Unauthorized();
        if (id is null || !Services.DawWolke.SauberKennung(id)) return NotFound();
        var daten = Services.DawWolke.Buendel(einstellungen, konto, id);
        if (daten is null) return NotFound();
        // Der Name steht im Katalog; die Liste der Seite ist in diesem Aufruf nicht geladen.
        var name = Services.DawWolke.Projekte(einstellungen, konto)
            .FirstOrDefault(p => p.Kennung == id)?.Name;
        return File(daten, "application/octet-stream", DateiName(name ?? id) + ".odb");
    }

    /// <summary>Die ganze Sicherung als ZIP – zum Wegkopieren auf eine eigene Platte.</summary>
    public IActionResult OnGetAlles()
    {
        if (BenutzerId is not { } konto) return Unauthorized();
        var daten = Services.DawWolke.AllesZip(einstellungen, konto);
        return File(daten, "application/zip",
            $"opendaw-sicherung-{DateTime.Now:yyyy-MM-dd}.zip");
    }

    /// <summary>Macht aus einem Projektnamen einen harmlosen Dateinamen.</summary>
    private static string DateiName(string name)
    {
        var sauber = new string(name.Select(z =>
            char.IsLetterOrDigit(z) || z is '-' or '_' or ' ' ? z : '-').ToArray()).Trim();
        return sauber.Length == 0 ? "projekt" : sauber.Length > 60 ? sauber[..60].Trim() : sauber;
    }

    public static string Groesse(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB"
    };

    /// <summary>Datum aus dem Katalog („modified“), wie openDAW es schreibt.</summary>
    public static string Datum(string wert)
        => DateTime.TryParse(wert, out var zeit) ? zeit.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : wert;

    private async Task LadenAsync()
    {
        var id = BenutzerId!.Value;
        TokenErstellt = (await db.DawWolkeSchluessel.AsNoTracking()
            .SingleOrDefaultAsync(d => d.BenutzerId == id))?.Erstellt;
        Projekte = Services.DawWolke.Projekte(einstellungen, id);
        BelegtBytes = Services.DawWolke.BelegtBytes(einstellungen, id);
    }
}
