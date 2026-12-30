using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

// Zweiter Start derselben App als reines Rechenprogramm auf CPU 2 (Services/Boerse/BoersenTief.cs)
if (args is [Karteikarten_WebApp.Services.Boerse.BoersenTief.Schalter])
{
    await Karteikarten_WebApp.Services.Boerse.BoersenTief.ArbeiterAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".config", "blueprinthub", "umami.json"), optional: true, reloadOnChange: true)
    .AddJsonFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".config", "blueprinthub", "librechat.json"), optional: true, reloadOnChange: false)
    .AddEnvironmentVariables();
if (args.Length > 0)
    builder.Configuration.AddCommandLine(args);
var libreChat = builder.Configuration.GetSection("LibreChat").Get<LibreChatOptionen>() ?? new();
var libreChatHost = new Uri(libreChat.ChatUrl).Host;
LibreChatIdentitaet.Registrieren(builder.Services, libreChat);
builder.Services.AddSingleton<PcBrueckeVermittlung>();
if (libreChat.Aktiv)
    builder.Services.PostConfigure<Microsoft.AspNetCore.HostFiltering.HostFilteringOptions>(o =>
        o.AllowedHosts = o.AllowedHosts.Append(libreChatHost).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
builder.Services.Configure<UmamiOptionen>(builder.Configuration.GetSection("Umami"));
builder.Services.AddHttpClient<UmamiDienst>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.MaxResponseContentBufferSize = 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = false,
    UseProxy = false
});

// SQLite-Datenbank registrieren (Verbindungszeichenkette aus appsettings.json)
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddHostedService<DemoSpeicherBereinigung>();
// Haelt nur die Nachrichtenfeeds nach, die in den letzten zwei Stunden jemand gelesen hat -
// im Fuenfminutentakt, einer nach dem anderen, und als Bedingungsabruf. Siehe die
// ausfuehrliche Begruendung in Services/NachrichtenWaermer.cs.
builder.Services.AddHostedService<Karteikarten_WebApp.Services.NachrichtenWaermer>();
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenSpiel>();
// Firmentexte im Börsenspiel: Profil, Lage und Zeitleiste je Wertpapier (lokales Sprachmodell).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenFirma>();
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenAssistent>();
builder.Services.AddHostedService<Karteikarten_WebApp.Services.Boerse.BoersenMotor>();
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenMeister>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.BoersenMeister>());
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.KiTraining>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.KiTraining>());
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.KiKrypto>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.KiKrypto>());
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenMarathon>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.BoersenMarathon>());
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenMassentest>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.BoersenMassentest>());
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenKaufsuche>();
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenCoinAnalyse>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.BoersenKaufsuche>());
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenMarkt>();
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Karteikarten_WebApp.Services.Boerse.BoersenMarkt>());
builder.Services.AddSingleton<Karteikarten_WebApp.Spiele.OpenSchafkopfRunner>();
builder.Services.AddSingleton<Karteikarten_WebApp.Spiele.SchafkopfBotDienst>();
builder.Services.AddSingleton<Karteikarten_WebApp.Spiele.BotHubFilter>();
builder.Services.AddSignalR(o => Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter<Karteikarten_WebApp.Spiele.BotHubFilter>(o));
builder.Services.AddHostedService<Karteikarten_WebApp.Spiele.TischAufraeumer>();
builder.Services.AddSingleton<Karteikarten_WebApp.Spiele.Uno.UnoDienst>();
builder.Services.AddHostedService<Karteikarten_WebApp.Spiele.Uno.UnoTicker>();
builder.Services.AddSingleton<Karteikarten_WebApp.Spiele.Schnapsen.SchnapsenDienst>();
builder.Services.AddHostedService<Karteikarten_WebApp.Spiele.Schnapsen.SchnapsenTicker>();

builder.Services.AddRazorPages(o =>
    {
        o.Conventions.AllowAnonymousToPage("/Privacy");
        o.Conventions.AllowAnonymousToPage("/Impressum");
        o.Conventions.AllowAnonymousToPage("/Nutzungsbedingungen");
        o.Conventions.AllowAnonymousToPage("/Konto/PasswortZuruecksetzen");
        o.Conventions.AllowAnonymousToPage("/Fehler404");
        o.Conventions.AllowAnonymousToPage("/Notizen/Geteilt");
        o.Conventions.AllowAnonymousToPage("/Notizen/Index");
        o.Conventions.AllowAnonymousToPage("/Notizen/Bearbeiten");
        // Direkter Neu-Einstieg bleibt derselbe Editor. Bestehende Bearbeiten-
        // Links behalten ihre kanonische Route (auch mit Notiz-ID).
        o.Conventions.AddPageRouteModelConvention("/Notizen/Bearbeiten", model =>
        {
            var alias = new Microsoft.AspNetCore.Mvc.ApplicationModels.SelectorModel(model.Selectors[0])
            {
                AttributeRouteModel = new Microsoft.AspNetCore.Mvc.ApplicationModels.AttributeRouteModel
                {
                    Template = "Notizen/Neu",
                    SuppressLinkGeneration = true
                }
            };
            model.Selectors.Add(alias);
        });
        o.Conventions.AllowAnonymousToPage("/Notizen/Teilen");
        o.Conventions.AllowAnonymousToPage("/Notizen/Loeschen");
        o.Conventions.AllowAnonymousToPage("/Notizen/Oeffentlich");
        o.Conventions.AllowAnonymousToPage("/Taschenrechner/Index");
        o.Conventions.AllowAnonymousToPage("/Werkzeuge/Index");
        o.Conventions.AllowAnonymousToPage("/Nachrichten/Index");
        o.Conventions.AllowAnonymousToPage("/Himmel/Index");
        o.Conventions.AllowAnonymousToPage("/Heute/Index");   // nur noch Weiterleitung auf /wetter
        o.Conventions.AllowAnonymousToPage("/Wetter/Index");
        // „Foto retten“ rechnet vollständig im Browser und speichert nichts – es gibt nichts,
        // wofür ein Konto nötig wäre. Auf der Seite steht „Kein Konto nötig“; ohne diese
        // Zeile landet der Gast trotzdem auf der Anmeldung.
        o.Conventions.AllowAnonymousToPage("/FotoRetten/Index");
        // „Universum“ ist eine reine Linksammlung.
        o.Conventions.AllowAnonymousToPage("/Universum/Index");
        o.Conventions.AllowAnonymousToPage("/Plaene/Index");
        o.Conventions.AllowAnonymousToPage("/Plaene/Betrachter");
        // Alle Webspiele (alles unter /Spiele) sind ohne Anmeldung spielbar. Neue Spiele gehören in diesen Ordner;
        // ihre SignalR-Hubs bekommen beim MapHub zusätzlich .AllowAnonymous().
        o.Conventions.AllowAnonymousToFolder("/Spiele");
    })
    .AddMvcOptions(options =>
    {
        // Nicht-nullbare string-Eigenschaften (z. B. Karte.Hinweis, Notiz.Tags) sollen
        // nicht automatisch Pflichtfelder werden. Echte Pflichtfelder sind
        // ausdrücklich mit [Required] markiert (z. B. Notiz.Titel, Stapel.Name).
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    });

// Hinter dem Reverse Proxy (Caddy) kommen HTTPS und die echte Client-IP nur über
// X-Forwarded-*-Header an. Vertraut wird nur dem Proxy auf demselben Rechner (Loopback).
// Erzeugte Links sind klein geschrieben. Query-Strings bleiben unverändert, weil dort Suchbegriffe
// und Schlagwörter stehen, bei denen die Schreibweise zählt.
builder.Services.Configure<RouteOptions>(o => o.LowercaseUrls = true);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 1;
});

var cookieSicherheit = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

AiClient.PrivateZieleErlaubt = builder.Configuration.GetValue<bool>("Sicherheit:PrivateZieleErlaubt");

// Selbst gehostetes Sprachmodell („Zuhause gehostet“). Adresse, Schlüssel und
// Freigabeliste stehen in der Konfiguration, nie in der Datenbank.
builder.Services.AddSingleton<LokaleKi>();
// Mitschrift: wer wann das Sprachmodell benutzt hat (Services/Modellmitschrift.cs).
// Singleton, weil ein einziger Faden schreibt; die Stellen, die das Modell rufen,
// melden sich dort. Ohne Gesprächsinhalte – nur Konto, Zeit, Dienst und Kennzahlen.
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Modellmitschrift>();
builder.Services.AddSingleton<KartenKiAuftraege>();
// Spurtrennung (Reiter „Rhythmus-Separierung“): ein Auftrag nach dem anderen, eigener Prozess,
// Arbeitsordner werden regelmäßig und beim Start geleert (Services/Stems/).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Stems.StemAuftraege>();
builder.Services.AddHostedService<Karteikarten_WebApp.Services.Stems.StemAufraeumer>();
// Notenerkennung (Reiter „Noten erkennen“): Basic Pitch auf der CPU, ein Auftrag nach dem
// anderen, eigener Prozess über deploy/noten/noten.py (Services/Noten/).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Noten.NotenAuftraege>();
builder.Services.AddHostedService<Karteikarten_WebApp.Services.Noten.NotenAufraeumer>();
// Musikerzeugung (Reiter „Musik erzeugen“): ACE-Step 1.5 XL auf der Grafikkarte, ein Lied
// nach dem anderen, eigener Prozess über deploy/acestep/musiklauf.sh (Services/Musik/).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Musik.MusikAuftraege>();
builder.Services.AddHostedService<Karteikarten_WebApp.Services.Musik.MusikAufraeumer>();
// Sprachausgabe („Vorlesen“ in Lernmodus und Prüfung): Piper auf der CPU, kurze Aufrufe,
// Ergebnisse im Zwischenspeicher (Services/Sprachausgabe/).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Sprachausgabe.Sprachausgabe>();
// Rechtschreib- und Grammatikprüfung: LanguageTool als eigener Benutzerdienst auf
// 127.0.0.1:8097, die Website fragt ihn nur (Services/Sprachpruefung/).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Sprachpruefung.Sprachpruefung>();
// Übersetzer (Knopf bei den Karten, Seite „Stapel übersetzen“): OPUS-MT auf der CPU,
// eigener Prozess je Aufruf (Services/Uebersetzer/).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Uebersetzer.Uebersetzer>();

// Text in einfache Sprache umschreiben (Knopf im Notizen-Editor, Endpunkt /vereinfachen/text).
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Vereinfachung.Vereinfachung>();

// Texterkennung für die Seite „Foto einlesen“ (/karten/foto), dahinter Tesseract.
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Ocr.Texterkennung>();

// Semantische Suche (/suche): Dienst für die Vektoren und der Hintergrunddienst, der den
// Suchindex aktuell hält. Beide als Singleton, damit die Suchseite den Stand ablesen kann.
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Semantik.Einbettungsdienst>();
builder.Services.AddSingleton<Karteikarten_WebApp.Services.Semantik.SemantikIndex>();
builder.Services.AddHostedService(sp =>
    sp.GetRequiredService<Karteikarten_WebApp.Services.Semantik.SemantikIndex>());
// „Wofür wird die Grafikkarte gerade benutzt?“ – das Band auf allen KI-Reitern.
builder.Services.AddSingleton<Grafikkarte>();
// Master-Cockpit (/statistik/cockpit, nur ADM und test): was läuft, wer ist wo (Services/Cockpit.cs)
builder.Services.AddSingleton<Anwesenheit>();
builder.Services.AddHostedService<AnwesenheitAufraeumer>();
builder.Services.AddScoped<CockpitSammler>();

// Login über Cookies (ohne E-Mail-Bestätigung)
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Konto/Login";
        options.AccessDeniedPath = "/Konto/Login";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = cookieSicherheit;
    });

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = cookieSicherheit;
});

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

// Beim Neustart wartete der Dienst bis zu 30 Sekunden auf laufende Trainings, die er danach doch abbrach. So lange
// war die Seite nicht erreichbar. Fünf Sekunden reichen, um gewöhnliche Anfragen und Speichervorgänge zu beenden.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(5));

