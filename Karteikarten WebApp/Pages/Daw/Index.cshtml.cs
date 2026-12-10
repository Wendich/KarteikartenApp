using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;

namespace Karteikarten_WebApp.Pages.Daw;

/// <summary>
/// Rahmenseite für openDAW. Sie bringt nur eine schmale Leiste und darunter die Anwendung
/// in einem gleichherkünftigen Rahmen (iframe) – absichtlich ohne das übliche Seitenlayout:
///
/// openDAW verlangt eine cross-origin-isolierte Seite (COOP/COEP, siehe OpenDawDienst).
/// „require-corp“ sperrt dabei alles, was von fremden Servern kommt – unser Bootstrap liegt
/// aber auf cdn.jsdelivr.net. Diese Seite benutzt deshalb nur eigenes CSS.
///
/// Die Kopfzeilen setzt die Middleware in Program.cs für alles unter /daw.
/// </summary>
public class IndexModel(IConfiguration einstellungen) : PageModel
{
    public bool Verfuegbar => OpenDawDienst.Verfuegbar(einstellungen);
    public bool QuelltextDa => System.IO.File.Exists(OpenDawDienst.QuellPaket(einstellungen));

    /// <summary>
    /// true, wenn die Handbücher von openDAW mitgebaut wurden. Sie liegen unter /manuals,
    /// weil openDAW in sich fest darauf verweist (siehe OpenDawDienst.HandbuchPfad).
    /// </summary>
    public bool HandbuchDa => OpenDawDienst.HandbuecherDa(einstellungen);

    public void OnGet() { }

    /// <summary>
    /// Das Quellpaket zum Herunterladen. openDAW steht unter AGPL-3.0: Wer die Anwendung über
    /// das Netz benutzt, hat Anspruch auf den Quelltext der laufenden Fassung samt Änderungen.
    /// </summary>
    public IActionResult OnGetQuelltext()
    {
        var paket = OpenDawDienst.QuellPaket(einstellungen);
        return System.IO.File.Exists(paket)
            ? PhysicalFile(paket, "application/gzip", "opendaw-quelltext.tar.gz")
            : NotFound();
    }
}
