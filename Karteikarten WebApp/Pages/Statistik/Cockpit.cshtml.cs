using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Statistik;

/// <summary>Master-Cockpit: was gerade auf dem Server läuft und welcher Nutzer zuletzt wo war. Nur für ADM und test, die Daten sammelt <see cref="CockpitSammler"/>.</summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CockpitModel(CockpitSammler sammler) : PageModel
{
    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        if (!StatistikZugriff.DarfCockpit(User)) context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
    public void OnGet() { }
    public async Task<IActionResult> OnGetStandAsync(CancellationToken abbruch) => new JsonResult(await sammler.StandAsync(abbruch));
}
