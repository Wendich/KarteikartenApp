using System.Text.Json;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Karteikarten_WebApp.Pages.Statistik;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IndexModel(UmamiDienst umami, IOptionsMonitor<UmamiOptionen> optionen, ILogger<IndexModel> log) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int Tage { get; set; } = 7;
    public UmamiBericht? Bericht { get; private set; }
    public string? Fehler { get; private set; }

    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        if (!StatistikZugriff.IstAdm(User))
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken abbruch)
    {
        if (Tage is not (1 or 7 or 30 or 90))
            return BadRequest("Bitte einen Zeitraum von 1, 7, 30 oder 90 Tagen wählen.");
        if (!optionen.CurrentValue.Aktiv || !optionen.CurrentValue.Gueltig)
        {
            Fehler = "Umami ist noch nicht eingerichtet. Starte die lokale Einrichtung gemäß deploy/umami/README.md und danach die Webapp neu.";
            return Page();
        }
        try
        {
            Bericht = await umami.BerichtAsync(Tage, abbruch);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !abbruch.IsCancellationRequested)
        {
            log.LogWarning("Umami-Statistiken konnten nicht geladen werden ({Fehlerart}).", ex.GetType().Name);
            Fehler = "Umami ist nicht erreichbar oder die Anmeldung ist fehlgeschlagen. Prüfe den lokalen Dienst und seine Zugangsdaten. Es werden keine Ersatzwerte angezeigt.";
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        return Page();
    }
}
