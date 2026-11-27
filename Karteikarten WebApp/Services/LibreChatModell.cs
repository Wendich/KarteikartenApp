using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Karteikarten_WebApp.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using Yarp.ReverseProxy.Forwarder;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Karteikarten_WebApp.Services;

public sealed class LibreChatModellTransport : IDisposable
{
    public HttpMessageInvoker Client { get; } = new(new SocketsHttpHandler
    {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(10)
    });

    public void Dispose() => Client.Dispose();
}

public static class LibreChatModell
{
    public static void Endpunkte(WebApplication app)
    {
        app.MapMethods("/internal/librechat/qwen/v1/{**pfad}", ["GET", "POST"],
            async (HttpContext kontext, AppDbContext db, LokaleKi lokal,
                IHttpForwarder proxy, LibreChatModellTransport transport, ILoggerFactory protokolle) =>
        {
            var anmeldung = await kontext.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            var principal = anmeldung.Principal;
            if (!anmeldung.Succeeded || principal is null
                || !principal.GetPresenters().Contains(LibreChatIdentitaet.ClientId)
                || !int.TryParse(principal.GetClaim(Claims.Subject), out var id))
            {
                await kontext.ChallengeAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
                return;
            }
            if (!principal.HasScope("website_api"))
            {
                kontext.Response.StatusCode = StatusCodes.Status403Forbidden;
                await kontext.Response.WriteAsJsonAsync(new
                {
                    error = new { message = "Das Zugriffstoken besitzt keine API-Berechtigung." }
                });
                return;
            }

            var benutzer = await db.Benutzer.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id);
            if (benutzer is null || !lokal.DarfNutzen(benutzer.Benutzername))
            {
                kontext.Response.StatusCode = StatusCodes.Status403Forbidden;
                await kontext.Response.WriteAsJsonAsync(new
                {
                    error = new { message = "Das lokale Modell ist fuer dieses Konto nicht freigeschaltet." }
                });
                return;
            }

            var pfad = kontext.Request.RouteValues["pfad"]?.ToString();
            if (!(kontext.Request.Method == "GET" && pfad == "models")
                && !(kontext.Request.Method == "POST" && pfad == "chat/completions"))
            {
                kontext.Response.StatusCode = StatusCodes.Status404NotFound;
                await kontext.Response.WriteAsJsonAsync(new { error = new { message = "Unbekannter Modell-Endpunkt." } });
                return;
            }

            if (pfad == "chat/completions"
                && !await ModellPruefenAsync(kontext, lokal, transport, protokolle.CreateLogger("LibreChatModell"), true))
            {
                return;
            }
            IDisposable? freigabe = null;
            try
            {
                if (pfad == "chat/completions")
                {
                    freigabe = await ModellBetrieb.FreigabeAsync(kontext.RequestAborted);
                }
            }
            catch (ModellwechselException fehler)
            {
                protokolle.CreateLogger("LibreChatModell").LogWarning(fehler,
                    "Anfrage waehrend Modellwechsel abgewiesen.");
                kontext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await kontext.Response.WriteAsJsonAsync(new { error = new { message = fehler.Message } });
                return;
            }
            using (freigabe)
            {
                if (pfad == "chat/completions"
                    && !await ModellPruefenAsync(kontext, lokal, transport, protokolle.CreateLogger("LibreChatModell")))
                {
                    return;
                }
                var fehler = await proxy.SendAsync(kontext, lokal.BaseUrl.TrimEnd('/') + "/",
                    transport.Client, new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromMinutes(10) },
                    new ModellTransformation(pfad!, lokal.ApiKey));
                if (fehler != ForwarderError.None)
                {
                    var detail = kontext.GetForwarderErrorFeature();
                    protokolle.CreateLogger("LibreChatModell").LogError(detail?.Exception,
                        "Weiterleitung zum lokalen Modell fehlgeschlagen: {Fehler}", fehler);
                }
            }
        }).AllowAnonymous().RequireRateLimiting("librechat-intern");
    }

    private static async Task<bool> ModellPruefenAsync(HttpContext kontext, LokaleKi lokal,
        LibreChatModellTransport transport, ILogger protokoll, bool anfordern = false)
    {
        kontext.Request.EnableBuffering();
        string? modell = null;
        try
        {
            using var daten = await JsonDocument.ParseAsync(kontext.Request.Body,
                cancellationToken: kontext.RequestAborted);
            if (daten.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Die Modellanfrage muss ein JSON-Objekt sein.");
            }
            if (daten.RootElement.TryGetProperty("model", out var auswahl))
            {
                if (auswahl.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(auswahl.GetString()))
                {
                    throw new JsonException("Die Modellauswahl muss eine nichtleere Zeichenfolge sein.");
                }
                modell = auswahl.GetString();
            }
        }
        catch (JsonException)
        {
            kontext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await kontext.Response.WriteAsJsonAsync(new
            {
                error = new { message = "Ungueltige JSON-Anfrage oder Modellauswahl." }
            });
            return false;
        }
        finally
        {
            kontext.Request.Body.Position = 0;
        }
        if (modell is null)
        {
            return true;
        }

        try
        {
            if (anfordern)
            {
                await ModellBetrieb.AnfordernAsync(transport.Client, lokal.BaseUrl, lokal.ApiKey,
                    modell, kontext.RequestAborted);
            }
            if (await ModellBetrieb.IstGeladenAsync(transport.Client, lokal.BaseUrl, lokal.ApiKey,
                    modell, kontext.RequestAborted))
            {
                return true;
            }
            kontext.Response.StatusCode = StatusCodes.Status404NotFound;
            await kontext.Response.WriteAsJsonAsync(new
            {
                error = new
                {
                    message = "Das ausgewaehlte Modell ist derzeit nicht geladen. "
                        + "Auf dem Serverdesktop mit Qwen Modell wechseln das passende Modell laden "
                        + "oder in LibreChat das aktuell geladene Modell auswaehlen.",
                    code = "model_not_active"
                }
            });
            return false;
        }
        catch (ModellwechselException fehler)
        {
            protokoll.LogWarning(fehler, "Automatischer Modellwechsel nicht moeglich.");
            kontext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await kontext.Response.WriteAsJsonAsync(new { error = new { message = fehler.Message } });
            return false;
        }
        catch (Exception fehler) when (fehler is HttpRequestException or JsonException
            || fehler is OperationCanceledException && !kontext.RequestAborted.IsCancellationRequested)
        {
            protokoll.LogWarning(fehler, "Die geladene Modellauswahl konnte nicht geprueft werden.");
            kontext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await kontext.Response.WriteAsJsonAsync(new
            {
                error = new { message = "Der Modellserver ist gerade nicht bereit. Nach dem Modellwechsel erneut versuchen." }
            });
            return false;
        }
    }

    private sealed class ModellTransformation(string pfad, string schluessel) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext kontext,
            HttpRequestMessage anfrage, string ziel, CancellationToken abbruch)
        {
            await base.TransformRequestAsync(kontext, anfrage, ziel, abbruch);
            anfrage.RequestUri = RequestUtilities.MakeDestinationAddress(ziel, "/" + pfad, kontext.Request.QueryString);
            anfrage.Headers.Host = null;
            anfrage.Headers.Remove("Cookie");
            anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", schluessel);
            if (anfrage.Content is not null && kontext.Request.Body.CanSeek)
            {
                anfrage.Content.Headers.ContentLength = kontext.Request.Body.Length;
                anfrage.Headers.TransferEncodingChunked = false;
            }
        }
    }
}