// Begrenzung gegen Passwort-Raten und Missbrauch (pro Client-IP).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("statistik", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("login", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
    options.AddPolicy("api", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("spiel", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Interne Aufrufe von LibreChat kommen alle von 127.0.0.1: pro Zugriffstoken begrenzen, nicht pro IP.
    options.AddPolicy("librechat-intern", kontext => RateLimitPartition.GetFixedWindowLimiter(
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(kontext.Request.Headers.Authorization.ToString()))),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("pc-bruecke", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Börsenspiel: Die Seite fragt alle 10 s Stand und Kurs ab, dazu Suche und Charts.
    // Dazu kommt je laufender Rechnung ein Fortschrittsbalken; bei 150 sperrte sich die Seite damit selbst aus.
    options.AddPolicy("boerse", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("demo", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // openDAW-Sicherung: eine Sicherung sind viele kleine Aufrufe (Stücke zu 1 MiB, vier
    // gleichzeitig). Begrenzt wird je Token, nicht je IP – zwei PCs teilen sich oft eine.
    options.AddPolicy("daw-wolke", kontext => RateLimitPartition.GetFixedWindowLimiter(
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(kontext.Request.Headers["X-OpenDAW-Token"].ToString()))),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 1200, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Vorlesen: ein Klick je Karte, dazu beim Lernen auch mal Frage und Antwort nacheinander.
    // 60 in der Minute sind reichlich für einen Menschen und zu wenig, um den Server zu fluten.
    options.AddPolicy("vorlesen", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Rechtschreibprüfung: ein Klick auf „Prüfen“ je Feld, in den Notizen auch mal in Folge.
    options.AddPolicy("sprachpruefung", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Übersetzen: ein Klick je Karte beim Tippen von Vokabeln.
    options.AddPolicy("uebersetzer", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Vereinfachen: Jeder Klick belegt kurz die Grafikkarte, deshalb knapper als die anderen.
    options.AddPolicy("vereinfachen", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.User.Identity?.Name ?? kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("wetter", kontext => RateLimitPartition.GetFixedWindowLimiter(
        kontext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Standardmäßig alles geschützt, nur Login/Registrieren sind erlaubt.
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var app = builder.Build();
await LibreChatIdentitaet.InitialisierenAsync(app.Services, libreChat);

// Beim Start: Datenbank und Tabellen anlegen (falls noch nicht vorhanden)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    // Gruppierungen der Stapel (ersetzen die frühere Freitext-Kategorie), auch für bestehende Datenbanken.
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Gruppen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Gruppen"" PRIMARY KEY AUTOINCREMENT,
            ""Name"" TEXT NOT NULL,
            ""UserId"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Gruppen_UserId_Name"" ON ""Gruppen"" (""UserId"", ""Name"");");
    DatenbankSchema.SpalteErgaenzen(db, "Stapel", "GruppeId", "INTEGER NULL");
    db.Database.ExecuteSqlRaw(@"CREATE INDEX IF NOT EXISTS ""IX_Stapel_GruppeId"" ON ""Stapel"" (""GruppeId"");");

    // Nachträglich hinzugefügte Tabellen auch für bereits bestehende Datenbanken
    // anlegen – ohne vorhandene Daten zu verlieren.
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Notizen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Notizen"" PRIMARY KEY AUTOINCREMENT,
            ""Titel"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL,
            ""Geaendert"" TEXT NOT NULL,
            ""UserId"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""Benutzer"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Benutzer"" PRIMARY KEY AUTOINCREMENT,
            ""Benutzername"" TEXT NOT NULL,
            ""PasswortHash"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""ChatOrdner"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ChatOrdner"" PRIMARY KEY AUTOINCREMENT,
            ""Name"" TEXT NOT NULL,
            ""UserId"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""Chats"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Chats"" PRIMARY KEY AUTOINCREMENT,
            ""Titel"" TEXT NOT NULL,
            ""OrdnerId"" INTEGER NULL,
            ""UserId"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL,
            CONSTRAINT ""FK_Chats_ChatOrdner_OrdnerId"" FOREIGN KEY (""OrdnerId"") REFERENCES ""ChatOrdner"" (""Id"")
        );
        CREATE TABLE IF NOT EXISTS ""ChatNachrichten"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ChatNachrichten"" PRIMARY KEY AUTOINCREMENT,
            ""ChatId"" INTEGER NOT NULL,
            ""Rolle"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL,
            CONSTRAINT ""FK_ChatNachrichten_Chats_ChatId"" FOREIGN KEY (""ChatId"") REFERENCES ""Chats"" (""Id"") ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS ""CommunityNachrichten"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunityNachrichten"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""ApiEinstellungen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ApiEinstellungen"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""ApiKey"" TEXT NOT NULL,
            ""Model"" TEXT NOT NULL,
            ""BaseUrl"" TEXT NOT NULL,
            ""Anbieter"" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Benutzer_Benutzername"" ON ""Benutzer"" (""Benutzername"");
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_ApiEinstellungen_UserId"" ON ""ApiEinstellungen"" (""UserId"");
        CREATE TABLE IF NOT EXISTS ""ApiProfile"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ApiProfile"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT NOT NULL,
            ""Anbieter"" TEXT NOT NULL,
            ""ApiKey"" TEXT NOT NULL,
            ""Model"" TEXT NOT NULL,
            ""BaseUrl"" TEXT NOT NULL
        );
    ");

    // Spalte "Anbieter" für bereits bestehende Datenbanken ergänzen (falls noch nicht vorhanden).
    var hatAnbieter = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'Anbieter'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatAnbieter)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"Anbieter\" TEXT NOT NULL DEFAULT 'openai';");
    }

    // Spalten für die gespeicherte Auswahl (aktives Profil + Modell) ergänzen.
    var hatAktivesProfil = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'AktivesProfilId'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatAktivesProfil)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"AktivesProfilId\" INTEGER NULL;");
    }

    var hatAktivesModell = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'AktivesModell'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatAktivesModell)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"AktivesModell\" TEXT NULL;");
    }

    // Spalten für die Websuche (Internet-Recherche) ergänzen.
    var hatWebSucheApiKey = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheApiKey'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheApiKey)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheApiKey\" TEXT NOT NULL DEFAULT '';");
    }

    var hatWebSucheAnbieter = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheAnbieter'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheAnbieter)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheAnbieter\" TEXT NOT NULL DEFAULT 'tavily';");
    }

    var hatNachrichtWebSuche = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ChatNachrichten') WHERE name = 'WebSuche'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatNachrichtWebSuche)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ChatNachrichten\" ADD COLUMN \"WebSuche\" INTEGER NOT NULL DEFAULT 0;");
    }

    var hatNachrichtBilder = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ChatNachrichten') WHERE name = 'Bilder'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatNachrichtBilder)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ChatNachrichten\" ADD COLUMN \"Bilder\" TEXT NOT NULL DEFAULT '';");
    }

    var hatNachrichtWebSucheVerwendet = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ChatNachrichten') WHERE name = 'WebSucheVerwendet'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatNachrichtWebSucheVerwendet)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ChatNachrichten\" ADD COLUMN \"WebSucheVerwendet\" INTEGER NOT NULL DEFAULT 0;");
    }

    var hatNachrichtQuellen = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ChatNachrichten') WHERE name = 'Quellen'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatNachrichtQuellen)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ChatNachrichten\" ADD COLUMN \"Quellen\" INTEGER NOT NULL DEFAULT 0;");
    }

    // Weitere Websuche-Parameter ergänzen.
    var hatWebSucheTiefe = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheTiefe'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheTiefe)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheTiefe\" TEXT NOT NULL DEFAULT 'basic';");
    }

    var hatWebSucheThema = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheThema'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheThema)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheThema\" TEXT NOT NULL DEFAULT 'general';");
    }

    var hatWebSucheProzent = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheProzent'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheProzent)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheProzent\" INTEGER NOT NULL DEFAULT 100;");
    }

    var hatWebSucheBilder = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheBilder'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheBilder)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheBilder\" INTEGER NOT NULL DEFAULT 0;");
    }

    var hatWebSucheZeitraum = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheZeitraum'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheZeitraum)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheZeitraum\" TEXT NOT NULL DEFAULT '';");
    }

    var hatWebSucheStandard = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('ApiEinstellungen') WHERE name = 'WebSucheStandard'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatWebSucheStandard)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"ApiEinstellungen\" ADD COLUMN \"WebSucheStandard\" INTEGER NOT NULL DEFAULT 0;");
    }

    // Anzeigename mit dem Benutzernamen synchronisieren.
    var hatAnzeigeName = db.Database.SqlQueryRaw<int>(
        "SELECT COUNT(*) FROM pragma_table_info('Benutzer') WHERE name = 'AnzeigeName'").AsEnumerable().FirstOrDefault() > 0;
    if (!hatAnzeigeName)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Benutzer\" ADD COLUMN \"AnzeigeName\" TEXT NOT NULL DEFAULT '';");
    }
    db.Database.ExecuteSqlRaw("UPDATE \"Benutzer\" SET \"AnzeigeName\" = \"Benutzername\" WHERE \"AnzeigeName\" <> \"Benutzername\";");

    DatenbankSchema.SpalteErgaenzen(db, "Benutzer", "WiederherstellungsHash", "TEXT NOT NULL DEFAULT ''");
    // Kontosperre nach zu vielen Fehlversuchen (Services/Anmeldesperre.cs).
    DatenbankSchema.SpalteErgaenzen(db, "Benutzer", "Fehlversuche", "INTEGER NOT NULL DEFAULT 0");
    DatenbankSchema.SpalteErgaenzen(db, "Benutzer", "LetzterFehlversuch", "TEXT NULL");
    DatenbankSchema.SpalteErgaenzen(db, "Benutzer", "GesperrtBis", "TEXT NULL");

    // Bedeutungs-Vektoren der semantischen Suche. EnsureCreated legt in einer schon
    // vorhandenen Datenbank keine neuen Tabellen an – deshalb hier von Hand.
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Einbettungen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Einbettungen"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Art"" TEXT NOT NULL,
            ""FremdId"" INTEGER NOT NULL,
            ""Hash"" TEXT NOT NULL,
            ""Vektor"" BLOB NOT NULL,
            ""Groesse"" INTEGER NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );");
    db.Database.ExecuteSqlRaw(
        @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Einbettungen_Art_FremdId"" ON ""Einbettungen"" (""Art"", ""FremdId"");");
    db.Database.ExecuteSqlRaw(
        @"CREATE INDEX IF NOT EXISTS ""IX_Einbettungen_UserId_Art"" ON ""Einbettungen"" (""UserId"", ""Art"");");

    // Mitschrift der Modellnutzung (Services/Modellmitschrift.cs): eine Zeile je Anfrage
    // ans Sprachmodell, ohne Gesprächsinhalte. EnsureCreated legt in einer bestehenden
    // Datenbank nichts Neues an – deshalb hier von Hand.
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Modellnutzungen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Modellnutzungen"" PRIMARY KEY AUTOINCREMENT,
            ""Benutzer"" TEXT NOT NULL,
            ""Zeitpunkt"" TEXT NOT NULL,
            ""Dienst"" TEXT NOT NULL,
            ""Anbieter"" TEXT NOT NULL,
            ""Modell"" TEXT NOT NULL,
            ""TokensEin"" INTEGER NOT NULL DEFAULT 0,
            ""TokensAus"" INTEGER NOT NULL DEFAULT 0,
            ""DauerMs"" INTEGER NOT NULL DEFAULT 0,
            ""Erfolg"" INTEGER NOT NULL DEFAULT 1,
            ""Hinweis"" TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ""IX_Modellnutzungen_Zeitpunkt"" ON ""Modellnutzungen"" (""Zeitpunkt"");
        CREATE INDEX IF NOT EXISTS ""IX_Modellnutzungen_Benutzer_Zeitpunkt"" ON ""Modellnutzungen"" (""Benutzer"", ""Zeitpunkt"");
    ");

    // Firmentexte des Börsenspiels (Services/Boerse/BoersenFirma.cs): ein Satz je Wertpapier,
    // geteilt von allen Spielern. EnsureCreated legt in einer bestehenden Datenbank nichts Neues an.
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""BoersenFirmen"" (
            ""Symbol"" TEXT NOT NULL CONSTRAINT ""PK_BoersenFirmen"" PRIMARY KEY,
            ""Name"" TEXT NOT NULL,
            ""Daten"" TEXT NOT NULL,
            ""Geaendert"" TEXT NOT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""StapelBerichte"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_StapelBerichte"" PRIMARY KEY AUTOINCREMENT,
            ""StapelId"" INTEGER NOT NULL,
            ""MelderId"" TEXT NOT NULL,
            ""Grund"" TEXT NOT NULL,
            ""Status"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );");

    // Bild-Spalten für Karteikarten ergänzen (Bildunterstützung bei Karten und CSV-Import).
    // Über DatenbankSchema, damit das Nachziehen zuverlässig und wiederholbar läuft.
    var startProtokoll = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Datenbank");
    foreach (var (spalte, definition) in new[]
             {
                 ("SpracheVorne", "TEXT NOT NULL DEFAULT 'auto'"),
                 ("SpracheHinten", "TEXT NOT NULL DEFAULT 'auto'"),
                 // Lernstand für FSRS (siehe Models/Fsrs.cs). 0 heißt „noch nie bewertet“;
                 // alte Karten starten damit bei ihrer ersten Bewertung sauber in FSRS.
                 ("Stabilitaet", "REAL NOT NULL DEFAULT 0"),
                 ("Schwierigkeit", "REAL NOT NULL DEFAULT 0"),
                 ("Aussetzer", "INTEGER NOT NULL DEFAULT 0")
             })
    {
        if (DatenbankSchema.SpalteErgaenzen(db, "Karten", spalte, definition))
            startProtokoll.LogInformation("Datenbank: Spalte Karten.{Spalte} wurde ergänzt.", spalte);
    }

    // Karteninhalte (Texte, Bilder) in die gemeinsam genutzte Tabelle überführen.
    InhaltMigration.Ausfuehren(db, startProtokoll);
    await InhaltPflege.VerwaisteInhalteLoeschenAsync(db);
    await GruppenDienst.AltbestandUmstellenAsync(db, startProtokoll);

    // ===== Ausbau 2026-10-25-A: Karteikarten, Notizen, Chat-Parameter, Nachrichtenportal =====
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Artikel"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Artikel"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Titel"" TEXT NOT NULL,
            ""Teaser"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Kategorie"" TEXT NOT NULL,
            ""Tags"" TEXT NOT NULL,
            ""Titelbild"" TEXT NOT NULL,
            ""Veroeffentlicht"" INTEGER NOT NULL,
            ""Aufrufe"" INTEGER NOT NULL,
            ""StapelId"" INTEGER NULL,
            ""Erstellt"" TEXT NOT NULL,
            ""Geaendert"" TEXT NOT NULL,
            ""VeroeffentlichtAm"" TEXT NULL
        );
        CREATE TABLE IF NOT EXISTS ""ArtikelKommentare"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ArtikelKommentare"" PRIMARY KEY AUTOINCREMENT,
            ""ArtikelId"" INTEGER NOT NULL,
            ""UserId"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""ArtikelReaktionen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ArtikelReaktionen"" PRIMARY KEY AUTOINCREMENT,
            ""ArtikelId"" INTEGER NOT NULL,
            ""UserId"" TEXT NOT NULL,
            ""Typ"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_ArtikelReaktionen_ArtikelId_UserId_Typ"" ON ""ArtikelReaktionen"" (""ArtikelId"", ""UserId"", ""Typ"");
        CREATE INDEX IF NOT EXISTS ""IX_ArtikelKommentare_ArtikelId"" ON ""ArtikelKommentare"" (""ArtikelId"");
        CREATE INDEX IF NOT EXISTS ""IX_Artikel_Veroeffentlicht_VeroeffentlichtAm"" ON ""Artikel"" (""Veroeffentlicht"", ""VeroeffentlichtAm"");
        CREATE TABLE IF NOT EXISTS ""ChatDateien"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ChatDateien"" PRIMARY KEY AUTOINCREMENT,
            ""ChatId"" INTEGER NOT NULL,
            ""UserId"" TEXT NOT NULL,
            ""NachrichtId"" INTEGER NOT NULL,
            ""Name"" TEXT NOT NULL,
            ""Format"" TEXT NOT NULL,
            ""ZielAnzahl"" INTEGER NOT NULL,
            ""Anzahl"" INTEGER NOT NULL,
            ""Kopf"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Runden"" INTEGER NOT NULL,
            ""Fehlversuche"" INTEGER NOT NULL,
            ""LetzterFehler"" TEXT NOT NULL,
            ""Fertig"" INTEGER NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ""IX_ChatDateien_NachrichtId"" ON ""ChatDateien"" (""NachrichtId"");
        CREATE TABLE IF NOT EXISTS ""Lernprotokolle"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Lernprotokolle"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Datum"" TEXT NOT NULL,
            ""Anzahl"" INTEGER NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Lernprotokolle_UserId_Datum"" ON ""Lernprotokolle"" (""UserId"", ""Datum"");
        CREATE TABLE IF NOT EXISTS ""NotizOrdner"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_NotizOrdner"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""NotizVersionen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_NotizVersionen"" PRIMARY KEY AUTOINCREMENT,
            ""NotizId"" INTEGER NOT NULL,
            ""UserId"" TEXT NOT NULL,
            ""Titel"" TEXT NOT NULL,
            ""Inhalt"" TEXT NOT NULL,
            ""Tags"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ""IX_NotizVersionen_NotizId_Erstellt"" ON ""NotizVersionen"" (""NotizId"", ""Erstellt"");
        CREATE TABLE IF NOT EXISTS ""ChatVorlagen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ChatVorlagen"" PRIMARY KEY AUTOINCREMENT,
            ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT NOT NULL,
            ""Prompt"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ""IX_ChatVorlagen_UserId_Name"" ON ""ChatVorlagen"" (""UserId"", ""Name"");
    ");

    foreach (var (tabelle, spalte, definition) in new[]
             {
                 // Karteikarten: Stern, Tipp, Lernstatistik
                 ("Karten", "Markiert", "INTEGER NOT NULL DEFAULT 0"),
                 ("Karten", "Hinweis", "TEXT NOT NULL DEFAULT ''"),
                 ("Karten", "Wiederholungen", "INTEGER NOT NULL DEFAULT 0"),
                 ("Karten", "ZuletztGelernt", "TEXT NULL"),
                 ("Stapel", "Oeffentlich", "INTEGER NOT NULL DEFAULT 0"),
                 // Stapel-Organisation (Gruppe/Tags: nur noch Altbestand, in der Oberfläche entfernt)
                 ("Stapel", "Kategorie", "TEXT NOT NULL DEFAULT ''"),
                 ("Stapel", "Tags", "TEXT NOT NULL DEFAULT ''"),
                 ("Stapel", "Favorit", "INTEGER NOT NULL DEFAULT 0"),
                 // Notizen: Schlagwörter, Anheften, Farbe
                 ("Notizen", "Tags", "TEXT NOT NULL DEFAULT ''"),
                 ("Notizen", "Angeheftet", "INTEGER NOT NULL DEFAULT 0"),
                 ("Notizen", "Farbe", "TEXT NOT NULL DEFAULT ''"),
                 // Notizen: Ordner und Archiv
                 ("Notizen", "OrdnerId", "INTEGER NULL"),
                 ("Notizen", "Archiviert", "INTEGER NOT NULL DEFAULT 0"),
                 // Notizen: Teilen per Link oder öffentlich
                 ("Notizen", "Beschreibung", "TEXT NOT NULL DEFAULT ''"),
                 ("Notizen", "Freigabe", "INTEGER NOT NULL DEFAULT 0"),
                 ("Notizen", "FreigabeToken", "TEXT NOT NULL DEFAULT ''"),
                 ("Notizen", "GastBesitzHash", "TEXT NOT NULL DEFAULT ''"),
                 ("Notizen", "FreigabeBis", "TEXT NULL"),
                 ("Notizen", "GruppeId", "INTEGER NULL"),
                 ("Notizen", "PdfDatei", "TEXT NOT NULL DEFAULT ''"),
                 ("Notizen", "PdfName", "TEXT NOT NULL DEFAULT ''"),
                 ("Notizen", "PdfGroesse", "INTEGER NOT NULL DEFAULT 0"),
                 // AI-Chat: System-Prompt pro Chat
                 ("Chats", "SystemPrompt", "TEXT NOT NULL DEFAULT ''"),
                 ("Chats", "Favorit", "INTEGER NOT NULL DEFAULT 0"),
                 // AI-Chat: Metadaten pro Antwort
                 ("ChatNachrichten", "Denkprozess", "TEXT NOT NULL DEFAULT ''"),
                 ("ChatNachrichten", "Modell", "TEXT NOT NULL DEFAULT ''"),
                 ("ChatNachrichten", "DenkAufwand", "TEXT NOT NULL DEFAULT ''"),
                 ("ChatNachrichten", "TokensEin", "INTEGER NOT NULL DEFAULT 0"),
                 ("ChatNachrichten", "TokensAus", "INTEGER NOT NULL DEFAULT 0"),
                 ("ChatNachrichten", "DauerMs", "INTEGER NOT NULL DEFAULT 0"),
                 ("ChatNachrichten", "QuellenUrls", "TEXT NOT NULL DEFAULT ''"),
                 ("ChatNachrichten", "PreisEingabeProMillion", "REAL NOT NULL DEFAULT 0"),
                 ("ChatNachrichten", "PreisAusgabeProMillion", "REAL NOT NULL DEFAULT 0"),
                 ("ApiProfile", "PreisEingabeProMillion", "REAL NOT NULL DEFAULT 0"),
                 ("ApiProfile", "PreisAusgabeProMillion", "REAL NOT NULL DEFAULT 0"),
                 // AI-Chat: Parameter (Denkaufwand, Temperatur …)
                 ("ApiEinstellungen", "DenkAufwand", "TEXT NOT NULL DEFAULT 'aus'"),
                 ("ApiEinstellungen", "Temperatur", "REAL NULL"),
                 ("ApiEinstellungen", "TopP", "REAL NULL"),
                 ("ApiEinstellungen", "MaxTokens", "INTEGER NOT NULL DEFAULT 4096"),
                 ("ApiEinstellungen", "Ausfuehrlichkeit", "TEXT NOT NULL DEFAULT ''"),
                 ("ApiEinstellungen", "VerlaufLimit", "INTEGER NOT NULL DEFAULT 0"),
                 // AI-Chat: Dateien und Anhänge
                 ("ChatNachrichten", "DateiAnzahl", "INTEGER NOT NULL DEFAULT 0"),
                 ("ChatNachrichten", "DateiFormat", "TEXT NOT NULL DEFAULT ''"),
                 ("ChatNachrichten", "DateiId", "INTEGER NULL"),
                 ("ChatNachrichten", "AnhangName", "TEXT NOT NULL DEFAULT ''"),
                 ("ChatNachrichten", "AnhangInhalt", "TEXT NOT NULL DEFAULT ''"),
             })
    {
        if (DatenbankSchema.SpalteErgaenzen(db, tabelle, spalte, definition))
            startProtokoll.LogInformation("Datenbank: Spalte {Tabelle}.{Spalte} wurde ergänzt.", tabelle, spalte);
    }
    db.Database.ExecuteSqlRaw(@"CREATE INDEX IF NOT EXISTS ""IX_Notizen_GastBesitzHash"" ON ""Notizen"" (""GastBesitzHash"");");

    // Community: Kanäle, Antworten, Reaktionen, Erwähnungen, Blockierungen, Meldungen.
    // Idempotent und ohne Datenverlust (nur CREATE IF NOT EXISTS / ADD COLUMN / gezieltes UPDATE).
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""CommunityKanaele"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunityKanaele"" PRIMARY KEY AUTOINCREMENT,
            ""Slug"" TEXT NOT NULL,
            ""Name"" TEXT NOT NULL,
            ""Beschreibung"" TEXT NOT NULL,
            ""ErstelltVon"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""CommunityReaktionen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunityReaktionen"" PRIMARY KEY AUTOINCREMENT,
            ""NachrichtId"" INTEGER NOT NULL,
            ""UserId"" TEXT NOT NULL,
            ""Emoji"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""CommunityErwaehnungen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunityErwaehnungen"" PRIMARY KEY AUTOINCREMENT,
            ""NachrichtId"" INTEGER NOT NULL,
            ""ErwaehntUserId"" TEXT NOT NULL,
            ""Token"" TEXT NOT NULL,
            ""Gelesen"" INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""CommunityBlockierungen"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunityBlockierungen"" PRIMARY KEY AUTOINCREMENT,
            ""BlockiererId"" TEXT NOT NULL,
            ""BlockierterId"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""CommunityBerichte"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunityBerichte"" PRIMARY KEY AUTOINCREMENT,
            ""NachrichtId"" INTEGER NOT NULL,
            ""MelderId"" TEXT NOT NULL,
            ""Grund"" TEXT NOT NULL,
            ""Status"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL,
            ""BearbeitetVon"" TEXT NULL,
            ""BearbeitetAm"" TEXT NULL
        );
    ");
    foreach (var (spalte, definition) in new[]
             {
                 ("KanalId", "INTEGER NOT NULL DEFAULT 0"),
                 ("AntwortAufId", "INTEGER NULL"),
                 ("Verborgen", "INTEGER NOT NULL DEFAULT 0"),
                 ("VerborgenVon", "TEXT NULL"),
                 ("VerborgenAm", "TEXT NULL"),
             })
    {
        DatenbankSchema.SpalteErgaenzen(db, "CommunityNachrichten", spalte, definition);
    }
    db.Database.ExecuteSqlRaw(@"
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_CommunityKanaele_Slug"" ON ""CommunityKanaele"" (""Slug"");
        CREATE INDEX IF NOT EXISTS ""IX_CommunityNachrichten_KanalId_Id"" ON ""CommunityNachrichten"" (""KanalId"", ""Id"");
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_CommunityReaktionen_NachrichtId_UserId_Emoji"" ON ""CommunityReaktionen"" (""NachrichtId"", ""UserId"", ""Emoji"");
        CREATE INDEX IF NOT EXISTS ""IX_CommunityErwaehnungen_ErwaehntUserId_Gelesen"" ON ""CommunityErwaehnungen"" (""ErwaehntUserId"", ""Gelesen"");
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_CommunityBlockierungen_BlockiererId_BlockierterId"" ON ""CommunityBlockierungen"" (""BlockiererId"", ""BlockierterId"");
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_CommunityBerichte_NachrichtId_MelderId"" ON ""CommunityBerichte"" (""NachrichtId"", ""MelderId"");
        INSERT OR IGNORE INTO ""CommunityKanaele"" (""Slug"", ""Name"", ""Beschreibung"", ""ErstelltVon"", ""Erstellt"") VALUES
            ('allgemein', 'Allgemein', 'Alles rund ums Lernen und die Community', '', '2026-01-01 00:00:00'),
            ('fragen', 'Fragen & Hilfe', 'Fragen zu Stapeln, Lerninhalten und der App', '', '2026-01-01 00:00:00'),
            ('lerntipps', 'Lerntipps', 'Methoden und Erfahrungen zum Lernen', '', '2026-01-01 00:00:00');
        UPDATE ""CommunityNachrichten""
           SET ""KanalId"" = (SELECT ""Id"" FROM ""CommunityKanaele"" WHERE ""Slug"" = 'allgemein')
         WHERE ""KanalId"" = 0 OR ""KanalId"" NOT IN (SELECT ""Id"" FROM ""CommunityKanaele"");
    ");

    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_Stapel_Oeffentlich_UserId\" ON \"Stapel\" (\"Oeffentlich\", \"UserId\");");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""DemoSpeicherungen"" (
            ""TokenHash"" TEXT NOT NULL CONSTRAINT ""PK_DemoSpeicherungen"" PRIMARY KEY,
            ""KartenJson"" TEXT NOT NULL,
            ""Geaendert"" TEXT NOT NULL,
            ""Ablauf"" TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ""IX_DemoSpeicherungen_Ablauf"" ON ""DemoSpeicherungen"" (""Ablauf"");
    ");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""BoersenDepots"" (
            ""UserId"" TEXT NOT NULL CONSTRAINT ""PK_BoersenDepots"" PRIMARY KEY,
            ""Daten"" TEXT NOT NULL,
            ""Geaendert"" TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ""BoersenGruppen"" (
            ""Id"" TEXT NOT NULL CONSTRAINT ""PK_BoersenGruppen"" PRIMARY KEY,
            ""Daten"" TEXT NOT NULL,
            ""Geaendert"" TEXT NOT NULL
        );
    ");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""PcBrueckeSchluessel"" (
            ""BenutzerId"" INTEGER NOT NULL CONSTRAINT ""PK_PcBrueckeSchluessel"" PRIMARY KEY,
            ""Hash"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_PcBrueckeSchluessel_Hash"" ON ""PcBrueckeSchluessel"" (""Hash"");
    ");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""DawWolkeSchluessel"" (
            ""BenutzerId"" INTEGER NOT NULL CONSTRAINT ""PK_DawWolkeSchluessel"" PRIMARY KEY,
            ""Hash"" TEXT NOT NULL,
            ""Erstellt"" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_DawWolkeSchluessel_Hash"" ON ""DawWolkeSchluessel"" (""Hash"");
    ");

    // Beim Start festhalten, welcher Quellstand tatsächlich läuft und welche
    // Datenbankdatei benutzt wird. Erscheint dieser Marker beim Start nicht,
    // wurde eine veraltete Programmdatei aus bin/ gestartet (kein echter Neubau).
    startProtokoll.LogInformation(
        "### AUSBAUSTAND 2026-10-26-A (Chat-Dateien/CSV, Anhaenge, Retro-Rechner) ###");
    startProtokoll.LogInformation(
        "Datenbank: {Pfad} | Arbeitsverzeichnis: {Cwd}",
        db.Database.GetDbConnection().DataSource, Directory.GetCurrentDirectory());

    // Gleich beim Start auflösen: So steht eine falsche Einstellung des eigenen
    // Sprachmodells sofort im Protokoll und nicht erst beim ersten Klick.
    var lokaleKi = app.Services.GetRequiredService<LokaleKi>();
    if (!lokaleKi.Eingerichtet)
        startProtokoll.LogInformation("Eigenes Sprachmodell ist nicht eingerichtet (Abschnitt \"LokaleKi\").");

    await VokabelSets.SynchronisierenOeffentlicheSetsAsync(
        db,
        app.Environment.ContentRootPath,
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Vokabelsets"));

    // Bestehende Einzel-Einstellungen (altes Schema) einmalig in Profile übernehmen.
    var alteEinstellungen = db.ApiEinstellungen.Where(e => !string.IsNullOrWhiteSpace(e.ApiKey)).ToList();
    foreach (var e in alteEinstellungen)
    {
        var hatProfil = db.ApiProfile.Any(p => p.UserId == e.UserId);
        if (!hatProfil)
        {
            db.ApiProfile.Add(new ApiProfil
            {
                UserId = e.UserId,
                Name = e.Anbieter == "anthropic" ? "Claude" : "OpenAI",
                Anbieter = e.Anbieter,
                ApiKey = e.ApiKey,
                Model = e.Model,
                BaseUrl = e.BaseUrl
            });
        }
    }
    db.SaveChanges();
}

// Muss ganz am Anfang stehen, damit alles Folgende Schema/IP des Besuchers kennt.
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// Kleinschreibung verhindert einen Canonical-Redirect bei der internen
// Fehlerseiten-Ausführung, der sonst aus einer 404 eine weitergeleitete 200 macht.
app.UseWhen(k => !(libreChat.Aktiv
    && (string.Equals(k.Request.Host.Host, libreChatHost, StringComparison.OrdinalIgnoreCase)
        || k.Request.Path.StartsWithSegments("/connect")
        || k.Request.Path.StartsWithSegments("/.well-known")
        || k.Request.Path.StartsWithSegments("/internal/librechat"))),
    zweig => zweig.UseStatusCodePagesWithReExecute("/fehler404", "?code={0}"));

// Unverschlüsselte Aufrufe (laut X-Forwarded-Proto) sofort auf HTTPS umleiten.
if (!app.Environment.IsDevelopment())
{
    app.Use(async (kontext, next) =>
    {
        if (!kontext.Request.IsHttps)
        {
            var ziel = "https://" + kontext.Request.Host + kontext.Request.PathBase + kontext.Request.Path + kontext.Request.QueryString;
            kontext.Response.Redirect(ziel, permanent: true);
            return;
        }
        await next();
    });
}

// Sicherheits-Header für alle Antworten.
app.Use(async (kontext, next) =>
{
    if (libreChat.Aktiv && string.Equals(kontext.Request.Host.Host,
        libreChatHost, StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }
    var h = kontext.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";

    // openDAW (/daw) braucht eigene Regeln: die Rahmenseite bettet die Anwendung in einen
    // gleichherkünftigen iframe ein (unsere übliche Regel verbietet jedes Einbetten), und die
    // Anwendung selbst führt WebAssembly aus, erzeugt Worker aus blob: und bringt Plugins mit.
    // Deshalb hier eine eigene, bewusst weitere Richtlinie – sie gilt nur unterhalb von /daw.
    if (kontext.Request.Path.StartsWithSegments(Karteikarten_WebApp.Services.OpenDawDienst.Pfad,
            StringComparison.OrdinalIgnoreCase))
    {
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = "camera=(), geolocation=(), microphone=(self), midi=(self)";
        h["Content-Security-Policy"] =
            "default-src 'self' blob: data:; " +
            "script-src 'self' 'unsafe-inline' 'unsafe-eval' 'wasm-unsafe-eval' blob:; " +
            "style-src 'self' 'unsafe-inline'; " +
            // Profilbilder zur Mitwirkendenliste (GitHub erlaubt sie ausdrücklich für fremde
            // Seiten: access-control-allow-origin * und cross-origin-resource-policy).
            "img-src 'self' data: blob: https://avatars.githubusercontent.com; " +
            "font-src 'self' data:; " +
            // Alles kommt vom eigenen Server: assets.opendaw.studio gibt seine CORS-Freigabe
            // nur für opendaw.studio selbst, von hier aus wäre jede Anfrage dorthin blockiert.
            // Einzige Ausnahme: die öffentliche GitHub-Liste der Mitwirkenden auf der Infoseite –
            // ohne Anmeldedaten, und die Nennung der Urheber gehört zur AGPL ohnehin dazu.
            "connect-src 'self' blob: data: https://api.github.com; " +
            "worker-src 'self' blob:; " +
            "media-src 'self' blob: data:; " +
            "frame-src 'self' blob:; " +
            "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";
        await next();
        return;
    }

    // PhotoCraft (/bildbearbeiten): Rahmenseite mit gleichherkünftigem iframe, WebAssembly,
    // Worker aus blob:. Anders als openDAW OHNE Isolations-Kopfzeilen – siehe PhotoCraftDienst.
    // frame-ancestors 'self' ist nötig und ausreichend: die Rahmenseite liegt auf derselben
    // Herkunft, und PhotoCraft verbietet nur ein frame-ancestors, das sie ausschließt.
    if (kontext.Request.Path.StartsWithSegments(Karteikarten_WebApp.Services.PhotoCraftDienst.Pfad,
            StringComparison.OrdinalIgnoreCase))
    {
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = "camera=(), geolocation=(), microphone=()";
        h["Content-Security-Policy"] =
            "default-src 'self' blob: data:; " +
            "script-src 'self' 'unsafe-inline' 'unsafe-eval' 'wasm-unsafe-eval' blob:; " +
            "style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: blob:; " +
            "font-src 'self' data:; " +
            // Alles kommt vom eigenen Server; PhotoCraft arbeitet ohnehin ohne fremde Dienste.
            "connect-src 'self' blob: data:; " +
            "worker-src 'self' blob:; " +
            "frame-src 'self' blob:; " +
            "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";
        await next();
        return;
    }

    // Die openDAW-Handbücher (/manuals) sind eine eigene kleine Anwendung aus demselben
    // Quelltext. Sie braucht keine Isolation (kein SharedArrayBuffer), aber auch nichts von
    // fremden Servern – deshalb hier eine knappe, eigene Richtlinie statt der Hausregel mit
    // ihrer CDN-Freigabe. Siehe Services/OpenDawDienst.cs.
    if (kontext.Request.Path.StartsWithSegments(Karteikarten_WebApp.Services.OpenDawDienst.HandbuchPfad,
            StringComparison.OrdinalIgnoreCase))
    {
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = "camera=(), geolocation=(), microphone=()";
        h["Content-Security-Policy"] =
            "default-src 'self'; " +
            "script-src 'self'; " +
            // Die Seiten bringen ihre Gestaltung in einem <style>-Block mit.
            "style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: blob:; " +
            // Die Schriften holt die Anwendung selbst und baut sie als FontFace ein.
            "font-src 'self' data:; connect-src 'self'; " +
            "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
        await next();
        return;
    }

    // „Foto retten“ (/fotoretten) rechnet mit WebAssembly im Browser des Besuchers
    // (onnxruntime-web). Dafür braucht script-src 'wasm-unsafe-eval', und die Rechenfäden
    // laufen als Worker aus blob:. Nur diese eine Seite bekommt die beiden Zusätze.
    var fotoRetten = kontext.Request.Path.StartsWithSegments(
        Karteikarten_WebApp.Services.FotoRettenDienst.Pfad, StringComparison.OrdinalIgnoreCase);
    var scribbleSpiel = kontext.Request.Path.StartsWithSegments("/spiele/scribble", StringComparison.OrdinalIgnoreCase);
    var einbettbar = kontext.Request.Path.Equals("/werkzeuge/rechner/index.html", StringComparison.OrdinalIgnoreCase)
        || kontext.Request.Path.Equals("/boerse/spiel/index.html", StringComparison.OrdinalIgnoreCase)
        || kontext.Request.Path.StartsWithSegments("/spiele/schafkopf/spiel", StringComparison.OrdinalIgnoreCase)
        || scribbleSpiel;
    var socketQuelle = scribbleSpiel
        && Uri.CheckHostName(kontext.Request.Host.Host) != UriHostNameType.Unknown
        ? (kontext.Request.IsHttps ? "wss://" : "ws://") + kontext.Request.Host.ToUriComponent()
        : "";
    h["X-Frame-Options"] = einbettbar ? "SAMEORIGIN" : "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    // Standortabfrage nur auf der einen Werkzeugseite, die sie anbietet (Sonnenzeiten); der Browser fragt
    // den Besucher trotzdem jedes Mal. Überall sonst bleiben Kamera, Mikrofon und Standort gesperrt.
    var ortErlaubt = kontext.Request.Path.StartsWithSegments("/werkzeuge/sonne", StringComparison.OrdinalIgnoreCase)
        || kontext.Request.Path.StartsWithSegments("/wetter", StringComparison.OrdinalIgnoreCase);
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=" + (ortErlaubt ? "(self)" : "()");
    h["Content-Security-Policy"] =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net"
            + (fotoRetten ? " 'wasm-unsafe-eval' blob:" : "") + "; " +
        "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
        "img-src 'self' data: blob: https:; " +
        "font-src 'self' data: https://cdn.jsdelivr.net; " +
        // Vorgelesener Text kommt als WAV vom eigenen Server und wird im Browser als Blob
        // abgespielt (wwwroot/js/vorlesen.js). Ohne media-src gälte default-src, und das
        // verbietet blob:.
        "media-src 'self' blob: data:; " +
        "connect-src 'self'" + (socketQuelle.Length > 0 ? " " + socketQuelle : "") + "; " +
        // Firefox prüft auch Blob-Downloads aus dem Spielframe gegen dessen Einbettungsrichtlinie.
        (scribbleSpiel ? "frame-src 'self' blob:; " : "") +
        (fotoRetten ? "worker-src 'self' blob:; " : "") +
        "object-src 'none'; base-uri 'self'; form-action 'self'" +
        (libreChat.Aktiv ? " " + new Uri(libreChat.ChatUrl).GetLeftPart(UriPartial.Authority) : "") +
        "; frame-ancestors " + (einbettbar ? "'self'" : "'none'");

    // „Foto retten“ rechnet im Browser. Mit nur einem Faden dauert die Kratzererkennung
    // auf einem 512er Bild gemessene 20,7 Sekunden, mit vier Fäden 6,0. Mehrere Fäden setzen
    // SharedArrayBuffer voraus, und den gibt der Browser nur auf einer kreuzherkunfts-
    // isolierten Seite frei. Deshalb hier – und NUR hier – die beiden Kopfzeilen.
    //
    // Das geht nur gut, solange jede fremde Datei der Seite eine CORP-Kopfzeile mitbringt.
    // Geprüft: cdn.jsdelivr.net (Bootstrap) sendet „cross-origin-resource-policy:
    // cross-origin“ und ist die einzige fremde Quelle im Layout. Kommt irgendwann eine
    // zweite dazu, die das nicht tut, bleibt sie auf dieser einen Seite stumm – dann hier
    // auf „credentialless“ wechseln.
    if (fotoRetten)
    {
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        h["Cross-Origin-Embedder-Policy"] = "require-corp";
    }

    await next();
});

// Die Weiterleitung auf HTTPS übernimmt in Produktion Caddy.
if (app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

// Das frühere „AI API Chat“-Fenster ist durch LibreChat ersetzt. Die API-Einstellungen
// (/apichat/einstellungen) bleiben für die KI-Funktionen in Notizen und Karteikarten erreichbar.
if (libreChat.Aktiv)
{
    app.Use(async (kontext, next) =>
    {
        var pfad = kontext.Request.Path;
        if (!string.Equals(kontext.Request.Host.Host, libreChatHost, StringComparison.OrdinalIgnoreCase)
            && (pfad.Equals("/apichat", StringComparison.OrdinalIgnoreCase)
                || pfad.Equals("/apichat/", StringComparison.OrdinalIgnoreCase)
                || pfad.StartsWithSegments("/apichat/index", StringComparison.OrdinalIgnoreCase)
                || pfad.StartsWithSegments("/apichat/umbenennen", StringComparison.OrdinalIgnoreCase)))
        {
            kontext.Response.Redirect("/Konto/Ki?handler=Oeffnen");
            return;
        }
        await next();
    });
}

app.UseRouting();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseAuthentication();
// Nach der Anmeldung, damit die Grenzen pro Konto zählen (User.Identity.Name) und nicht
// alle Nutzer hinter einer IP-Adresse (z. B. Schulnetz) gemeinsam bremsen.
app.UseRateLimiter();
// Merkt sich je Konto den zuletzt benutzten Bereich, 24 Stunden im Arbeitsspeicher (Services/Cockpit.cs)
app.Use((kontext, next) => string.Equals(kontext.Request.Host.Host, libreChatHost, StringComparison.OrdinalIgnoreCase)
    ? next() : kontext.RequestServices.GetRequiredService<Anwesenheit>().MitschreibenAsync(kontext, next));

// Upload-Bilder liegen aus Kompatibilitätsgründen unter wwwroot. Den direkten
// statischen Zugriff darauf ersetzen wir durch eine Besitzer-/Freigabeprüfung.
app.Use(async (kontext, next) =>
{
    if (!kontext.Request.Path.StartsWithSegments("/uploads/karten", out var rest))
    {
        await next();
        return;
    }

    var restPfad = (rest.Value ?? "").TrimStart('/');
    var dateiname = Path.GetFileName(restPfad);
    if (string.IsNullOrWhiteSpace(dateiname) || dateiname != restPfad)
    {
        kontext.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var webPfad = "/uploads/karten/" + dateiname;
    var benutzer = kontext.User.Identity?.Name;
    var db = kontext.RequestServices.GetRequiredService<AppDbContext>();
    var karteFreigegeben = await db.Karten.AnyAsync(k =>
        (k.Inhalt!.BildVorderseite == webPfad || k.Inhalt.BildRueckseite == webPfad)
        && (k.Stapel!.Oeffentlich || (benutzer != null && k.Stapel.UserId == benutzer)));
    var artikelFreigegeben = await db.Artikel.AnyAsync(a =>
        a.Titelbild == webPfad
        && (a.Veroeffentlicht || (benutzer != null && a.UserId == benutzer)));

    if (!karteFreigegeben && !artikelFreigegeben)
    {
        kontext.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var webRoot = string.IsNullOrWhiteSpace(app.Environment.WebRootPath)
        ? Path.Combine(app.Environment.ContentRootPath, "wwwroot")
        : app.Environment.WebRootPath;
    var dateipfad = Path.Combine(webRoot, BildSpeicher.Unterordner, dateiname);
    if (!File.Exists(dateipfad))
    {
        kontext.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var typen = new FileExtensionContentTypeProvider();
    kontext.Response.ContentType = typen.TryGetContentType(dateiname, out var inhaltstyp)
        ? inhaltstyp
        : "application/octet-stream";
    kontext.Response.Headers["Cache-Control"] = "no-store";
    kontext.Response.Headers["X-Content-Type-Options"] = "nosniff";
    await kontext.Response.SendFileAsync(dateipfad);
});

// Hunspell-Wortlisten (.dic) kennt der Standard-Typanbieter nicht; ohne Typ liefert
// UseStaticFiles sie nicht aus und die Anfrage fällt in die Razor-Pages-Pipeline.
var statischeTypen = new FileExtensionContentTypeProvider();
statischeTypen.Mappings[".dic"] = "text/plain";
// Börsenspiel-Seite mit Versionsnummern an app.js/markt.js/style.css (sonst zeigt Cloudflare nach
// einem Deploy bis zu 4 Std. die alten Dateien), siehe Services/Boerse/BoersenSeite.cs.
app.Use(async (kontext, next) =>
{
    if (!(HttpMethods.IsGet(kontext.Request.Method) || HttpMethods.IsHead(kontext.Request.Method))
        || !kontext.Request.Path.Equals(Karteikarten_WebApp.Services.Boerse.BoersenSeite.Pfad, StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }
    kontext.Response.ContentType = "text/html; charset=utf-8";
    kontext.Response.Headers.CacheControl = "no-cache";
    var html = Karteikarten_WebApp.Services.Boerse.BoersenSeite.Html(app.Environment.WebRootPath);
    if (HttpMethods.IsGet(kontext.Request.Method)) await kontext.Response.WriteAsync(html);
});
// openDAW (Reiter „openDAW“): fertig gebaute Dateien aus einem Ordner außerhalb des Projekts.
// Alles unter /daw ist nur angemeldet erreichbar und trägt die drei Isolations-Kopfzeilen –
// ohne sie gibt der Browser SharedArrayBuffer nicht frei und die Audio-Engine startet nicht.
// Siehe Services/OpenDawDienst.cs und deploy/opendaw/einrichten.sh.
app.Use(async (kontext, next) =>
{
    if (!kontext.Request.Path.StartsWithSegments(Karteikarten_WebApp.Services.OpenDawDienst.Pfad,
            StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }
    // Zwei Dinge holt openDAW bewusst ohne Anmeldedaten (credentials: "omit"): die KI-Modelle
    // (ModelStore.ts) und die Schriften (lib/dom/src/fonts.ts). Ohne Ausnahme antwortet hier
    // die Anmeldeseite, und der Browser meldet „Invalid font data“ bzw. lädt kein Modell.
    // Beides ist frei verfügbar (Rubik und Open Sans stehen unter der SIL Open Font License).
    var ohneAnmeldung =
        kontext.Request.Path.StartsWithSegments(
            Karteikarten_WebApp.Services.OpenDawDienst.AppPfad + "/models", StringComparison.OrdinalIgnoreCase)
        || kontext.Request.Path.StartsWithSegments(
            Karteikarten_WebApp.Services.OpenDawDienst.AppPfad + "/fonts", StringComparison.OrdinalIgnoreCase);
    if (!ohneAnmeldung && kontext.User.Identity?.IsAuthenticated != true)
    {
        kontext.Response.Redirect("/Konto/Login?ReturnUrl=" +
            Uri.EscapeDataString(kontext.Request.Path + kontext.Request.QueryString));
        return;
    }
    Karteikarten_WebApp.Services.OpenDawDienst.KopfzeilenSetzen(kontext.Response);
    await next();
});

var dawApp = Karteikarten_WebApp.Services.OpenDawDienst.AppOrdner(app.Configuration);
if (Directory.Exists(dawApp))
{
    var dawTypen = new FileExtensionContentTypeProvider();
    dawTypen.Mappings[".wasm"] = "application/wasm";
    dawTypen.Mappings[".onnx"] = "application/octet-stream";
    // WebCLAP-Plugins: gepackte Bündel, die openDAW selbst auspackt. Ohne Eintrag hier
    // liefert UseStaticFiles sie gar nicht aus (unbekannte Endung).
    dawTypen.Mappings[".wclap"] = "application/octet-stream";
    dawTypen.Mappings[".tar"] = "application/x-tar";
    dawTypen.Mappings[".gz"] = "application/gzip";
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(dawApp),
        RequestPath = Karteikarten_WebApp.Services.OpenDawDienst.AppPfad,
        ContentTypeProvider = dawTypen,
        // Soundfonts heißen nur nach ihrer UUID, ohne Endung, und Presets enden auf .odp.
        // Ohne diese beiden Zeilen würde der SPA-Rückfall darauf index.html ausliefern.
        ServeUnknownFileTypes = true,
        DefaultContentType = "application/octet-stream",
        OnPrepareResponse = ctx => Karteikarten_WebApp.Services.OpenDawDienst.KopfzeilenSetzen(ctx.Context.Response)
    });

    // Rückfall für die Einzelseiten-Anwendung: was es als Datei nicht gibt, beantwortet index.html.
    // Im Entwicklungsserver von openDAW macht das ein Vite-Plugin, im Betrieb müssen wir es tun.
    app.Use(async (kontext, next) =>
    {
        var pfad = kontext.Request.Path;
        if (!HttpMethods.IsGet(kontext.Request.Method)
            || !pfad.StartsWithSegments(Karteikarten_WebApp.Services.OpenDawDienst.AppPfad, StringComparison.OrdinalIgnoreCase)
            || Path.HasExtension(pfad.Value))
        {
            await next();
            return;
        }
        kontext.Response.ContentType = "text/html; charset=utf-8";
        Karteikarten_WebApp.Services.OpenDawDienst.KopfzeilenSetzen(kontext.Response);
        await kontext.Response.SendFileAsync(Path.Combine(dawApp, "index.html"));
    });
}

// „Foto retten“ (/fotoretten/dateien): Rechenbibliothek (onnxruntime-web) und die ONNX-Modelle,
// zusammen einige hundert MB und deshalb außerhalb des Projekts (nicht in Git). Reine statische
// Dateien, ohne Anmeldung – die Seite ist auch für Gäste da. Gerechnet wird im Browser des
// Besuchers, der Server liefert nur aus. Siehe Services/FotoRettenDienst.cs und
// deploy/fotoretten/einrichten.sh.
var fotoRettenOrdner = Karteikarten_WebApp.Services.FotoRettenDienst.Ordner(app.Configuration);
if (Directory.Exists(fotoRettenOrdner))
{
    var fotoTypen = new FileExtensionContentTypeProvider();
    fotoTypen.Mappings[".wasm"] = "application/wasm";
    fotoTypen.Mappings[".mjs"] = "text/javascript";
    // Ohne Eintrag liefert UseStaticFiles unbekannte Endungen gar nicht aus.
    fotoTypen.Mappings[".onnx"] = "application/octet-stream";
    fotoTypen.Mappings[".data"] = "application/octet-stream";
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(fotoRettenOrdner),
        RequestPath = Karteikarten_WebApp.Services.FotoRettenDienst.DateiPfad,
        ContentTypeProvider = fotoTypen,
        OnPrepareResponse = ctx =>
        {
            // Laufzeit und Modelle ändern sich nur beim Einrichten, und es geht um hunderte
            // Megabyte. Darum 30 Tage statt einem – der zweite Besuch ist dann sofort da.
            ctx.Context.Response.Headers["Cache-Control"] = "public, max-age=2592000";
            ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            // Die Seite ist kreuzherkunfts-isoliert (siehe CSP-Middleware). Dann will der
            // Browser auch von den eigenen Dateien eine Erlaubnis sehen.
            ctx.Context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        }
    });
}

// Planbibliothek (Reiter „📐 Pläne“): die Planblätter und Aufnahmen aus einem Ordner außerhalb
// des Projekts (einige hundert MB, nicht in Git). Reine Bilddateien, ohne Anmeldung – die Seite
// ist auch für Gäste da. Siehe Services/PlanBibliothek.cs und deploy/plaene/einrichten.sh.
var plaeneBilder = Karteikarten_WebApp.Services.PlanBibliothek.BilderOrdner(app.Configuration);
if (Directory.Exists(plaeneBilder))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(plaeneBilder),
        RequestPath = Karteikarten_WebApp.Services.PlanBibliothek.BildPfad,
        OnPrepareResponse = ctx =>
        {
            // Die Bilder ändern sich nur, wenn das Einrichtskript neu läuft, und dann unter
            // neuem Namen. 30 Tage – der zweite Besuch ist dadurch sofort da.
            ctx.Context.Response.Headers["Cache-Control"] = "public, max-age=2592000";
            ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        }
    });
}

// PhotoCraft (Reiter „Bild bearbeiten“): fertig gebaute Dateien aus einem Ordner außerhalb des
// Projekts, genau wie openDAW. Alles unter /bildbearbeiten trägt die Isolations-Kopfzeilen –
// ob dieser Build sie braucht, ist nicht dokumentiert; mit ihnen läuft er in beiden Fällen.
// Siehe Services/PhotoCraftDienst.cs und deploy/photocraft/einrichten.sh.
var photoCraftApp = Karteikarten_WebApp.Services.PhotoCraftDienst.AppOrdner(app.Configuration);
if (Directory.Exists(photoCraftApp))
{
    var photoTypen = new FileExtensionContentTypeProvider();
    photoTypen.Mappings[".wasm"] = "application/wasm";
    photoTypen.Mappings[".mjs"] = "text/javascript";
    var photoDateien = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(photoCraftApp);

    // Ohne Schrägstrich am Ende zeigt „/bildbearbeiten/app“ auf nichts. Der Rahmen ruft zwar
    // „/bildbearbeiten/app/“ auf, aber wer die Adresse von Hand eintippt, soll nicht bei der
    // Anmeldung landen. Nur dieser eine Pfad, alles darunter geht unberührt weiter.
    app.Use(async (kontext, next) =>
    {
        if (HttpMethods.IsGet(kontext.Request.Method)
            && kontext.Request.Path.Equals(Karteikarten_WebApp.Services.PhotoCraftDienst.AppPfad,
                StringComparison.OrdinalIgnoreCase))
        {
            kontext.Response.Redirect(Karteikarten_WebApp.Services.PhotoCraftDienst.AppPfad + "/"
                + kontext.Request.QueryString);
            return;
        }
        await next();
    });

    // „/bildbearbeiten/app/“ ist ein Ordner, keine Datei. Ohne diese Zeilen liefert
    // UseStaticFiles dafür nichts aus, die Anfrage fällt in die Razor-Pipeline und endet bei
    // der Anmeldung – im Rahmen stand dann nur eine leere Fläche. UseDefaultFiles schreibt
    // diesen einen Pfad auf index.html um und lässt alles andere in Ruhe; es ist kein
    // SPA-Rückfall, den PhotoCraft ausdrücklich nicht haben will.
    app.UseDefaultFiles(new DefaultFilesOptions
    {
        FileProvider = photoDateien,
        RequestPath = Karteikarten_WebApp.Services.PhotoCraftDienst.AppPfad,
        DefaultFileNames = new List<string> { "index.html" }
    });

    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = photoDateien,
        RequestPath = Karteikarten_WebApp.Services.PhotoCraftDienst.AppPfad,
        ContentTypeProvider = photoTypen,
        // Die WebAssembly liegt als app/*.part-aa, eine Endung, die kein Server kennt. Ohne
        // diese zwei Zeilen antwortet UseStaticFiles darauf mit 404 und die Anwendung startet
        // nicht. Unverändert ausliefern ist genau richtig: die Teile sind schon gepackt, die
        // Seite packt sie selbst wieder aus (HOSTING.md, „The parts as they are“).
        ServeUnknownFileTypes = true,
        DefaultContentType = "application/octet-stream",
        OnPrepareResponse = ctx => Karteikarten_WebApp.Services.PhotoCraftDienst.KopfzeilenSetzen(
            ctx.Context.Response, ctx.File.Name)
    });
    // Kein Rückfall auf index.html: PhotoCraft verlangt ausdrücklich, dass fehlende Dateien
    // einen 404 ergeben – sonst verdeckt der Rückfall eine unvollständige Einrichtung.
}

