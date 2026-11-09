using System.Security.Claims;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Konto;

[Authorize]
[EnableRateLimiting("login")]
public class PasswortAendernModel : PageModel
{
    private readonly AppDbContext _db;

    public PasswortAendernModel(AppDbContext db) => _db = db;

    [BindProperty] public string AktuellesPasswort { get; set; } = "";
    [BindProperty] public string NeuesPasswort { get; set; } = "";
    [BindProperty] public string PasswortWiederholung { get; set; } = "";

    public string? Fehler { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        var neuesPasswort = NeuesPasswort ?? "";
        var passwortWiederholung = PasswortWiederholung ?? "";
        if (neuesPasswort != passwortWiederholung)
        {
            Fehler = "Die neuen Passwörter stimmen nicht überein.";
            return Page();
        }
        if (neuesPasswort.Length < 10 || neuesPasswort.Length > 200)
        {
            Fehler = "Das neue Passwort muss mindestens 10 Zeichen lang sein.";
            return Page();
        }

        var name = User.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrWhiteSpace(name))
            return Challenge();

        var benutzer = await _db.Benutzer.FirstOrDefaultAsync(b => b.Benutzername == name);
        if (benutzer is null)
            return Challenge();

        if (!PasswortHasher.Pruefen(AktuellesPasswort ?? "", benutzer.PasswortHash))
        {
            Fehler = "Das aktuelle Passwort ist falsch.";
            return Page();
        }

        benutzer.PasswortHash = PasswortHasher.Hashen(neuesPasswort);
        await _db.SaveChangesAsync();

        var identity = new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Name, benutzer.Benutzername) },
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));

        TempData["Meldung"] = "Dein Passwort wurde geändert.";
        return RedirectToPage("/Index");
    }
}
