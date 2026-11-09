using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Taschenrechner;

/// <summary>Der Taschenrechner ist ein Werkzeug geworden. Alte Links und Lesezeichen bleiben gültig.</summary>
public class IndexModel : PageModel
{
    public IActionResult OnGet() => RedirectToPagePermanent("/Werkzeuge/Index", new { tool = "rechner" });
}
