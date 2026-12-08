using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Heute;

/// <summary>
/// Kurzer Tagesüberblick: Datum, aktuelles Wetter, Warnungen und Sonnenzeiten.
/// Holt dieselben Daten wie der ausführliche Bericht (/wetter, Services/Wetter.cs) über
/// /wetter/daten; gezeichnet wird nur, was auf dieser Seite vorhanden ist (wwwroot/js/wetter.js).
/// </summary>
public class IndexModel : PageModel
{
}