// Die Handbücher von openDAW (/manuals): ebenfalls ein fertiger Build neben der Anwendung.
// Der Pfad muss genau „/manuals“ sein – openDAW verweist überall fest darauf (OpenDawDienst).
var dawHandbuch = Path.GetFullPath(Karteikarten_WebApp.Services.OpenDawDienst.HandbuchOrdner(app.Configuration));
if (Directory.Exists(dawHandbuch))
{
    var handbuchPfad = Karteikarten_WebApp.Services.OpenDawDienst.HandbuchPfad;
    app.Use(async (kontext, next) =>
    {
        if (!kontext.Request.Path.StartsWithSegments(handbuchPfad, StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }
        // Wie unter /daw: nur angemeldet. Ausnahme sind allein die Schriften, denn die holt
        // openDAW bewusst ohne Anmeldedaten (credentials: "omit", lib/dom/src/fonts.ts) –
        // sonst antwortet dort die Anmeldeseite und der Browser meldet „Invalid font data“.
        var ohneAnmeldung = kontext.Request.Path.StartsWithSegments(
            handbuchPfad + "/fonts", StringComparison.OrdinalIgnoreCase);
        if (!ohneAnmeldung && kontext.User.Identity?.IsAuthenticated != true)
        {
            kontext.Response.Redirect("/Konto/Login?ReturnUrl=" +
                Uri.EscapeDataString(kontext.Request.Path + kontext.Request.QueryString));
            return;
        }
        await next();
    });

    var handbuchTypen = new FileExtensionContentTypeProvider();
    // Jede Handbuchseite liegt zweimal da: als fertiges HTML (für den ersten Aufruf) und als
    // Markdown, das die Anwendung beim Weiterklicken selbst nachlädt (ManualPage.tsx).
    handbuchTypen.Mappings[".md"] = "text/markdown; charset=utf-8";
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(dawHandbuch),
        RequestPath = handbuchPfad,
        ContentTypeProvider = handbuchTypen
    });

    // Die Adressen haben keine Endung (/manuals/latency), auf der Platte liegt latency.html.
    // Das übernimmt beim Entwickeln ein Vite-Plugin, im Betrieb müssen wir es tun.
    app.Use(async (kontext, next) =>
    {
        var pfad = kontext.Request.Path;
        if (!(HttpMethods.IsGet(kontext.Request.Method) || HttpMethods.IsHead(kontext.Request.Method))
            || !pfad.StartsWithSegments(handbuchPfad, StringComparison.OrdinalIgnoreCase)
            || Path.HasExtension(pfad.Value))
        {
            await next();
            return;
        }
        var rest = (pfad.Value ?? "")[handbuchPfad.Length..].Trim('/');
        var datei = Path.GetFullPath(Path.Combine(dawHandbuch,
            rest.Length == 0 ? "index.html" : rest.Replace('/', Path.DirectorySeparatorChar) + ".html"));
        // Nur innerhalb des Handbuchordners ausliefern (Schutz vor „../“ in der Adresse).
        if (!datei.StartsWith(dawHandbuch + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || !File.Exists(datei))
        {
            await next();
            return;
        }
        kontext.Response.ContentType = "text/html; charset=utf-8";
        if (HttpMethods.IsGet(kontext.Request.Method)) await kontext.Response.SendFileAsync(datei);
    });
}

