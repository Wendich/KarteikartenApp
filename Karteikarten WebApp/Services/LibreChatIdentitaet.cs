using System.Security.Claims;
using System.Security.Cryptography;
using Karteikarten_WebApp.Data;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using Yarp.ReverseProxy.Configuration;

namespace Karteikarten_WebApp.Services;

public sealed class LibreChatOptionen
{
    public bool Aktiv { get; set; }
    public string Issuer { get; set; } = "https://blueprinthub.org/";
    public string ClientSecret { get; set; } = "";
    public string SignaturDatei { get; set; } = "";
    public string Verschluesselung { get; set; } = "";
    public string Datenbank { get; set; } = "";
    public string ChatUrl { get; set; } = "https://chat.blueprinthub.org/";
}

public sealed class LibreChatIdentitaetsDb(DbContextOptions<LibreChatIdentitaetsDb> optionen)
    : DbContext(optionen);

public static class LibreChatIdentitaet
{
    public const string ClientId = "blueprinthub-librechat";

    public static void Registrieren(IServiceCollection dienste, LibreChatOptionen optionen)
    {
        dienste.AddSingleton(optionen);
        if (!optionen.Aktiv)
            return;

        if (optionen.ClientSecret.Length < 32 || optionen.Verschluesselung.Length != 64
            || string.IsNullOrWhiteSpace(optionen.Datenbank))
            throw new InvalidOperationException("Die LibreChat-SSO-Konfiguration ist unvollstaendig.");

        var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(optionen.SignaturDatei));
        dienste.AddSingleton(rsa);
        dienste.AddSingleton<LibreChatModellTransport>();
        dienste.AddReverseProxy().LoadFromMemory([
            new RouteConfig
            {
                RouteId = "librechat", ClusterId = "librechat", Order = -100,
                Match = new RouteMatch { Hosts = [new Uri(optionen.ChatUrl).Host], Path = "{**rest}" },
                Transforms = [
                    new Dictionary<string, string> { ["RequestHeaderOriginalHost"] = "true" }
                ]
            },
            new RouteConfig
            {
                RouteId = "scribble", ClusterId = "scribble", Order = -50,
                Match = new RouteMatch
                {
                    Hosts = ["blueprinthub.org", "www.blueprinthub.org"],
                    Path = "/spiele/scribble/{**rest}"
                }
            },
            new RouteConfig
            {
                // lan-games kennt keinen Basispfad: Präfix abschneiden, der Client ist gepatcht.
                // Order 1: /spiele/brettspiele(/) bleibt die Razor-Seite mit Navigation;
                // das Iframe lädt das Spiel deshalb über /spiele/brettspiele/index.html.
                RouteId = "brettspiele", ClusterId = "brettspiele", Order = 1,
                Match = new RouteMatch
                {
                    Hosts = ["blueprinthub.org", "www.blueprinthub.org"],
                    Path = "/spiele/brettspiele/{**rest}"
                },
                Transforms = [
                    new Dictionary<string, string> { ["PathRemovePrefix"] = "/spiele/brettspiele" }
                ]
            }
        ], [
            new ClusterConfig
            {
                ClusterId = "librechat",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["lokal"] = new() { Address = "http://127.0.0.1:3080/" }
                }
            },
            new ClusterConfig
            {
                ClusterId = "scribble",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["lokal"] = new() { Address = "http://127.0.0.1:8089/" }
                }
            },
            new ClusterConfig
            {
                ClusterId = "brettspiele",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["lokal"] = new() { Address = "http://127.0.0.1:8090/" }
                }
            }
        ]);
        dienste.AddDbContext<LibreChatIdentitaetsDb>(o =>
        {
            o.UseSqlite($"Data Source={optionen.Datenbank}");
            o.UseOpenIddict();
        });
        dienste.AddOpenIddict()
            .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<LibreChatIdentitaetsDb>())
            .AddServer(o =>
            {
                o.SetIssuer(new Uri(optionen.Issuer));
                o.SetAuthorizationEndpointUris("/connect/authorize");
                o.SetTokenEndpointUris("/connect/token");
                o.SetUserInfoEndpointUris("/connect/userinfo");
                o.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow();
                o.RequireProofKeyForCodeExchange();
                o.RegisterScopes(Scopes.Profile, Scopes.Email, Scopes.OfflineAccess, "website_api");
                o.RegisterClaims(Claims.Name, Claims.PreferredUsername, Claims.Email, Claims.EmailVerified,
                    "blueprinthub_role");
                o.SetAccessTokenLifetime(TimeSpan.FromMinutes(15));
                o.SetIdentityTokenLifetime(TimeSpan.FromMinutes(10));
                o.SetRefreshTokenLifetime(TimeSpan.FromDays(7));
                // LibreChat haelt das Refresh-Token an mehreren Stellen (Chat-Sitzung, MCP-Verbindungen) und
                // nutzt gelegentlich eine aeltere Kopie. Mit rollierenden Tokens wertet OpenIddict das als
                // Replay und widerruft die ganze Anmeldung (HTTP 401 im Chat). Das Refresh-Token bleibt daher
                // bis zum Ablauf gueltig; Code-Replay-Schutz, PKCE und kurze Access-Tokens bleiben bestehen.
                o.DisableRollingRefreshTokens();
                o.AddSigningKey(new RsaSecurityKey(rsa));
                o.AddEncryptionKey(new SymmetricSecurityKey(Convert.FromHexString(optionen.Verschluesselung)));
                o.DisableAccessTokenEncryption();
                o.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough();
            })
            .AddValidation(o =>
            {
                o.UseLocalServer();
                o.AddAudiences(ClientId);
                o.EnableTokenEntryValidation();
                o.UseAspNetCore();
            });
    }

    public static async Task InitialisierenAsync(IServiceProvider dienste, LibreChatOptionen optionen)
    {
        if (!optionen.Aktiv)
            return;
        await using var scope = dienste.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LibreChatIdentitaetsDb>()
            .Database.EnsureCreatedAsync();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var beschreibung = new OpenIddictApplicationDescriptor
        {
            ClientId = ClientId,
            ClientSecret = optionen.ClientSecret,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "BlueprintHub LibreChat"
        };
        beschreibung.RedirectUris.Add(new Uri(new Uri(optionen.ChatUrl), "oauth/openid/callback"));
        beschreibung.Permissions.UnionWith([
            Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
            Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
            Permissions.ResponseTypes.Code, Permissions.Scopes.Profile, Permissions.Scopes.Email,
            Permissions.Prefixes.Scope + "website_api"
        ]);
        beschreibung.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        var vorhanden = await manager.FindByClientIdAsync(ClientId);
        if (vorhanden is null)
            await manager.CreateAsync(beschreibung);
        else
            await manager.UpdateAsync(vorhanden, beschreibung);
    }

    public static void Endpunkte(WebApplication app)
    {
        app.MapGet("/connect/authorize", async (HttpContext kontext, AppDbContext db) =>
        {
            var anfrage = kontext.GetOpenIddictServerRequest()
                ?? throw new InvalidOperationException("OpenID-Anfrage fehlt.");
            var anmeldung = await kontext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (!anmeldung.Succeeded || anmeldung.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) is null)
            {
                if (anfrage.HasPromptValue(PromptValues.None))
                    return Fehler(Errors.LoginRequired, "Bitte zuerst bei BlueprintHub anmelden.");
                return Results.Challenge(new AuthenticationProperties
                {
                    RedirectUri = kontext.Request.PathBase + kontext.Request.Path + kontext.Request.QueryString
                }, [CookieAuthenticationDefaults.AuthenticationScheme]);
            }

            var name = anmeldung.Principal?.Identity?.Name;
            var benutzer = await db.Benutzer.SingleOrDefaultAsync(b => b.Benutzername == name);
            if (benutzer is null)
                return Fehler(Errors.AccessDenied, "Dieses BlueprintHub-Konto besteht nicht mehr.");
            if (anmeldung.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
                != benutzer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return Fehler(Errors.AccessDenied, "Die Anmeldung gehoert nicht zu diesem Konto. Bitte erneut anmelden.");
            var identitaet = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                Claims.Name, Claims.Role);
            identitaet.SetClaim(Claims.Subject, benutzer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            identitaet.SetClaim(Claims.Name, benutzer.AnzeigeName.Length > 0 ? benutzer.AnzeigeName : benutzer.Benutzername);
            identitaet.SetClaim(Claims.PreferredUsername, benutzer.Benutzername);
            // Die Website erfasst keine E-Mail-Adressen. Die reservierte .invalid-Domain ist keine Kontaktadresse.
            identitaet.SetClaim(Claims.Email, $"konto-{benutzer.Id}@accounts.blueprinthub.invalid");
            identitaet.SetClaim(Claims.EmailVerified, false);
            identitaet.SetClaim("blueprinthub_role",
                StatistikZugriff.IstAdm(anmeldung.Principal!) ? "admin" : "user");
            var principal = new ClaimsPrincipal(identitaet);
            principal.SetScopes(anfrage.GetScopes());
            principal.SetResources(ClientId);
            principal.SetDestinations(claim => claim.Type switch
            {
                Claims.Name or Claims.PreferredUsername when principal.HasScope(Scopes.Profile)
                    => [Destinations.AccessToken, Destinations.IdentityToken],
                Claims.Email or Claims.EmailVerified when principal.HasScope(Scopes.Email)
                    => [Destinations.AccessToken, Destinations.IdentityToken],
                "blueprinthub_role" => [Destinations.AccessToken, Destinations.IdentityToken],
                _ => [Destinations.AccessToken]
            });
            return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }).AllowAnonymous();

        app.MapPost("/connect/token", async (HttpContext kontext, AppDbContext db) =>
        {
            var anmeldung = await kontext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            var principal = anmeldung.Principal;
            if (principal is null || !int.TryParse(principal.GetClaim(Claims.Subject), out var id)
                || !await db.Benutzer.AnyAsync(b => b.Id == id))
                return Fehler(Errors.InvalidGrant, "Das zugehoerige BlueprintHub-Konto ist nicht mehr verfuegbar.");
            return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }).AllowAnonymous();

        app.MapMethods("/connect/userinfo", ["GET", "POST"], async (HttpContext kontext, AppDbContext db) =>
        {
            var anmeldung = await kontext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            var principal = anmeldung.Principal;
            if (principal is null || !int.TryParse(principal.GetClaim(Claims.Subject), out var id))
                return Results.Unauthorized();
            var benutzer = await db.Benutzer.SingleOrDefaultAsync(b => b.Id == id);
            if (benutzer is null)
                return Results.Unauthorized();
            var daten = new Dictionary<string, object> { [Claims.Subject] = principal.GetClaim(Claims.Subject)! };
            if (principal.HasScope(Scopes.Profile))
            {
                daten[Claims.Name] = benutzer.AnzeigeName.Length > 0 ? benutzer.AnzeigeName : benutzer.Benutzername;
                daten[Claims.PreferredUsername] = benutzer.Benutzername;
            }
            if (principal.HasScope(Scopes.Email))
            {
                daten[Claims.Email] = $"konto-{benutzer.Id}@accounts.blueprinthub.invalid";
                daten[Claims.EmailVerified] = false;
            }
            return Results.Json(daten);
        }).AllowAnonymous();
    }

    private static IResult Fehler(string code, string beschreibung)
        => Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = code,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = beschreibung
        }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
