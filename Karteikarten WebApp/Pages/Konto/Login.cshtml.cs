using System.ComponentModel.DataAnnotations;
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

[AllowAnonymous]
[EnableRateLimiting("login")]
public class LoginModel : PageModel
{
    private readonly AppDbContext _db;

    public LoginModel(AppDbContext db) => _db = db;

    [BindProperty]
    public string Benutzername { get; set; } = "";

    [BindProperty]
    [DataType(DataType.Password)]
    public string Passwort { get; set; } = "";

    public string? Fehler { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var name = (Benutzername ?? "").Trim();
        var benutzer = await _db.Benutzer.FirstOrDefaultAsync(b => b.Benutzername == name);
        // Auch bei unbekanntem Namen hashen, damit die Antwortzeit nichts verrät.
        var hashOk = benutzer is null
            ? PasswortHasher.Pruefen(Passwort ?? "", PasswortHasher.Hashen("platzhalter")) && false
            : PasswortHasher.Pruefen(Passwort ?? "", benutzer.PasswortHash);
        if (benutzer is null || !hashOk)
        {
            Fehler = "Benutzername oder Passwort ist falsch.";
            return Page();
        }

        var identity = KontoIdentitaet.Erstellen(benutzer);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

        var uebernommen = await NotizZugriff.GastnotizenUebernehmenAsync(_db, HttpContext, benutzer.Benutzername);
        if (uebernommen > 0)
            TempData["Meldung"] = NotizZugriff.UebernahmeMeldung(uebernommen);

        return Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Index");
    }
}
