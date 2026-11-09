using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Konto;

/// <summary>Zeigt den Wiederherstellungscode einmalig an oder erzeugt nach Passwortabfrage einen neuen.</summary>
public class WiederherstellungscodeModel : PageModel
{
    private readonly AppDbContext _db;

    public WiederherstellungscodeModel(AppDbContext db) => _db = db;

    [BindProperty]
    public string Passwort { get; set; } = "";

    public string? Code { get; set; }
    public string? Fehler { get; set; }

    public void OnGet() => Code = TempData["Wiederherstellungscode"] as string;

    public async Task<IActionResult> OnPostAsync()
    {
        var name = User.Identity!.Name!;
        var benutzer = await _db.Benutzer.FirstOrDefaultAsync(b => b.Benutzername == name);
        if (benutzer is null)
            return RedirectToPage("/Konto/Login");

        if (!PasswortHasher.Pruefen(Passwort ?? "", benutzer.PasswortHash))
        {
            Fehler = "Das Passwort ist falsch.";
            return Page();
        }

        Code = Wiederherstellung.NeuerCode();
        benutzer.WiederherstellungsHash = Wiederherstellung.Hashen(Code);
        await _db.SaveChangesAsync();
        return Page();
    }
}