// Die openDAW-Sicherung: openDAW sichert seine Projekte über diesen Endpunkt in den Ordner
// des angemeldeten Kontos (Services/DawWolke.cs). Angemeldet wird dort mit dem Token von
// /dawwolke, nicht mit dem Anmelde-Plätzchen - openDAW kennt nur diesen einen Kopf.
Karteikarten_WebApp.Services.DawWolke.Registrieren(app);

// Eigener Programmtext (JS, CSS, HTML, JSON) wird vor dem Benutzen nachgefragt.
//
// Warum: Diese Dateien tragen keine Versionsnummer im Namen – eine Seite lädt schlicht
// „vereinfachen.js“. Ohne Cache-Control schickt ASP.NET nur ETag und Last-Modified, und Cloudflare
// setzt dann seine eigene Vorgabe für Programmtext ein. Eine geänderte Oberfläche wäre so stunden-
// lang nicht zu sehen, obwohl sie längst ausgeliefert ist.
//
// „no-cache“ heißt nicht „nicht aufheben“, sondern „vor dem Benutzen nachfragen“: Der Browser
// behält die Datei und schickt ihr ETag mit; ist sie unverändert, antwortet der Server mit 304 und
// ohne Inhalt. Das kostet eine kurze Anfrage und spart die Übertragung.
//
// Alles andere – Bilder, Schriften, Töne, auch die Nutzerbilder unter wwwroot/uploads – bleibt
// bewusst ohne eigene Kopfzeile, also so, wie es immer war. Eine pauschale Dauer wäre hier falsch:
// Unter uploads liegen Dateien, die der Nutzer selbst austauscht, und die hingen dann fest.
//
// Hinweis: Das Börsenspiel braucht das nicht – Services/Boerse/BoersenSeite.cs hängt an seine
// eigenen Dateien ohnehin eine Prüfsumme (app.js?v=1a2b3c…), und eine geänderte Datei ist damit
// eine neue Adresse.
var sofortSichtbar = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".js", ".css", ".html", ".htm", ".json" };
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = statischeTypen,
    OnPrepareResponse = ctx =>
    {
        if (sofortSichtbar.Contains(Path.GetExtension(ctx.File.Name)))
            ctx.Context.Response.Headers["Cache-Control"] = "public, no-cache";
    }
});
// Doppelte Inhalte vermeiden: /Werkzeuge und /werkzeuge sind sonst dieselbe Seite.
// Der Freigabe-Link enthält einen Schlüssel, bei dem die Schreibweise zählt, und bleibt unberührt.
app.Use(async (kontext, next) =>
{
    var pfad = kontext.Request.Path.Value ?? "";
    var libreChatAnfrage = libreChat.Aktiv && string.Equals(kontext.Request.Host.Host,
        libreChatHost, StringComparison.OrdinalIgnoreCase);
    if (!libreChatAnfrage
        && (HttpMethods.IsGet(kontext.Request.Method) || HttpMethods.IsHead(kontext.Request.Method))
        && pfad.Any(char.IsUpper)
        && !pfad.StartsWith("/notizen/geteilt/", StringComparison.OrdinalIgnoreCase)
        && !kontext.Request.Path.StartsWithSegments("/spiele/scribble", StringComparison.OrdinalIgnoreCase))
    {
        kontext.Response.Redirect(kontext.Request.PathBase + pfad.ToLowerInvariant() + kontext.Request.QueryString, permanent: true);
        return;
    }
    await next();
});

