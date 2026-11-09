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

        var claims = new List<Claim> { new(ClaimTypes.Name, benutzer.Benutzername) };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

        return RedirectToPage("/Index");
    }
}
