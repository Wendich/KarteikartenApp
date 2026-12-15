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
        // Gesperrt: gar nicht erst rechnen. Das stoppt auch Versuche, die über viele
        // IP-Adressen verteilt kommen und deshalb an der Ratenbremse vorbeilaufen.
        if (Anmeldesperre.IstGesperrt(benutzer, out var gesperrtBis))
        {
            Fehler = Anmeldesperre.Meldung(gesperrtBis);
            return Page();
        }
        // Auch bei unbekanntem Namen hashen, damit die Antwortzeit nichts verrät.
        var hashOk = benutzer is null
            ? PasswortHasher.Pruefen(Passwort ?? "", PasswortHasher.Hashen("platzhalter")) && false
            : PasswortHasher.Pruefen(Passwort ?? "", benutzer.PasswortHash);
        if (benutzer is null || !hashOk)
        {
            if (benutzer is not null)
            {
                Anmeldesperre.FehlversuchZaehlen(benutzer);
                await _db.SaveChangesAsync();
            }
            Fehler = "Benutzername oder Passwort ist falsch.";
            return Page();
        }

        // Erfolg: Zähler leeren und einen noch schwach gehashten Wert still anheben.
        var geaendert = Anmeldesperre.Zuruecksetzen(benutzer);
        if (PasswortHasher.MussErneuertWerden(benutzer.PasswortHash))
        {
            benutzer.PasswortHash = PasswortHasher.Hashen(Passwort ?? "");
            geaendert = true;
        }
        if (geaendert)
            await _db.SaveChangesAsync();

        var identity = KontoIdentitaet.Erstellen(benutzer);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

        var uebernommen = await NotizZugriff.GastnotizenUebernehmenAsync(_db, HttpContext, benutzer.Benutzername);
        if (uebernommen > 0)
            TempData["Meldung"] = NotizZugriff.UebernahmeMeldung(uebernommen);

        return Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Index");
    }
}