// WebSocket-Verbindungen zum Spiel nur von der eigenen Seite zulassen (Schutz vor Missbrauch durch fremde Webseiten).
app.Use(async (kontext, next) =>
{
    if (kontext.Request.Path.StartsWithSegments("/spiele", StringComparison.OrdinalIgnoreCase)
        && kontext.Request.Path.Value!.Contains("/hub", StringComparison.OrdinalIgnoreCase)
        && kontext.Request.Headers.Origin.ToString() is { Length: > 0 } herkunft
        && !(Uri.TryCreate(herkunft, UriKind.Absolute, out var herkunftUri)
             && string.Equals(herkunftUri.Authority, kontext.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
    {
        kontext.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

app.UseAuthorization();

app.MapPost("/api/modelle/listen", async (ModelleAnfrage anfrage, HttpContext kontext, LokaleKi lokal) =>
{
    try
    {
        var anbieter = anfrage.Anbieter;
        var baseUrl = anfrage.BaseUrl;
        var apiKey = anfrage.ApiKey;

        // Beim eigenen Modell zählt nur, was der Server vorgibt: Ein Benutzer
        // könnte sonst über diesen Endpunkt eine beliebige Adresse im Heimnetz
        // abfragen lassen.
        if (LokaleKi.IstLokal(anbieter))
        {
            if (!lokal.DarfNutzen(kontext.User.Identity?.Name))
                return Results.BadRequest(new { fehler = "Das eigene Sprachmodell ist für dieses Konto nicht freigeschaltet." });
            baseUrl = lokal.BaseUrl;
            apiKey = lokal.ApiKey;
        }

        var modelle = await AiClient.ListeModelleAsync(anbieter, baseUrl, apiKey);
        return Results.Ok(modelle);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { fehler = ex.Message });
    }
}).RequireRateLimiting("api");

// Börsenspiel (Seite /boerse): JSON-Schnittstelle für wwwroot/boerse/spiel/app.js, nur für angemeldete Nutzer.
// POST nur mit Content-Type application/json (ReadFromJsonAsync), dadurch keine Formular-CSRF möglich.
{
    var boerse = app.MapGroup("/boerse/api").RequireAuthorization().RequireRateLimiting("boerse");
    static async Task<IResult> BoerseAusfuehren(HttpContext c, Func<string, Task<object?>> aktion)
    {
        // Jede schreibende Anfrage räumt den Fortschrittsstand hinterher weg – auch wenn sie mit
        // einem Fehler endet, sonst bliebe ein halb gefüllter Balken stehen. Beim Abfragen des
        // Standes selbst darf das natürlich nicht passieren, sonst löschte sich der Balken beim
        // Hinsehen; deshalb nur bei POST.
        var nutzer = c.User.Identity!.Name!;
        // Läuft schon eine lange Rechnung (BoerseLang), gehört der Stand ihr: Sonst löschte jeder Kauf im Spiel ihren Balken.
        var aufraeumen = HttpMethods.IsPost(c.Request.Method) && !Karteikarten_WebApp.Services.Boerse.BoersenFortschritt.Laeuft(nutzer);
        try
        {
            return Results.Json(await aktion(nutzer) ?? new { ok = true });
        }
        catch (Exception ex) when (ex is Karteikarten_WebApp.Services.Boerse.BoersenFehler or ArgumentException
            or Karteikarten_WebApp.Services.Boerse.KursdienstPause or InvalidOperationException)
        {
            return Results.Json(new { error = ex.Message }, statusCode: 400);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return Results.Json(new { error = "Kursdienst gerade nicht erreichbar" }, statusCode: 400);
        }
        finally
        {
            if (aufraeumen) Karteikarten_WebApp.Services.Boerse.BoersenFortschritt.Fertig(nutzer);
        }
    }
    /// <summary>
    /// Wie BoerseAusfuehren, aber für Anfragen, die MINUTEN rechnen dürfen.
    ///
    /// <para>Vor der Anwendung steht ein Cloudflare-Tunnel, und Cloudflare bricht jede Anfrage ab,
    /// die nach <b>100 Sekunden</b> noch keine Antwort begonnen hat (Fehler 524). Zurück kommt
    /// dann Cloudflares HTML-Fehlerseite. Die Oberfläche sah „kein JSON“ und meldete „Sitzung
    /// abgelaufen – bitte die Seite neu laden und anmelden“, obwohl die Anmeldung nie das Problem
    /// war: Der Server rechnete einfach noch. Genau das passierte beim Korb mit fünf Papieren,
    /// seit die Suchgitter am 25.12.2026 vielfach größer wurden.</para>
    ///
    /// <para>Die Lösung ist kein höheres Zeitlimit – das lässt sich bei Cloudflare nicht stellen –,
    /// sondern eine Antwort, die sofort <b>anfängt</b> und dann offen bleibt: Kopfzeilen raus,
    /// und solange gerechnet wird, alle paar Sekunden ein Leerzeichen. Eine begonnene Antwort
    /// läuft nicht in die 100 Sekunden. Führende Leerzeichen sind in JSON erlaubt, der Browser
    /// liest das Ergebnis also unverändert.</para>
    ///
    /// <para>Ein Preis dabei: Sobald das erste Byte draußen ist, lässt sich der Statuscode nicht
    /// mehr ändern. Fehler kommen hier deshalb mit 200 und einem <c>error</c>-Feld – die
    /// Oberfläche prüft seit derselben Auslieferung beides.</para>
    /// </summary>
    static async Task BoerseLang(HttpContext c, Func<string, Task<object?>> aktion)
    {
        var nutzer = c.User.Identity!.Name!;
        var r = c.Response;
        r.StatusCode = 200;
        r.ContentType = "application/json; charset=utf-8";
        r.Headers["Cache-Control"] = "no-store";
        // Falls je ein puffernder Vermittler davorkommt: nicht puffern, sonst nützt das Rieseln nichts.
        r.Headers["X-Accel-Buffering"] = "no";
        await r.Body.FlushAsync(c.RequestAborted);

        var arbeit = aktion(nutzer);
        try
        {
            while (true)
            {
                // Zehn Sekunden sind reichlich Abstand zu den 100 und erzeugen selbst bei einem
                // Fünf-Minuten-Lauf nur rund 30 Leerzeichen.
                var fertig = await Task.WhenAny(arbeit, Task.Delay(10_000, c.RequestAborted));
                if (fertig == arbeit) break;
                await r.WriteAsync(" ", c.RequestAborted);
                await r.Body.FlushAsync(c.RequestAborted);
            }
            var wert = await arbeit ?? new { ok = true };
            await System.Text.Json.JsonSerializer.SerializeAsync(r.Body, wert, wert.GetType(),
                cancellationToken: c.RequestAborted);
        }
        catch (Exception ex) when (ex is Karteikarten_WebApp.Services.Boerse.BoersenFehler or ArgumentException
            or Karteikarten_WebApp.Services.Boerse.KursdienstPause or InvalidOperationException)
        {
            await r.WriteAsJsonAsync(new { error = ex.Message }, c.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            await r.WriteAsJsonAsync(new { error = "Kursdienst gerade nicht erreichbar" }, c.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // Der Browser ist weg – es gibt niemanden mehr, dem man etwas schreiben könnte.
        }
        finally
        {
            Karteikarten_WebApp.Services.Boerse.BoersenFortschritt.Fertig(nutzer);
        }
    }

    static async Task<System.Text.Json.Nodes.JsonObject> BoerseDaten(HttpContext c) =>
        await c.Request.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>() ?? new();

    boerse.MapGet("/state", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.ZustandAsync(n)));
    boerse.MapGet("/quote", (string? s, HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel spiel) =>
        BoerseAusfuehren(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenKurse.KursAsync(
            Karteikarten_WebApp.Services.Boerse.BoersenKurse.SymbolPruefen(s), await spiel.BasisWaehrungAsync(n))));
    boerse.MapGet("/chart", (string? s, string? range, HttpContext c) =>
        BoerseAusfuehren(c, async _ => await Karteikarten_WebApp.Services.Boerse.BoersenKurse.ChartAsync(
            Karteikarten_WebApp.Services.Boerse.BoersenKurse.SymbolPruefen(s), range)));
    boerse.MapGet("/search", (string? q, HttpContext c) =>
        BoerseAusfuehren(c, async _ => await Karteikarten_WebApp.Services.Boerse.BoersenKurse.SucheAsync(q)));
    // Reiter Krypto / Stufe 1–3 / Tops & Flops: gemeinsame Marktübersicht (Services/Boerse/BoersenMarkt.cs)
    boerse.MapGet("/markt", (double? stand, HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarkt m) =>
        BoerseAusfuehren(c, _ => Task.FromResult<object?>(m.Markt(stand))));
    boerse.MapGet("/tops", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarkt m) =>
        BoerseAusfuehren(c, _ => Task.FromResult<object?>(m.TopsFlops())));
    boerse.MapGet("/krypto", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarkt m) =>
        BoerseAusfuehren(c, async _ => await m.KryptoAsync()));
    boerse.MapPost("/new", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.NeuesSpielAsync(n, await BoerseDaten(c)); return null; }));
    boerse.MapPost("/order", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.OrderAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/order/cancel", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            await s.StreichenAsync(n, d["id"]?.GetValue<string>());
            return null;
        }));
    boerse.MapPost("/order/modify", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.AendernAsync(n, await BoerseDaten(c)); return null; }));
    boerse.MapPost("/watchlist", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.WatchlistAsync(n, await BoerseDaten(c)); return null; }));
    boerse.MapPost("/settings", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.EinstellungenAsync(n, await BoerseDaten(c)); return null; }));
    boerse.MapPost("/cash", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.GeldAsync(n, await BoerseDaten(c)); return null; }));
    // Sparpläne
    boerse.MapPost("/sparplan", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.SparplanAsync(n, await BoerseDaten(c))));
    // Rückblick und Auto-Suche für Grenzen (Services/Boerse/BoersenSpielSparplan.cs)
    boerse.MapPost("/sparplan/test", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseLang(c, async n => await s.SparplanTestAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/sparplan/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.SparplanLoeschenAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>()); return null; }));
    boerse.MapPost("/sparplan/jetzt", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.SparplanJetztAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>()); return null; }));
    // KI-Agent (Services/Boerse/BoersenSpielAgent.cs): handelt nach Sätzen, die der Nutzer schreibt
    boerse.MapPost("/agent/saetze", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel _s) =>
        BoerseAusfuehren(c, async _ =>
            Karteikarten_WebApp.Services.Boerse.BoersenSpiel.SaetzePruefen(await BoerseDaten(c))));
    // Probelauf auf alten Kursen (Services/Boerse/BoersenSpielProbelauf.cs), ohne Blick in die Zukunft
    boerse.MapPost("/agent/probelauf", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.ProbelaufAsync(n, await BoerseDaten(c))));
    // Antrainieren: rechnet Vorschläge für die Felder des Agenten (Services/Boerse/BoersenSpielAntrainieren.cs)
    boerse.MapPost("/agent/antrainieren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.AntrainierenAsync(n, await BoerseDaten(c))));
    // Bestand nach Risiko: wie viel halten statt wann kaufen (Services/Boerse/BoersenSpielRisiko.cs)
    boerse.MapPost("/agent/risiko", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.RisikoAsync(n, await BoerseDaten(c))));
    // Mit „tief“ in der Anfrage rechnen alle Trainings als Tiefentraining (Services/Boerse/BoersenTief.cs)
    // Kauftraining: einfacher Modus, sucht die Einstellung selbst (Services/Boerse/BoersenSpielTraining.cs)
    // Kurs-Analyse: leitet aus dem Kursverlauf Startwerte ab (Services/Boerse/BoersenKursAnalyse.cs)
    boerse.MapPost("/agent/kursanalyse", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTief.Rechnen(s, n, "kursanalyse", await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/agent/training", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTief.Rechnen(s, n, "training", await BoerseDaten(c), c.RequestAborted)));
    // Automatik: alle Stellschrauben durchprobieren (Services/Boerse/BoersenSpielAutomatik.cs)
    // Wo ein laufendes Training gerade steht – für den Fortschrittsbalken
    // (Services/Boerse/BoersenFortschritt.cs). Nur lesen, kostet nichts.
    // Der Dienst steht nur in der Liste, damit die Zuordnung ein Delegate wird und nicht als
    // RequestDelegate gilt – sonst verwürfe ASP.NET den Rückgabewert (ASP0016).
    boerse.MapGet("/agent/fortschritt", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel _) =>
        BoerseAusfuehren(c, async n =>
        {
            await Task.CompletedTask;
            return (object?)new { stand = Karteikarten_WebApp.Services.Boerse.BoersenFortschritt.Lesen(
                c.Request.Query["tief"].ToString() is { Length: > 0 } lauf ? Karteikarten_WebApp.Services.Boerse.BoersenTief.Schluessel(n, lauf) : n) };
        }));
    // „Zum Ende kommen“: Suche abkürzen und auswerten, was da ist
    boerse.MapPost("/agent/beenden", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel _) =>
        BoerseAusfuehren(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTief.BeendenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/agent/automatik", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTief.Rechnen(s, n, "automatik", await BoerseDaten(c), c.RequestAborted)));
    // Mehrere Papiere auf einmal samt Umschichtung (Services/Boerse/BoersenSpielKorb.cs)
    boerse.MapPost("/agent/korbtraining", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTief.Rechnen(s, n, "korbtraining", await BoerseDaten(c), c.RequestAborted)));
    // Automatik für den Korb (Services/Boerse/BoersenSpielAutomatik.cs)
    boerse.MapPost("/agent/korbautomatik", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTief.Rechnen(s, n, "korbautomatik", await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/agent", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.AgentAsync(n, await BoerseDaten(c))));
    // Der Chat im Spiel: macht aus einem Satz eine Liste von Schritten, die erst die Seite nach einem Klick ausführt (Services/Boerse/BoersenAssistent.cs)
    boerse.MapPost("/assistent", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenAssistent a) =>
        BoerseAusfuehren(c, async n => await a.FragenAsync(n, await BoerseDaten(c), c.RequestAborted)));
    // Der Assistent je Konto: Einstellungen, Vorlieben und Gespräch (Services/Boerse/BoersenAssistentKonto.cs)
    boerse.MapGet("/assistent/konto", (HttpContext c) => BoerseAusfuehren(c, n => Task.FromResult<object?>(Karteikarten_WebApp.Services.Boerse.BoersenAssistentKonto.Stand(n))));
    boerse.MapPost("/assistent/konto", (HttpContext c) => BoerseAusfuehren(c, async n => Karteikarten_WebApp.Services.Boerse.BoersenAssistentKonto.Aendern(n, await BoerseDaten(c))));
    // Firmentexte: Profil, Lage und Zeitleiste je Wertpapier (Services/Boerse/BoersenFirma.cs).
    // Lesen darf jeder Spieler; auffrischen nur, wer für das eigene Sprachmodell freigeschaltet ist.
    boerse.MapGet("/firma", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenFirma f) =>
        BoerseAusfuehren(c, async n => await f.BogenAsync(c.Request.Query["s"].ToString(),
            c.Request.Query["w"].ToString(), n)));
    boerse.MapPost("/firma/auffrischen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenFirma f) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            return await f.AuffrischenAsync(d["symbol"]?.GetValue<string>() ?? "",
                d["aufwand"]?.GetValue<string>(), d["waehrung"]?.GetValue<string>() ?? "EUR",
                n, c.RequestAborted);
        }));
    // Fonds: das antrainierte Kaufverhalten aufheben (Services/Boerse/BoersenSpielFonds.cs)
    boerse.MapPost("/agent/fonds", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.FondsAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/agent/fonds/zusammen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.FondsZusammenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/agent/fonds/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            await s.FondsLoeschenAsync(n, d["id"]?.GetValue<string>());
            return new { ok = true };
        }));
    // ── Marathon: stundenlang Aktie um Aktie auf beiden CPUs (BoersenMarathon.cs) ──
    boerse.MapPost("/entwicklung", (HttpContext c) => BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenEntwicklung.RechnenAsync(await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/lage", (HttpContext c) => BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenLage.RechnenAsync(await BoerseDaten(c), c.RequestAborted)));
    // Alle Kurse eines Ergebnisses über die ganze Zeitspanne nur gehalten (BoersenTendenz.cs)
    boerse.MapPost("/tendenz", (HttpContext c, IConfiguration k) => BoerseLang(c, async n => await Karteikarten_WebApp.Services.Boerse.BoersenTendenz.RechnenAsync(await BoerseDaten(c),
        Path.Combine(k["Boerse:MarathonOrdner"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "marathon"), "kurse"), c.RequestAborted)));
    boerse.MapGet("/marathon/stand", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Stand(n, c.Request.Query["ordnung"], c.Request.Query["bereich"], long.TryParse(c.Request.Query["lauf"], out var b) ? b : 0))));
    boerse.MapGet("/marathon/alle", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Alle(n))));
    boerse.MapPost("/marathon/starten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, async n => m.Starten(n, await BoerseDaten(c))));
    boerse.MapPost("/marathon/pausieren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, async n => m.Pausieren(n, await BoerseDaten(c))));
    boerse.MapPost("/marathon/fortsetzen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, async n => m.Fortsetzen(n, await BoerseDaten(c))));
    boerse.MapPost("/marathon/stoppen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, async n => m.Stoppen(n, await BoerseDaten(c))));
    boerse.MapPost("/marathon/alsfonds", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseLang(c, async n => await m.AlsFondsAsync(n, await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/marathon/diagramm", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseLang(c, async n => await m.DiagrammAsync(n, await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/marathon/leeren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMarathon m) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Leeren(n))));
    // ── Massentest: Kauf- und Tiefentraining, verbessern, nach jedem Durchlauf prüfen (BoersenMassentest.cs) ──
    // ── Nachrichtenspeicher (BoersenNachrichten.cs) ──
    if (app.Configuration["Boerse:NachrichtenOrdner"] is { Length: > 0 } nachrichtenOrdner) Karteikarten_WebApp.Services.Boerse.BoersenNachrichten.Ordner = nachrichtenOrdner;
    boerse.MapGet("/nachrichten", (HttpContext c) => BoerseAusfuehren(c, n => Task.FromResult<object?>(Karteikarten_WebApp.Services.Boerse.BoersenNachrichten.Stand(n))));
    boerse.MapPost("/nachrichten/gelesen", (HttpContext c) => BoerseAusfuehren(c, async n => Karteikarten_WebApp.Services.Boerse.BoersenNachrichten.Lesen(n, await BoerseDaten(c))));
    boerse.MapPost("/nachrichten/leeren", (HttpContext c) => BoerseAusfuehren(c, async n => Karteikarten_WebApp.Services.Boerse.BoersenNachrichten.Leeren(n, await BoerseDaten(c))));
    // Reiter „Coin-Analyse“ (Services/Boerse/BoersenCoinAnalyse.cs)
    boerse.MapGet("/coinanalyse", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenCoinAnalyse p) => BoerseAusfuehren(c, n => Task.FromResult<object?>(p.Stand(n))));
    boerse.MapPost("/coinanalyse/starten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenCoinAnalyse p) => BoerseAusfuehren(c, async n => await p.StartenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/coinanalyse/abbrechen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenCoinAnalyse p) => BoerseAusfuehren(c, n => Task.FromResult<object?>(p.Abbrechen(n))));
    boerse.MapGet("/kaufsuche", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenKaufsuche p) => BoerseAusfuehren(c, n => Task.FromResult<object?>(p.Stand(n))));
    boerse.MapPost("/kaufsuche/pause", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenKaufsuche p) => BoerseAusfuehren(c, async n => p.Pausieren(n, await BoerseDaten(c))));
    boerse.MapPost("/kaufsuche/zuruecksetzen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenKaufsuche p) => BoerseAusfuehren(c, async n => p.Zuruecksetzen(n, await BoerseDaten(c))));
    // Ein gefundenes Paket als echter Agent (BoersenSpielPaket.cs)
    boerse.MapPost("/kaufsuche/agent", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, async n => await s.PaketAgentAsync(n, await BoerseDaten(c))));
    // Die gefundenen Satzpaare der verglichenen Aktien als Fonds, gleich mit je einem Agenten (BoersenSpielPaket.cs)
    boerse.MapPost("/kaufsuche/fonds", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, async n => await s.PaketFondsAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/kaufsuche/aktie", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenKaufsuche p) => BoerseAusfuehren(c, async n => p.Waehlen(n, await BoerseDaten(c))));
    boerse.MapGet("/massentest/stand", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Stand(n, long.TryParse(c.Request.Query["beginn"], out var b) ? b : 0))));
    boerse.MapGet("/massentest/laeufe", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Kurz(n))));
    boerse.MapPost("/massentest/starten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseAusfuehren(c, async n => m.Starten(n, await BoerseDaten(c))));
    boerse.MapPost("/massentest/anhalten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Anhalten(n))));
    boerse.MapPost("/massentest/weiter", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseAusfuehren(c, async n => m.Weiter(n, await BoerseDaten(c))));
    boerse.MapPost("/massentest/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseAusfuehren(c, async n => m.Loeschen(n, await BoerseDaten(c))));
    boerse.MapPost("/massentest/diagramm", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseLang(c, async n => await m.NachrechnenAsync(n, await BoerseDaten(c), false, c.RequestAborted)));
    boerse.MapPost("/massentest/alsfonds", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMassentest m) => BoerseLang(c, async n => await m.NachrechnenAsync(n, await BoerseDaten(c), true, c.RequestAborted)));
    // ── Live: Meister gegen Herausforderer, bis zum Abbrechen (BoersenMeister.cs) ──
    boerse.MapGet("/live/stand", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, n => Task.FromResult<object?>(m.Stand(n, c.Request.Query["liste"], c.Request.Query["ordnung"], c.Request.Query["wer"], c.Request.Query["positiv"] == "1", c.Request.Query["zeit"], c.Request.Query["alle"] == "1", c.Request.Query["einmal"] == "1", long.TryParse(c.Request.Query["lauf"], out var b) ? b : 0))));
    boerse.MapPost("/live/starten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, async n => m.Starten(n, await BoerseDaten(c))));
    boerse.MapPost("/live/alsfonds", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) =>
        BoerseLang(c, async n => await m.AlsFondsAsync(n, await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/live/pruefen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) =>
        BoerseLang(c, async n => await m.PruefenAsync(n, await BoerseDaten(c), c.RequestAborted)));
    boerse.MapPost("/live/stoppen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, async n => m.Stoppen(n, await BoerseDaten(c))));
    boerse.MapPost("/live/pausieren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, async n => m.Pausieren(n, await BoerseDaten(c))));
    boerse.MapPost("/live/fortsetzen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, async n => m.Fortsetzen(n, await BoerseDaten(c))));
    boerse.MapPost("/live/strang", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, async n => m.StrangAbbrechen(n, await BoerseDaten(c))));
    boerse.MapPost("/live/leeren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenMeister m) => BoerseAusfuehren(c, async n => m.Leeren(n, await BoerseDaten(c))));
    // ── Live KI Training auf der Grafikkarte, entweder das oder das Sprachmodell (KiTraining.cs) ──
    boerse.MapGet("/ki/stand", (HttpContext c, Karteikarten_WebApp.Services.Boerse.KiTraining k) => BoerseAusfuehren(c, n => Task.FromResult<object?>(c.Request.Query["art"] == "krypto" ? k.Stand(n, true) : k.Stand(n))));
    boerse.MapGet("/ki/prognosen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.KiTraining k, Karteikarten_WebApp.Services.Boerse.KiKrypto kk) => BoerseAusfuehren(c, _ => Task.FromResult(c.Request.Query["art"] == "krypto" ? kk.Prognosen() : k.Prognosen())));
    boerse.MapPost("/ki/starten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.KiTraining k, System.Text.Json.Nodes.JsonObject d) => BoerseAusfuehren(c, n => Task.FromResult<object?>(k.Schalten(n, true, d["art"]?.ToString()))));
    boerse.MapPost("/ki/pausieren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.KiTraining k) => BoerseAusfuehren(c, n => Task.FromResult<object?>(k.Schalten(n, false))));
    boerse.MapPost("/ki/marathon", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, async n => await s.KiMarathonAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/ki/marathon/diagramm", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, async n => await s.KiMarathonBildAsync(n, await BoerseDaten(c))));
    // ── Massenabfertigung: ein ganzer Index durch die Automatik (BoersenSpielReihe.cs) ──
    // Starten kehrt sofort zurück, gerechnet wird im Hintergrund; die Oberfläche holt den Stand.
    boerse.MapGet("/agent/reihe/indizes", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(s.ReihenIndizes(n))));
    // Krypto-Päckchen und selbst zusammengestellte Indizes (BoersenIndizes.cs)
    boerse.MapGet("/indizes/eigene", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, n => Task.FromResult<object?>(s.EigeneIndizes(n))));
    boerse.MapPost("/indizes/speichern", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, async n => s.IndexSpeichern(n, await BoerseDaten(c))));
    boerse.MapPost("/indizes/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) => BoerseAusfuehren(c, async n => s.IndexLoeschen(n, await BoerseDaten(c))));
    boerse.MapPost("/agent/reihe/starten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => s.ReiheStarten(n, await BoerseDaten(c))));
    boerse.MapGet("/agent/reihe/stand", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(s.ReiheStand(n))));
    boerse.MapPost("/agent/reihe/stoppen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(s.ReiheStoppen(n))));
    boerse.MapPost("/agent/reihe/leeren", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, n => Task.FromResult<object?>(s.ReiheLeeren(n))));
    // Der gemeinsame Lerner als Fonds und sein Mitlauf auf neuen Kursen (BoersenSpielMitlauf.cs)
    boerse.MapPost("/agent/reihe/alsfonds", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.GemeinsamSpeichernAsync(n)));
    boerse.MapPost("/agent/fonds/mitlauf", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.MitlaufStartenAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>())));
    boerse.MapGet("/agent/fonds/mitlauf", (HttpContext c, string? id, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, _ => Task.FromResult<object?>(s.MitlaufStandLesen(id))));
    // Einen Fonds nachträglich ändern (Services/Boerse/BoersenSpielFonds.cs)
    boerse.MapPost("/agent/fonds/bearbeiten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.FondsBearbeitenAsync(n, await BoerseDaten(c))));
    // Wie ein Fonds handelt: Lerner oder eigene Sätze je Wertpapier (Services/Boerse/BoersenSpielFondsHandeln.cs)
    boerse.MapGet("/agent/fonds/handeln", (HttpContext c, string? id, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.FondsHandelnStandAsync(n, id)));
    boerse.MapPost("/agent/fonds/handeln", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.FondsHandelnAsync(n, await BoerseDaten(c))));
    // Einen Fonds kaufen: je Wertpapier einen Agenten mit der antrainierten Einstellung
    boerse.MapPost("/agent/fonds/kaufen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.FondsKaufenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/agent/fonds/stoppen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            return await s.FondsStoppenAsync(n, d["id"]?.GetValue<string>());
        }));
    boerse.MapPost("/agent/fonds/angelegt", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            return await s.FondsAngelegtAsync(n, d["id"]?.GetValue<string>());
        }));
    // Vorlagen: Einstellungen unter einem Namen aufheben (Services/Boerse/BoersenSpielVorlagen.cs)
    boerse.MapPost("/agent/vorlage", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.VorlageAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/agent/vorlage/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.VorlageLoeschenAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>()); return null; }));
    boerse.MapPost("/agent/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => { await s.AgentLoeschenAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>()); return null; }));
    boerse.MapPost("/agent/pegeln", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n => await s.AgentPegelnAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>())));
    boerse.MapPost("/agent/vorschlag", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenSpiel s) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            return await s.AgentVorschlagAsync(n, d["id"]?.GetValue<string>(), d["vorschlag"]?.GetValue<string>(),
                d["ok"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) && b);
        }));
    // Rangliste und Gruppen (Services/Boerse/BoersenGemeinschaft.cs)
    boerse.MapGet("/rangliste", (string? zeitraum, HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.RanglisteAsync(n, zeitraum)));
    boerse.MapGet("/gruppen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.GruppenAsync(n)));
    boerse.MapPost("/gruppe/neu", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.GruendenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/gruppe/beitreten", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.BeitretenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/gruppe/verlassen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.VerlassenAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>())));
    boerse.MapPost("/gruppe/einstellungen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.EinstellungenAsync(n, await BoerseDaten(c))));
    boerse.MapPost("/gruppe/code", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.NeuerCodeAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>())));
    boerse.MapPost("/gruppe/entfernen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n =>
        {
            var d = await BoerseDaten(c);
            return await g.MitgliedEntfernenAsync(n, d["id"]?.GetValue<string>(), d["mitglied"]?.GetValue<string>());
        }));
    boerse.MapPost("/gruppe/loeschen", (HttpContext c, Karteikarten_WebApp.Services.Boerse.BoersenGemeinschaft g) =>
        BoerseAusfuehren(c, async n => await g.LoeschenAsync(n, (await BoerseDaten(c))["id"]?.GetValue<string>())));
}

