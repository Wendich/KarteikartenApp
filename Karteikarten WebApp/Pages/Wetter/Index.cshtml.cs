using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Wetter;

/// <summary>
/// Der Wetterreiter: Datum, amtliche Warnungen, Messwerte, Regenradar, Sonnenzeiten,
/// Stunde für Stunde, zehn Tage Vorhersage und der grobe Trend danach.
/// Der frühere Reiter „Heute“ ist hier aufgegangen; /heute leitet nur noch hierher weiter.
/// Die Seite selbst hat keine Daten – sie holt sie im Browser über /wetter/daten (Services/Wetter.cs).
/// </summary>
public class IndexModel : PageModel
{
}
