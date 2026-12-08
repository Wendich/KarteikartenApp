using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Wetter;

/// <summary>
/// Der ausführliche Wetterbericht: Messwerte, Regenradar, amtliche Warnungen, Stunde für Stunde,
/// zehn Tage Vorhersage und der grobe Trend danach.
/// Die Seite selbst hat keine Daten – sie holt sie im Browser über /wetter/daten (Services/Wetter.cs).
/// Die kurze Fassung steht auf /heute (Pages/Heute/Index).
/// </summary>
public class IndexModel : PageModel
{
}
