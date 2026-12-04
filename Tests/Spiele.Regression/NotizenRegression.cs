using System.Security.Claims;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Pages.Notizen;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

internal static class NotizenRegression
{
    public static void Ausfuehren() => PruefenAsync().GetAwaiter().GetResult();

    private static void Pruefe(bool bedingung, string text)
    {
        if (!bedingung) throw new InvalidOperationException(text);
    }

    private static DefaultHttpContext Kontext(string? cookie = null, string? konto = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        if (cookie != null) context.Request.Headers.Cookie = $"{NotizZugriff.CookieName}={cookie}";
        if (konto != null)
            context.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, konto) }, "test"));
        return context;
    }

    private static T Seite<T>(T model, HttpContext context) where T : PageModel
    {
        model.PageContext = new PageContext
        {
            HttpContext = context,
            ViewData = new ViewDataDictionary(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(),
                new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary())
        };
        model.TempData = new TempDataDictionary(context, new LeereTempData());
        return model;
    }

    private static async Task PruefenAsync()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        using var env = new TestUmgebung();
        var a = Kontext(new string('a', 64));
        var b = Kontext(new string('b', 64));
        var anonym = Kontext();
        var konto = Kontext(konto: "privatkonto");
        var gast = new Notiz { Titel = "Gast A", Inhalt = "<b>Inhalt</b>" };
        NotizZugriff.BesitzerSetzen(gast, a);
        var fremd = new Notiz { Titel = "Gast B" };
        NotizZugriff.BesitzerSetzen(fremd, b);
        var privat = new Notiz { Titel = "Private Kontonotiz", UserId = "privatkonto" };
        db.Notizen.AddRange(gast, fremd, privat, new Notiz { Titel = "Alte leere UserId", UserId = "" });
        await db.SaveChangesAsync();

        Pruefe(!a.User.Identity!.IsAuthenticated && gast.UserId == "" && gast.GastBesitzHash.Length == 64,
            "Gast darf niemals als Konto erscheinen.");
        Pruefe(await NotizZugriff.Eigene(db, a).CountAsync() == 1, "Gast A sieht fremde Notizen.");
        Pruefe(await NotizZugriff.Eigene(db, anonym).CountAsync() == 0, "Ohne Capability werden Notizen offengelegt.");
        Pruefe(await NotizZugriff.Eigene(db, konto).CountAsync() == 1, "Kontobesitz wurde verändert.");
        var hashAlsCookie = Kontext(gast.GastBesitzHash);
        Pruefe(await NotizZugriff.Eigene(db, hashAlsCookie).CountAsync() == 0, "Hash darf nicht als Capability funktionieren.");
        var neu = Kontext();
        var neuHash = NotizZugriff.GastHash(neu, anlegen: true);
        var setCookie = neu.Response.Headers.SetCookie.ToString();
        Pruefe(neuHash.Length == 64 && setCookie.Contains("httponly", StringComparison.OrdinalIgnoreCase)
            && setCookie.Contains("secure", StringComparison.OrdinalIgnoreCase) && setCookie.Contains("samesite=lax"),
            "Sicherheitsattribute des Gast-Cookies fehlen.");
        Pruefe(NotizZugriff.GastHash(neu, anlegen: true) == neuHash, "Mehrfache Anlage in einer Anfrage ändert Capability.");
        Console.WriteLine("OK: Gast-Capabilities, Cookieattribute und Kontoisolation.");

        var editor = Seite(new BearbeitenModel(db, env), b);
        Pruefe(await editor.OnGetAsync(gast.Id) is NotFoundResult, "Fremder Editor-GET wurde zugelassen.");
        Pruefe(await editor.OnGetPdfAsync(privat.Id, false) is NotFoundResult, "Privater PDF-Zugriff wurde zugelassen.");
        Pruefe(await editor.OnGetExportierenAsync(gast.Id, "html") is NotFoundResult, "Fremder Export wurde zugelassen.");
        editor.Notiz = new Notiz { Id = gast.Id, Titel = "Angriff" };
        Pruefe(await editor.OnPostAutospeichernAsync() is NotFoundResult, "Fremdes Autospeichern wurde zugelassen.");
        Pruefe(await editor.OnPostPdfEntfernenAsync(gast.Id) is NotFoundResult, "Fremde PDF wurde verändert.");
        Pruefe(await editor.OnPostPdfHochladenAsync(gast.Id, null) is ForbidResult, "Gast-PDF-Upload wurde zugelassen.");
        Pruefe(await Seite(new LoeschenModel(db, env), b).OnPostAsync(gast.Id) is NotFoundResult,
            "Gast B darf Gast A nicht löschen.");
        Pruefe(await Seite(new TeilenModel(db), b).OnGetAsync(gast.Id) is NotFoundResult,
            "Fremde Freigabeverwaltung wurde zugelassen.");
        var index = Seite(new IndexModel(db, env), a);
        await index.OnGetAsync();
        Pruefe(index.Notizen.Count == 1 && index.Notizen[0].Id == gast.Id, "Gastliste ist nicht isoliert.");
        await Seite(new IndexModel(db, env), b).OnPostArchivierenAsync(gast.Id);
        Pruefe(!gast.Archiviert, "Fremdes Archivieren wurde zugelassen.");
        Console.WriteLine("OK: Besitzerprüfung für Editor, PDF, Export, Autospeichern, Löschen, Liste und Freigabe.");

        foreach (var tage in new[] { -1, 0, 91, int.MaxValue })
        {
            var teilen = Seite(new TeilenModel(db) { AblaufTage = tage, Freigabe = Notiz.NurLink, Beschreibung = "Testbeschreibung" }, a);
            // Bei direkten Handleraufrufen findet keine MVC-Modellvalidierung statt.
            ValidatorPruefen(teilen);
            await teilen.OnPostSpeichernAsync(gast.Id);
            Pruefe(!teilen.ModelState.IsValid && gast.Freigabe == Notiz.Privat, "Ungültige Ablaufzeit gespeichert.");
        }
        var oeffentlich = Seite(new TeilenModel(db) { Freigabe = Notiz.Oeffentlich, Beschreibung = "Testbeschreibung" }, a);
        await oeffentlich.OnPostSpeichernAsync(gast.Id);
        Pruefe(!oeffentlich.ModelState.IsValid && gast.Freigabe == Notiz.Privat, "Gast konnte öffentlich freigeben.");
        var vorFreigabe = DateTime.UtcNow;
        var freigabe = Seite(new TeilenModel(db) { Freigabe = Notiz.NurLink, Beschreibung = "Testbeschreibung", AblaufTage = 90 }, a);
        await freigabe.OnPostSpeichernAsync(gast.Id);
        Pruefe(gast.FreigabeToken.Length == 64 && gast.FreigabeBis > vorFreigabe.AddDays(89)
            && gast.FreigabeBis <= DateTime.UtcNow.AddDays(90), "90-Tage-Freigabe fehlerhaft.");
        var alterToken = gast.FreigabeToken;
        await freigabe.OnPostNeuerLinkAsync(gast.Id);
        Pruefe(gast.FreigabeToken != alterToken, "Tokenrotation wirkungslos.");
        var geteilt = Seite(new GeteiltModel(db, env), anonym);
        Pruefe(await geteilt.OnGetAsync(alterToken) is NotFoundResult, "Alter Link bleibt gültig.");
        gast.Inhalt = "<p onclick=\"alert(1)\">Test<script>alert(1)</script><a href=\"javascript:alert(1)\">Link</a></p>";
        await db.SaveChangesAsync();
        Pruefe(await geteilt.OnGetAsync(gast.FreigabeToken) is PageResult, "Aktiver Link funktioniert nicht.");
        Pruefe(!geteilt.InhaltSicher.Contains("onclick") && !geteilt.InhaltSicher.Contains("<script")
            && !geteilt.InhaltSicher.Contains("javascript:"), "Geteiltes HTML ist nicht bereinigt.");
        Pruefe(!geteilt.IstBesitzer, "Lesetoken erteilt Besitzrechte.");
        Pruefe(await geteilt.OnPostKopierenAsync(gast.FreigabeToken) is RedirectToPageResult, "Gastkopie erfordert kein Konto.");
        gast.PdfDatei = new string('a', 32) + ".pdf";
        var pdfPfad = Path.Combine(env.ContentRootPath, "Data", "NotizPdf", gast.PdfDatei);
        Directory.CreateDirectory(Path.GetDirectoryName(pdfPfad)!);
        await File.WriteAllTextAsync(pdfPfad, "%PDF-1.4\n%%EOF");
        await db.SaveChangesAsync();
        Pruefe(await geteilt.OnGetPdfAsync(gast.FreigabeToken, false) is PhysicalFileResult,
            "Aktive PDF-Freigabe funktioniert nicht.");
        gast.FreigabeBis = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Pruefe(await geteilt.OnGetAsync(gast.FreigabeToken) is NotFoundResult, "Abgelaufene Freigabe lesbar.");
        Pruefe(await geteilt.OnGetPdfAsync(gast.FreigabeToken, false) is NotFoundResult, "PDF umgeht Freigabeablauf.");
        Pruefe(await Seite(new BearbeitenModel(db, env), a).OnGetAsync(gast.Id) is PageResult,
            "Freigabeablauf sperrt fälschlich den Besitzer.");
        gast.Freigabe = Notiz.Oeffentlich; // Auch inkonsistente Daten dürfen Gäste nicht öffentlich listen.
        gast.FreigabeBis = DateTime.UtcNow.AddDays(1);
        await db.SaveChangesAsync();
        var liste = Seite(new OeffentlichModel(db), anonym);
        await liste.OnGetAsync();
        Pruefe(liste.NotizAnzahl == 0, "Gastnotiz erscheint in öffentlicher Liste.");
        Pruefe(await geteilt.OnGetAsync(gast.FreigabeToken) is NotFoundResult, "Inkonsistente öffentliche Gastfreigabe abrufbar.");
        Console.WriteLine("OK: Ablauf 1–90 Tage, Rotation, Sanitizing, PDF-Ablauf und keine öffentliche Gastliste.");

        var publik = new Notiz
        {
            Titel = "Gemeinsamer Suchbegriff Notiz", UserId = "anderes-konto",
            Freigabe = Notiz.Oeffentlich, FreigabeToken = new string('c', 64),
            FreigabeBis = DateTime.UtcNow.AddDays(1)
        };
        var eigenerStapel = new Stapel { Name = "Privater eigener Stapel", UserId = "privatkonto" };
        var oeffentlicherStapel = new Stapel
        {
            Name = "Gemeinsamer Suchbegriff Stapel", UserId = "anderes-konto", Oeffentlich = true,
            Karten = Enumerable.Range(0, Stapel.MindestKartenZumVeroeffentlichen)
                .Select(i => new Karte { Vorderseite = $"Öffentliche Frage {i}", Rueckseite = $"Antwort {i}" }).ToList()
        };
        db.Notizen.Add(publik);
        db.Stapel.AddRange(eigenerStapel, oeffentlicherStapel);
        await db.SaveChangesAsync();

        var kartenSeite = Seite(new Karteikarten_WebApp.Pages.IndexModel(db) { Q = "Privater eigener" }, konto);
        Pruefe(await kartenSeite.OnGetAsync() is PageResult, "Die angemeldete Startseite leitet noch zum separaten Anlegen um.");
        Pruefe(kartenSeite.Stapel.Count == 1 && kartenSeite.Stapel[0].Id == eigenerStapel.Id,
            "Die eigene Stapelsuche verliert die Besitzgrenze.");
        // Öffentliche Karteikarten haben einen eigenen Reiter; alte Suchlinks der Startseite führen dorthin.
        Pruefe(await Seite(new Karteikarten_WebApp.Pages.IndexModel(db) { OeffentlichQ = "Gemeinsamer Suchbegriff" }, konto)
                .OnGetAsync() is RedirectToPageResult { PageName: "/Karten/Oeffentlich" },
            "Alte öffentliche Suche der Startseite leitet nicht zum eigenen Reiter.");
        var oeffentlichSeite = Seite(new Karteikarten_WebApp.Pages.Karten.OeffentlichModel(db) { Q = "Gemeinsamer Suchbegriff" }, konto);
        await oeffentlichSeite.OnGetAsync();
        Pruefe(oeffentlichSeite.Liste.StapelAnzahl == 1 && oeffentlichSeite.Liste.NotizAnzahl == 0,
            "Der Reiter „Öffentliche Karteikarten“ muss öffentliche Karten, aber keine öffentlichen Notizen laden.");
        Pruefe(kartenSeite.NeuerStapel.User == konto.User, "Das eingebettete Stapelformular verliert den Benutzerkontext.");

        var notizSeite = Seite(new IndexModel(db, env)
        {
            OeffentlichQ = "Gemeinsamer Suchbegriff", Q = "Private Kontonotiz"
        }, konto);
        await notizSeite.OnGetAsync();
        Pruefe(notizSeite.Notizen.Count == 1 && notizSeite.Notizen[0].Id == privat.Id,
            "Öffentliche und eigene Notizensuche sind nicht unabhängig.");
        Pruefe(notizSeite.Oeffentlich.NotizAnzahl == 1 && notizSeite.Oeffentlich.StapelAnzahl == 0,
            "Der Notizreiter muss öffentliche Notizen, aber keine öffentlichen Karten laden.");
        Pruefe(notizSeite.NeuerEditor.Eingebettet && notizSeite.NeuerEditor.User == konto.User,
            "Der eingebettete Notizeditor verliert seinen Modus oder Benutzerkontext.");
        Console.WriteLine("OK: Zusammengefasste Startseiten, getrennte öffentliche Suchbereiche und unveränderte eigene Besitzfilter.");

        // Alte Datenbank ohne Gastspalten: additive Initialisierung muss alte Zeilen bewahren und wiederholbar sein.
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE SchemaProbe (Id INTEGER PRIMARY KEY, Titel TEXT); INSERT INTO SchemaProbe VALUES (1, 'behalten');");
        Pruefe(DatenbankSchema.SpalteErgaenzen(db, "SchemaProbe", "GastBesitzHash", "TEXT NOT NULL DEFAULT ''"), "Gastspalte nicht ergänzt.");
        Pruefe(DatenbankSchema.SpalteErgaenzen(db, "SchemaProbe", "FreigabeBis", "TEXT NULL"), "Ablaufspalte nicht ergänzt.");
        Pruefe(!DatenbankSchema.SpalteErgaenzen(db, "SchemaProbe", "FreigabeBis", "TEXT NULL"), "Schemaergänzung nicht idempotent.");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Titel FROM SchemaProbe WHERE Id=1 AND GastBesitzHash='' AND FreigabeBis IS NULL";
        Pruefe((string?)await command.ExecuteScalarAsync() == "behalten", "Bestandsdaten gingen verloren.");
        Console.WriteLine("OK: Additive SQLite-Schemaergänzung erhält Bestandsdaten.");
    }

    private static void ValidatorPruefen(TeilenModel model)
    {
        var ergebnisse = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(model,
            new System.ComponentModel.DataAnnotations.ValidationContext(model), ergebnisse, true);
        foreach (var fehler in ergebnisse)
            model.ModelState.AddModelError(nameof(TeilenModel.AblaufTage), fehler.ErrorMessage!);
    }

    private sealed class LeereTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestUmgebung : IWebHostEnvironment, IDisposable
    {
        public string ApplicationName { get; set; } = "NotizenRegression";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "notizen-regression-" + Guid.NewGuid().ToString("N"));
        public string WebRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public void Dispose()
        {
            if (Directory.Exists(ContentRootPath)) Directory.Delete(ContentRootPath, recursive: true);
        }
    }
}
