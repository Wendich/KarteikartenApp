using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Karteikarten_WebApp.Services;

public static class UmamiEndpunkte
{
    public static void MapUmamiErfassung(this WebApplication app)
    {
        app.MapPost("/statistik/erfassen", async (HttpContext kontext, UmamiDienst dienst,
            IOptionsMonitor<UmamiOptionen> optionen, ILogger<UmamiDienst> log, CancellationToken abbruch) =>
        {
            kontext.Response.Headers.CacheControl = "no-store";
            var origin = kontext.Request.Headers.Origin.ToString();
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var herkunft)
                || !string.Equals(herkunft.Authority, kontext.Request.Host.Value, StringComparison.OrdinalIgnoreCase)
                || herkunft.Scheme != kontext.Request.Scheme)
                return Results.Problem("Fremde Herkunft ist nicht erlaubt.", statusCode: StatusCodes.Status403Forbidden);
            if (kontext.Request.Headers["DNT"] == "1" || kontext.Request.Headers["Sec-GPC"] == "1"
                || StatistikZugriff.IstAdm(kontext.User))
                return Results.NoContent();
            var option = optionen.CurrentValue;
            if (!option.Aktiv || !option.Gueltig)
                return Results.Problem("Umami ist noch nicht eingerichtet.", statusCode: StatusCodes.Status503ServiceUnavailable);
            if (!string.Equals(kontext.Request.Host.Host, option.Domain, StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest("Diese Domain wird nicht erfasst.");
            if (!kontext.Request.HasJsonContentType())
                return Results.Problem("JSON wird erwartet.", statusCode: StatusCodes.Status415UnsupportedMediaType);
            if (kontext.Request.ContentLength > 1024)
                return Results.Problem("Die Statistik-Anfrage ist zu groß.", statusCode: StatusCodes.Status413PayloadTooLarge);
            if (kontext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } groesse)
                groesse.MaxRequestBodySize = 1024;
            try
            {
                var daten = await kontext.Request.ReadFromJsonAsync<UmamiErfassung>(abbruch);
                if (daten?.Seite is null || !StatistikSeiten.Erlaubt.ContainsKey(daten.Seite))
                    return Results.BadRequest("Nur allgemeine, freigegebene Seiten können erfasst werden.");
                await dienst.ErfassenAsync(daten.Seite, kontext, abbruch);
                return Results.NoContent();
            }
            catch (JsonException)
            {
                return Results.BadRequest("Ungültige Statistik-Anfrage.");
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return Results.Problem("Die Statistik-Anfrage ist zu groß.", statusCode: StatusCodes.Status413PayloadTooLarge);
            }
            catch (Exception ex) when (ex is HttpRequestException
                || ex is OperationCanceledException && !abbruch.IsCancellationRequested)
            {
                log.LogWarning("Umami-Erfassung nicht erreichbar ({Fehlerart}).", ex.GetType().Name);
                return Results.Problem("Umami ist momentan nicht erreichbar.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).AllowAnonymous().RequireRateLimiting("statistik");
    }
}
