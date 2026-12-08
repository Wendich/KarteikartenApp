using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Werkzeuge;

public class IndexModel : PageModel
{
    public record Werkzeug(string Slug, string Symbol, string Name, string Text, string Gruppe);

    public static readonly Werkzeug[] Alle =
    {
        new("rechner", "🧮", "Wissenschaftlicher Taschenrechner", "Rechnen, Funktionsplot, Matrizen, Statistik und Gleichungslöser.", "Rechnen"),
        new("qr", "▦", "QR-Code-Generator", "QR-Code aus Text oder Link, als PNG speichern.", "Dateien"),
        new("gluecksrad", "🎡", "Glücksrad & Zufallszahl", "Zufallszahl oder Eintrag per Drehrad auslosen.", "Zufall"),
        new("sonne", "☀️", "Sonnenzeiten: Aufgang, Untergang, Taglänge", "Sonnenauf- und -untergang, Taglänge, Dämmerung für jeden Ort – dazu fertiger Code zum Mitnehmen.", "Astronomie"),
    };

    /// <summary>Diese Werkzeuge haben einen eigenen Reiter in der oberen Leiste (nicht im Werkzeuge-Menü).</summary>
    public static readonly (string Slug, string Reiter)[] EigeneReiter =
    {
        ("rechner", "🧮 Taschenrechner"),
        ("gluecksrad", "🎡 Glücksrad"),
        ("qr", "▦ QR-Code"),
        ("sonne", "☀️ Sonnenaufgang"),
    };



    [BindProperty(SupportsGet = true)]
    public string? Tool { get; set; }

    public Werkzeug? Aktuell { get; set; }

    public IActionResult OnGet()
    {
        if (string.IsNullOrEmpty(Tool))
            return Page();
        Aktuell = Alle.FirstOrDefault(w => w.Slug == Tool);
        return Aktuell is null ? NotFound() : Page();
    }
}
