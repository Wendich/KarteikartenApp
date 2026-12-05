using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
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
public class RegistrierenModel : PageModel
{
    private readonly AppDbContext _db;

    public RegistrierenModel(AppDbContext db) => _db = db;

    [BindProperty]
    public string Benutzername { get; set; } = "";

    [BindProperty]
    [DataType(DataType.Password)]
    public string Passwort { get; set; } = "";

    [BindProperty]
    [DataType(DataType.Password)]
    public string PasswortWiederholung { get; set; } = "";

    public string? Fehler { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Benutzername = Benutzername?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(Benutzername) || string.IsNullOrEmpty(Passwort))
        {
            Fehler = "Benutzername und Passwort dürfen nicht leer sein.";
            return Page();
        }

        if (Benutzername.Length > 50 || Passwort.Length > 200)
        {
            Fehler = "Benutzername oder Passwort ist zu lang.";
            return Page();
        }

        if (Passwort.Length < 10)
        {
            Fehler = "Das Passwort muss mindestens 10 Zeichen lang sein.";
            return Page();
        }

        if (!string.Equals(Passwort, PasswortWiederholung ?? "", StringComparison.Ordinal))
        {
            Fehler = "Die beiden Passwörter stimmen nicht überein.";
            return Page();
        }

        var existiert = await _db.Benutzer.AnyAsync(b => b.Benutzername == Benutzername);
        if (existiert)
        {
            Fehler = "Dieser Benutzername ist bereits vergeben.";
            return Page();
        }

        var code = Wiederherstellung.NeuerCode();
        var benutzer = new Benutzer
        {
            Benutzername = Benutzername,
            AnzeigeName = Benutzername,
            PasswortHash = PasswortHasher.Hashen(Passwort),
            WiederherstellungsHash = Wiederherstellung.Hashen(code),
            Erstellt = DateTime.Now
        };
        _db.Benutzer.Add(benutzer);
        await _db.SaveChangesAsync();

        // Direkt nach der Registrierung anmelden.
        var identity = KontoIdentitaet.Erstellen(benutzer);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        var uebernommen = await NotizZugriff.GastnotizenUebernehmenAsync(_db, HttpContext, benutzer.Benutzername);
        if (uebernommen > 0)
            TempData["Meldung"] = NotizZugriff.UebernahmeMeldung(uebernommen);

        TempData["Wiederherstellungscode"] = code;
        return RedirectToPage("/Konto/Wiederherstellungscode");
    }
}
