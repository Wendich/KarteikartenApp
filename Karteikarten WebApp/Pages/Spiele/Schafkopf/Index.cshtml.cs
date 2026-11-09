using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Spiele.Schafkopf;

/// <summary>Seite im BlueprintHub-Layout, die das Schafkopf-Spiel einbettet.</summary>
public class IndexModel : PageModel
{
    /// <summary>Tischname aus einem Einladungslink; wird an das Spielfeld weitergegeben.</summary>
    [Microsoft.AspNetCore.Mvc.BindProperty(SupportsGet = true)]
    public string? Tisch { get; set; }

    public void OnGet()
    {
        Tisch = string.IsNullOrWhiteSpace(Tisch) || Tisch.Length > 30 || Tisch.Any(char.IsControl) ? null : Tisch.Trim();
    }
}
