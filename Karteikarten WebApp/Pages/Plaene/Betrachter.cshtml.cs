using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;

namespace Karteikarten_WebApp.Pages.Plaene;

/// <summary>
/// Der Planbetrachter: ein Bauwerk, seine Blätter zum Hineinzoomen und die Aufnahmen
/// desselben Hauses daneben.
///
/// Das Zoomen und Schieben macht wwwroot/js/planbetrachter.js im Browser. Hier wird nur
/// ausgewählt, was angezeigt wird – und abgewiesen, was es nicht gibt.
/// </summary>
public class BetrachterModel(IConfiguration einstellungen) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "haus")]
    public string? Schluessel { get; set; }

    /// <summary>Welches Blatt offen ist (1-basiert in der Anzeige, hier der Listenplatz).</summary>
    [BindProperty(SupportsGet = true, Name = "blatt")]
    public int BlattNummer { get; set; } = 1;

    public PlanBibliothek.Gebaeude Haus { get; private set; } = new();
    public PlanBibliothek.Sammlung? Sammlung { get; private set; }
    public PlanBibliothek.Bild Blatt { get; private set; } = new();

    /// <summary>Platz des offenen Blattes in der Liste, 1-basiert.</summary>
    public int BlattPlatz { get; private set; } = 1;

    public IActionResult OnGet()
    {
        var gefunden = PlanBibliothek.Finden(einstellungen, Schluessel);
        if (gefunden is null || gefunden.Blaetter.Count == 0)
        {
            // Lieber zurück in die Bibliothek als eine Fehlerseite: Die Bibliothek kann neu
            // aufgebaut worden sein, dann zeigt ein alter Verweis ins Leere.
            return RedirectToPage("/Plaene/Index");
        }

        Haus = gefunden;
        Sammlung = PlanBibliothek.SammlungVon(einstellungen, gefunden);
        BlattPlatz = Math.Clamp(BlattNummer, 1, gefunden.Blaetter.Count);
        Blatt = gefunden.Blaetter[BlattPlatz - 1];
        return Page();
    }
}
