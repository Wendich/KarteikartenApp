using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Heute;

/// <summary>
/// Der Tagesüberblick ist im Reiter „Wetter“ aufgegangen (Pages/Wetter/Index).
/// Alte Links und Lesezeichen auf /heute bleiben gültig und landen dort – samt Ort aus der Adresse.
/// </summary>
public class IndexModel : PageModel
{
    public IActionResult OnGet(string? breite, string? laenge)
        => breite is not null && laenge is not null
            ? RedirectToPagePermanent("/Wetter/Index", new { breite, laenge })
            : RedirectToPagePermanent("/Wetter/Index");
}
