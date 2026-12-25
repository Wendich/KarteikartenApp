using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    /// <summary>
    /// Bringt die Chatverlauf-Rollen in die Form, die strenge Chat-Vorlagen (z. B. Devstral/Mistral) verlangen:
    /// höchstens eine Systemnachricht ganz am Anfang, danach abwechselnd user/assistant. LibreChat schickt
    /// teils mehrere Systemnachrichten (Agent-Anweisungen, MCP-Hinweise) oder zwei Nutzernachrichten hintereinander.
    /// Werkzeugaufrufe (assistant mit tool_calls) und Werkzeugergebnisse (tool) bleiben unverändert.
    /// Gibt true zurück, wenn etwas geändert wurde.
    /// </summary>
    public static bool NachrichtenOrdnen(JsonObject anfrage)
    {
        if (anfrage["messages"] is not JsonArray nachrichten || nachrichten.Count == 0)
            return false;
        var geaendert = false;
        JsonObject? system = null;
        var rest = new List<JsonObject>();
        foreach (var eintrag in nachrichten)
        {
            if (eintrag is not JsonObject n)
                return false; // Unbekannte Form: lieber unverändert weiterreichen.
            var rolle = n["role"]?.GetValue<string>();
            if (rolle is "system" or "developer")
            {
                if (system is null)
                {
                    system = (JsonObject)n.DeepClone();
                    system["role"] = "system";
                    if (rest.Count > 0 || rolle != "system") geaendert = true;
                }
                else
                {
                    system["content"] = InhaltVerbinden(system["content"], n["content"]);
                    geaendert = true;
                }
                continue;
            }
            var vorher = rest.Count > 0 ? rest[^1] : null;
            if (vorher is not null && rolle is "user" or "assistant"
                && vorher["role"]?.GetValue<string>() == rolle
                && vorher["tool_calls"] is null && n["tool_calls"] is null)
            {
                vorher["content"] = InhaltVerbinden(vorher["content"], n["content"]);
                geaendert = true;
                continue;
            }
            rest.Add((JsonObject)n.DeepClone());
        }
        if (!geaendert)
            return false;
        var neu = new JsonArray();
        if (system is not null) neu.Add(system);
        foreach (var n in rest) neu.Add(n);
        anfrage["messages"] = neu;
        return true;
    }

    /// <summary>
    /// gpt-oss denkt ohne Angabe nur „medium“, und LibreChat schickt den Denkaufwand bei neuen Chats oft nicht mit.
    /// Darum gilt für gpt-oss immer die höchste Stufe „high“ – außer der Nutzer wählt ausdrücklich low oder medium.
    /// Höhere Werte aus LibreChat (xhigh, max) kennt gpt-oss nicht und werden ebenfalls zu „high“.
    /// </summary>
    public static bool DenkaufwandSetzen(JsonObject anfrage)
    {
        if (anfrage["model"] is not JsonValue m || !m.TryGetValue<string>(out var modell)
            || !modell.Contains("gpt-oss", StringComparison.OrdinalIgnoreCase))
            return false;
        var jetzt = anfrage["reasoning_effort"] is JsonValue r && r.TryGetValue<string>(out var w) ? w : null;
        if (jetzt is "low" or "medium" or "high")
            return false;
        anfrage["reasoning_effort"] = "high";
        return true;
    }

    private static JsonNode? InhaltVerbinden(JsonNode? a, JsonNode? b)
    {
        if (a is null) return b?.DeepClone();
        if (b is null) return a.DeepClone();
        if (a is JsonValue && b is JsonValue)
            return JsonValue.Create(a.GetValue<string>() + "\n\n" + b.GetValue<string>());
        // Mindestens ein Teil ist eine Liste (Text/Bild): beides als Liste von Teilen zusammenfügen.
        var teile = new JsonArray();
        foreach (var x in new[] { a, b })
        {
            if (x is JsonArray liste)
                foreach (var t in liste) teile.Add(t?.DeepClone());
            else
                teile.Add(new JsonObject { ["type"] = "text", ["text"] = x.GetValue<string>() });
        }
        return teile;
    }

    public static void Endpunkte(WebApplication app)
    {
        app.MapMethods("/internal/librechat/qwen/v1/{**pfad}", ["GET", "POST"],
            async (HttpContext kontext, AppDbContext db, LokaleKi lokal, Modellmitschrift mitschrift,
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
                if (pfad == "chat/completions")
                {
                    await KoerperOrdnenAsync(kontext, LibreChatEntwicklung.IstEntwickler(benutzer.Benutzername)
                        ? LibreChatEntwicklung.Arbeitsanweisung : null);
                }
                var stoppuhr = System.Diagnostics.Stopwatch.StartNew();
                var fehler = await proxy.SendAsync(kontext, lokal.BaseUrl.TrimEnd('/') + "/",
                    transport.Client, new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromMinutes(10) },
                    new ModellTransformation(pfad!, lokal.ApiKey));
                if (fehler != ForwarderError.None)
                {
                    var detail = kontext.GetForwarderErrorFeature();
                    protokolle.CreateLogger("LibreChatModell").LogError(detail?.Exception,
                        "Weiterleitung zum lokalen Modell fehlgeschlagen: {Fehler}", fehler);
                }

                // Für die Mitschrift zählt nur das echte Rechnen, nicht die Modellliste.
                // Tokens liefert die Weiterleitung nicht mit: Die Antwort geht im Strom
                // direkt an LibreChat, die Webapp liest sie unterwegs nicht mit.
                if (pfad == "chat/completions")
                {
                    mitschrift.Festhalten(benutzer.Benutzername, Modellmitschrift.DienstLibreChat,
                        LokaleKi.Kennung, lokal.StandardModell,
                        dauerMs: stoppuhr.ElapsedMilliseconds,
                        erfolg: fehler == ForwarderError.None,
                        hinweis: fehler.ToString());
                }
            }
        }).AllowAnonymous().RequireRateLimiting("librechat-intern");
    }

    /// <summary>Ersetzt den (gepufferten) Anfragekörper, falls die Chatrollen umgeordnet werden müssen.
    /// YARP erlaubt das nur über HttpContext.Request, nicht im Transformer.</summary>
    public static async Task KoerperOrdnenAsync(HttpContext kontext, string? arbeitsanweisung = null)
    {
        var koerper = kontext.Request.Body;
        if (!koerper.CanSeek)
            return;
        koerper.Position = 0;
        try
        {
            if (await JsonNode.ParseAsync(koerper, cancellationToken: kontext.RequestAborted) is JsonObject daten
                && (DenkaufwandSetzen(daten)
                    | (arbeitsanweisung is not null && LibreChatEntwicklung.AnweisungEinfuegen(daten, arbeitsanweisung))
                    | NachrichtenOrdnen(daten)))
            {
                var bytes = Encoding.UTF8.GetBytes(daten.ToJsonString());
                kontext.Request.Body = new MemoryStream(bytes, writable: false);
                kontext.Request.ContentLength = bytes.Length;
                return;
            }
        }
        catch (Exception fehler) when (fehler is JsonException or InvalidOperationException or FormatException)
        {
            // Unbekannte Form: unverändert weiterreichen.
        }
        koerper.Position = 0;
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
                        + "Auf dem Serverdesktop mit „KI-Modell wechseln“ das passende Modell laden "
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

    public static HttpTransformer Transformation(string pfad, string schluessel) => new ModellTransformation(pfad, schluessel);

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
