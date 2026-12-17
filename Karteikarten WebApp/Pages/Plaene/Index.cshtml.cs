using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;

namespace Karteikarten_WebApp.Pages.Plaene;

/// <summary>
/// „📐 Pläne“: die Planbibliothek – vermessene Architekturpläne fremder Häuser, zu jedem
/// Haus auch Aufnahmen desselben Baus.
///
/// Hier steht nur die Übersicht mit Suche und Ortsfilter; ein einzelnes Haus zeigt
/// <see cref="BetrachterModel"/>. Die Daten kommen aus <see cref="PlanBibliothek"/>, also
/// aus einer JSON-Datei neben den Bildern, nicht aus der Datenbank: Die Bibliothek wird vom
/// Einrichtskript geschrieben und nicht von Besuchern geändert.
/// </summary>
public class IndexModel(IConfiguration einstellungen) : PageModel
{
    /// <summary>Suchwort aus der Adresszeile (?suche=…), damit ein Treffer teilbar bleibt.</summary>
    [BindProperty(SupportsGet = true, Name = "suche")]
    public string? Suche { get; set; }

    /// <summary>Ortsfilter (?ort=Vermont).</summary>
    [BindProperty(SupportsGet = true, Name = "ort")]
    public string? Bundesstaat { get; set; }

    public bool Verfuegbar => PlanBibliothek.Verfuegbar(einstellungen);
    public IReadOnlyList<PlanBibliothek.Gebaeude> Treffer { get; private set; } = [];
    public IReadOnlyList<string> Bundesstaaten { get; private set; } = [];
    public int Gesamt { get; private set; }
    public int BlaetterGesamt { get; private set; }
    public PlanBibliothek.Sammlung? Sammlung { get; private set; }

    public void OnGet()
    {
        var alles = PlanBibliothek.Alles(einstellungen);
        Gesamt = alles.Gebaeude.Count;
        BlaetterGesamt = alles.Gebaeude.Sum(g => g.Blaetter.Count);
        Bundesstaaten = PlanBibliothek.Bundesstaaten(einstellungen);
        Treffer = PlanBibliothek.Suchen(einstellungen, Suche, Bundesstaat);
        Sammlung = alles.Sammlungen.Values.FirstOrDefault();
    }
}
