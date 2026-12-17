using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;

namespace Karteikarten_WebApp.Pages.BildBearbeiten;

/// <summary>
/// Rahmenseite für PhotoCraft (Reiter „✏️ Bild bearbeiten“). Wie die openDAW-Seite: nur eine
/// schmale Leiste und darunter die Anwendung in einem gleichherkünftigen Rahmen, absichtlich
/// ohne das übliche Seitenlayout.
///
/// Grund dafür ist derselbe: Unter „require-corp“ (siehe PhotoCraftDienst) wäre Bootstrap vom
/// CDN blockiert. Diese Seite bringt deshalb nur eigenes CSS mit.
/// </summary>
public class IndexModel(IConfiguration einstellungen) : PageModel
{
    public bool Verfuegbar => PhotoCraftDienst.Verfuegbar(einstellungen);
    public bool LizenzDa => System.IO.File.Exists(PhotoCraftDienst.LizenzDatei(einstellungen));

    public void OnGet() { }

    /// <summary>
    /// Die Lizenztexte zum Nachlesen. PhotoCraft steht unter MIT bzw. Apache-2.0; beide
    /// verlangen, dass der Lizenztext mit der Software weitergegeben wird.
    /// </summary>
    public IActionResult OnGetLizenz()
    {
        var datei = PhotoCraftDienst.LizenzDatei(einstellungen);
        return System.IO.File.Exists(datei)
            ? PhysicalFile(datei, "text/plain; charset=utf-8")
            : NotFound();
    }
}
