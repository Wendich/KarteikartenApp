using System.Security.Claims;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Karteikarten_WebApp.Services;

public static class KontoIdentitaet
{
    public static ClaimsIdentity Erstellen(Benutzer benutzer) => new(
        [
            new Claim(ClaimTypes.Name, benutzer.Benutzername),
            new Claim(ClaimTypes.NameIdentifier,
                benutzer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
        ],
        CookieAuthenticationDefaults.AuthenticationScheme);
}