// KI-Karteikarten: Stand eines Hintergrund-Auftrags und die bisher fertigen Karten (ab Position „ab“).
// Eigene leichte Adresse ohne Seiten-Anfragegrenze, weil die Seite alle paar Sekunden nachfragt.
app.MapGet("/kartenki/stand", (string? auftrag, int? ab, HttpContext c, KartenKiAuftraege auftraege) =>
{
    var a = auftraege.Holen(auftrag, c.User.Identity?.Name ?? "");
    if (a is null)
        return Results.Json(new { stand = "unbekannt", anzahl = 0, karten = Array.Empty<object>() });
    var text = a.Antwort;
    var laeuft = a.Status == KartenKiAuftraege.Stand.Laeuft;
    // Während des Schreibens ist die letzte Zeile meist noch unvollständig.
    if (laeuft)
    {
        var ende = text.LastIndexOf('\n');
        text = ende < 0 ? "" : text[..ende];
    }
    var karten = KartenKi.PaareLesen(text);
    var start = Math.Clamp(ab ?? 0, 0, karten.Count);
    return Results.Json(new
    {
        stand = a.Status.ToString().ToLowerInvariant(),
        schritt = a.Schritt,
        anzahl = karten.Count,
        karten = karten.Skip(start).Select(k => new { v = k.Vorderseite, r = k.Rueckseite })
    });
}).RequireAuthorization();

