using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Spiele.Blockerino;

public sealed class IndexModel(IWebHostEnvironment umgebung) : PageModel
{
    public IActionResult OnGet()
    {
        var datei = umgebung.WebRootFileProvider.GetFileInfo("spiele/blockerino/index.html");
        return datei.Exists
            ? File(datei.CreateReadStream(), "text/html; charset=utf-8")
            : NotFound();
    }
}
