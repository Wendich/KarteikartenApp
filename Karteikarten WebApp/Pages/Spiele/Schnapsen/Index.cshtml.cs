using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Spiele.Schnapsen;

/// <summary>Schnapsen (66) für zwei Personen oder gegen einen Bot; ohne Anmeldung spielbar.</summary>
public class IndexModel : PageModel
{
    /// <summary>Raumcode aus einem Einladungslink (nur sechs Ziffern werden übernommen).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Raum { get; set; }

    public void OnGet()
    {
        Raum = Raum is { Length: 6 } r && r.All(char.IsAsciiDigit) ? r : null;
    }
}