// Der Stand der Grafikkarte für das Band auf den KI-Reitern (wwwroot/js/grafikkarte.js).
// Ohne Anmeldung nicht interessant und ohne Kontobezug – reine Auslastungsanzeige.
app.MapGet("/grafikkarte/stand", (Grafikkarte karte) => Results.Json(karte.Jetzt()))
    .RequireAuthorization();

// Vorlesen mit der Servicestimme (wwwroot/js/vorlesen.js). Der Browser schickt den Text der
// Karte und deren Sprache und bekommt eine WAV-Datei zurück.
//
// Nur mit Anmeldung, und nur als JSON: ein Formular einer fremden Seite käme hier nicht durch
// (gleiche Überlegung wie beim Börsenspiel weiter oben). 503 heißt „auf diesem Server nicht
// eingerichtet“ – dann liest der Browser wieder mit seiner eigenen Stimme vor, statt eine
// Fehlermeldung zu zeigen.
app.MapPost("/vorlesen/ton", async Task<IResult> (
        VorleseAnfrage anfrage,
        Karteikarten_WebApp.Services.Sprachausgabe.Sprachausgabe sprachausgabe,
        HttpContext kontext,
        CancellationToken abbruch) =>
    {
        Karteikarten_WebApp.Services.Sprachausgabe.Sprachausgabe.Ergebnis? ergebnis;
        try
        {
            ergebnis = await sprachausgabe.SprechenAsync(anfrage.Text, anfrage.Sprache, abbruch);
        }
        catch (OperationCanceledException)
        {
            // Der Besucher hat weitergeklickt oder es hat zu lange gedauert.
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (ergebnis is null)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        // Privat: die Tondatei gehört zum Text einer Karte und darf nicht in einem
        // gemeinsamen Zwischenspeicher (Cloudflare) landen.
        kontext.Response.Headers.CacheControl = "private, max-age=3600";
        return TypedResults.PhysicalFile(ergebnis.Datei, "audio/wav");
    })
    .RequireAuthorization()
    .RequireRateLimiting("vorlesen");

// Rechtschreib- und Grammatikprüfung (wwwroot/js/sprachpruefung.js). Der Browser schickt den
// Text eines Feldes und dessen Sprache, zurück kommen die Fundstellen mit Vorschlägen.
// 503 heißt „Dienst läuft gerade nicht“ – die Seite sagt das und lässt den Text in Ruhe.
app.MapPost("/sprachpruefung/pruefen", async Task<IResult> (
        PruefAnfrage anfrage,
        Karteikarten_WebApp.Services.Sprachpruefung.Sprachpruefung pruefung,
        CancellationToken abbruch) =>
    {
        Karteikarten_WebApp.Services.Sprachpruefung.Sprachpruefung.Ergebnis? ergebnis;
        try
        {
            ergebnis = await pruefung.PruefenAsync(anfrage.Text, anfrage.Sprache, abbruch);
        }
        catch (OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        return ergebnis is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Json(new { sprache = ergebnis.Sprache, funde = ergebnis.Funde });
    })
    .RequireAuthorization()
    .RequireRateLimiting("sprachpruefung");

// Einen einzelnen Text übersetzen (wwwroot/js/uebersetzen.js, Knöpfe bei den Kartenfeldern).
// Ganze Stapel laufen nicht hierüber, sondern über die Seite /stapel/uebersetzen.
app.MapPost("/uebersetzer/text", async Task<IResult> (
        UebersetzungsAnfrage anfrage,
        Karteikarten_WebApp.Services.Uebersetzer.Uebersetzer uebersetzer,
        CancellationToken abbruch) =>
    {
        if (!uebersetzer.Verfuegbar)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (!uebersetzer.Moeglich(anfrage.Von, anfrage.Nach))
            return Results.BadRequest(new { fehler = "Diese Sprachrichtung gibt es hier nicht." });

        string[]? ergebnis;
        try
        {
            ergebnis = await uebersetzer.UebersetzenAsync([anfrage.Text], anfrage.Von ?? "", anfrage.Nach ?? "", abbruch);
        }
        catch (OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        return ergebnis is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Json(new
            {
                text = ergebnis[0],
                ueberEnglisch = uebersetzer.UeberEnglisch(anfrage.Von, anfrage.Nach)
            });
    })
    .RequireAuthorization()
    .RequireRateLimiting("uebersetzer");

// Einen Text in einfache Sprache umschreiben (wwwroot/js/vereinfachen.js).
app.MapPost("/vereinfachen/text", async Task<IResult> (
        VereinfachungsAnfrage anfrage,
        Karteikarten_WebApp.Services.Vereinfachung.Vereinfachung vereinfachung,
        HttpContext kontext,
        CancellationToken abbruch) =>
    {
        if (!vereinfachung.DarfNutzen(kontext.User.Identity?.Name))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (string.IsNullOrWhiteSpace(anfrage.Text))
            return Results.BadRequest(new { fehler = "Kein Text zum Umschreiben." });
        if (anfrage.Text.Length > vereinfachung.HoechstZeichen)
            return Results.BadRequest(new
            {
                fehler = $"Der Text ist zu lang (höchstens {vereinfachung.HoechstZeichen} Zeichen auf einmal)."
            });

        string? ergebnis;
        try
        {
            ergebnis = await vereinfachung.UmschreibenAsync(anfrage.Text, kontext.User.Identity?.Name, abbruch);
        }
        catch (OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        return ergebnis is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Json(new { text = ergebnis });
    })
    .RequireAuthorization()
    .RequireRateLimiting("vereinfachen");

app.MapGet("/robots.txt", (HttpContext c) => Results.Text(
    "User-agent: *\nAllow: /\nDisallow: /konto/\nDisallow: /apichat/\nDisallow: /notizen/\nDisallow: /spiele/schafkopf/\n" +
    "Allow: /notizen/oeffentlich\nAllow: /notizen/geteilt/\n" +
    $"Sitemap: {c.Request.Scheme}://{c.Request.Host}/sitemap.xml\n", "text/plain")).AllowAnonymous();

// Sitemap wird bei jeder Anfrage aus dem aktuellen Bestand gebaut (Werkzeuge, öffentliche Stapel und Notizen).
// Wetterdaten für die Seiten „Wetter“ und „Heute“. Ohne Anmeldung, der Ort kommt als Koordinatenpaar.
app.MapGet("/wetter/daten", async (double? breite, double? laenge, HttpContext c, CancellationToken ct) =>
{
    if (breite is not { } b || laenge is not { } l || double.IsNaN(b) || double.IsNaN(l)
        || b < -90 || b > 90 || l < -180 || l > 180)
        return Results.BadRequest(new { fehler = "Breite muss zwischen -90 und 90, Länge zwischen -180 und 180 liegen." });

    var bericht = await Karteikarten_WebApp.Services.Wetter.HolenAsync(b, l, ct);
    // Der Dienst speichert 10 Minuten zwischen; Browser und Cloudflare dürfen kürzer mitspeichern.
    c.Response.Headers.CacheControl = "public, max-age=120";
    return Results.Content(Karteikarten_WebApp.Services.Wetter.AlsJson(bericht), "application/json; charset=utf-8");
}).AllowAnonymous().RequireRateLimiting("wetter");

app.MapGet("/sitemap.xml", async (HttpContext c, AppDbContext db) =>
{
    var basis = $"{c.Request.Scheme}://{c.Request.Host}";
    var seiten = new List<(string Pfad, DateTime? Geaendert)>
    {
        ("/", null), ("/demo", null), ("/info", null),
        ("/werkzeuge", null), ("/notizen/oeffentlich", null), ("/wetter", null), ("/nachrichten", null), ("/himmel", null), ("/spiele", null), ("/spiele/uno", null), ("/spiele/schnapsen", null),
        ("/privacy", null), ("/impressum", null), ("/nutzungsbedingungen", null)
    };
    seiten.AddRange(Karteikarten_WebApp.Pages.Werkzeuge.IndexModel.Alle.Select(w => ("/werkzeuge/" + w.Slug, (DateTime?)null)));

    var stapel = await db.Stapel.AsNoTracking()
        .Where(x => x.Oeffentlich && x.Karten.Count >= Karteikarten_WebApp.Models.Stapel.MindestKartenZumVeroeffentlichen)
        .Select(x => x.Id).ToListAsync();
    seiten.AddRange(stapel.Select(i => ("/lernen/oeffentlich/" + i, (DateTime?)null)));

    var notizen = await db.Notizen.AsNoTracking()
        .Where(n => n.Freigabe == Karteikarten_WebApp.Models.Notiz.Oeffentlich && !n.Archiviert && n.FreigabeToken != ""
            && n.GastBesitzHash == "" && (n.FreigabeBis == null || n.FreigabeBis > DateTime.UtcNow))
        .OrderByDescending(n => n.Geaendert).Take(5000)
        .Select(n => new { n.FreigabeToken, n.Geaendert }).ToListAsync();
    seiten.AddRange(notizen.Select(n => ("/notizen/geteilt/" + n.FreigabeToken, (DateTime?)n.Geaendert)));

    var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">"
        + string.Concat(seiten.Select(u => $"<url><loc>{System.Security.SecurityElement.Escape(basis + u.Pfad)}</loc>"
            + (u.Geaendert is { } d ? $"<lastmod>{d:yyyy-MM-dd}</lastmod>" : "") + "</url>"))
        + "</urlset>";
    return Results.Content(xml, "application/xml");
}).AllowAnonymous();

app.MapRazorPages();
if (libreChat.Aktiv)
{
    LibreChatIdentitaet.Endpunkte(app);
    LibreChatModell.Endpunkte(app);
    PcBruecke.Endpunkte(app);
    app.MapReverseProxy().AllowAnonymous();
}
app.MapUmamiErfassung();
// OpenTTD wurde entfernt: alte Links und Einladungen landen auf der Spieleübersicht.
app.Map("/spiele/openttd/{**rest}", (HttpContext k) => Results.Redirect("/spiele", permanent: true)).AllowAnonymous();
app.MapHub<global::Schafkopf.Hubs.SchafkopfHub>("/spiele/schafkopf/hub").AllowAnonymous().RequireRateLimiting("spiel");
app.MapHub<Karteikarten_WebApp.Spiele.Uno.UnoHub>("/spiele/uno/hub").AllowAnonymous().RequireRateLimiting("spiel");
app.MapHub<Karteikarten_WebApp.Spiele.Schnapsen.SchnapsenHub>("/spiele/schnapsen/hub").AllowAnonymous().RequireRateLimiting("spiel");

app.Run();

/// <summary>Anfragekörper für den Endpunkt /api/modelle/listen (Schlüssel als POST-Body, nicht in der URL).</summary>
public record ModelleAnfrage(string Anbieter, string BaseUrl, string ApiKey);

/// <summary>Anfragekörper für den Endpunkt /vorlesen/ton: Text der Karte und ihre Sprache (de, en, es, fr, auto).</summary>
public record VorleseAnfrage(string? Text, string? Sprache);

/// <summary>Anfragekörper für den Endpunkt /sprachpruefung/pruefen: Text eines Feldes und dessen Sprache.</summary>
public record PruefAnfrage(string? Text, string? Sprache);

/// <summary>Anfragekörper für den Endpunkt /uebersetzer/text: ein Text und die beiden Sprachen.</summary>
public record UebersetzungsAnfrage(string? Text, string? Von, string? Nach);

/// <summary>Anfrage an /vereinfachen/text.</summary>
public record VereinfachungsAnfrage(string? Text);
