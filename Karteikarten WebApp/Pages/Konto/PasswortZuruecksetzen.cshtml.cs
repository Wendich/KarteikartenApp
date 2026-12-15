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
public class PasswortZuruecksetzenModel : PageModel
{
    private readonly AppDbContext _db;

    public PasswortZuruecksetzenModel(AppDbContext db) => _db = db;

    [BindProperty] public string Benutzername { get; set; } = "";
    [BindProperty] public string Code { get; set; } = "";
    [BindProperty] public string NeuesPasswort { get; set; } = "";
    [BindProperty] public string PasswortWiederholung { get; set; } = "";

    public string? Fehler { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        const string Allgemein = "Benutzername oder Wiederherstellungscode ist falsch.";
        if (NeuesPasswort != PasswortWiederholung)
        {
            Fehler = "Die Passwörter stimmen nicht überein.";
            return Page();
        }
        if ((NeuesPasswort ?? "").Length < 10 || NeuesPasswort!.Length > 200)
        {
            Fehler = "Das Passwort muss mindestens 10 Zeichen lang sein.";
            return Page();
        }

        var name = (Benutzername ?? "").Trim();
        var benutzer = await _db.Benutzer.FirstOrDefaultAsync(b => b.Benutzername == name);
        // Dieselbe Kontosperre wie bei der Anmeldung: sonst waere das Zuruecksetzen
        // der bequemere Weg, einen Code durchzuprobieren.
        if (Anmeldesperre.IstGesperrt(benutzer, out var gesperrtBis))
        {
            Fehler = Anmeldesperre.Meldung(gesperrtBis);
            return Page();
        }
        // Auch bei unbekanntem Konto rechnen, damit die Antwortzeit nichts verrät.
        var ok = benutzer is null
            ? Wiederherstellung.Pruefen(Code, PasswortHasher.Hashen("platzhalter")) && false
            : Wiederherstellung.Pruefen(Code, benutzer.WiederherstellungsHash);
        if (benutzer is null || !ok)
        {
            if (benutzer is not null)
            {
                Anmeldesperre.FehlversuchZaehlen(benutzer);
                await _db.SaveChangesAsync();
            }
            Fehler = Allgemein;
            return Page();
        }
        Anmeldesperre.Zuruecksetzen(benutzer);

        var neuerCode = Wiederherstellung.NeuerCode();
        benutzer.PasswortHash = PasswortHasher.Hashen(NeuesPasswort);
        benutzer.WiederherstellungsHash = Wiederherstellung.Hashen(neuerCode);
        await _db.SaveChangesAsync();

        var identity = KontoIdentitaet.Erstellen(benutzer);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        var uebernommen = await NotizZugriff.GastnotizenUebernehmenAsync(_db, HttpContext, benutzer.Benutzername);
        if (uebernommen > 0)
            TempData["Meldung"] = NotizZugriff.UebernahmeMeldung(uebernommen);
        TempData["Wiederherstellungscode"] = neuerCode;
        return RedirectToPage("/Konto/Wiederherstellungscode");
    }
}
