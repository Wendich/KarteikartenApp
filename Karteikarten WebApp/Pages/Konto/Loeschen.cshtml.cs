using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Konto;

/// <summary>Konto samt allen eigenen Daten endgültig löschen (nach Passwortabfrage).</summary>
public class LoeschenModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;
    private readonly Services.Boerse.BoersenSpiel _boerse;
    private readonly Services.Boerse.BoersenGemeinschaft _boersenGruppen;

    public LoeschenModel(AppDbContext db, IWebHostEnvironment umgebung, Services.Boerse.BoersenSpiel boerse, Services.Boerse.BoersenGemeinschaft boersenGruppen)
    {
        _db = db;
        _umgebung = umgebung;
        _boerse = boerse;
        _boersenGruppen = boersenGruppen;
    }

    [BindProperty]
    public string Passwort { get; set; } = "";

    [BindProperty]
    public string Bestaetigung { get; set; } = "";

    public string? Fehler { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        var name = User.Identity!.Name!;
        var benutzer = await _db.Benutzer.FirstOrDefaultAsync(b => b.Benutzername == name);
        if (benutzer is null)
            return RedirectToPage("/Konto/Login");

        if (!PasswortHasher.Pruefen(Passwort ?? "", benutzer.PasswortHash))
        {
            Fehler = "Das Passwort ist falsch.";
            return Page();
        }
        if (!string.Equals((Bestaetigung ?? "").Trim(), "LÖSCHEN", StringComparison.Ordinal))
        {
            Fehler = "Bitte zur Bestätigung LÖSCHEN eintippen.";
            return Page();
        }

        var eigeneKarten = _db.Karten.Where(k => k.Stapel!.UserId == name);
        var bilder = await eigeneKarten.Where(k => k.Inhalt!.BildVorderseite != "").Select(k => k.Inhalt!.BildVorderseite).ToListAsync();
        bilder.AddRange(await eigeneKarten.Where(k => k.Inhalt!.BildRueckseite != "").Select(k => k.Inhalt!.BildRueckseite).ToListAsync());
        var pdfs = await _db.Notizen.Where(n => n.UserId == name && n.PdfDatei != "").Select(n => n.PdfDatei).ToListAsync();
        var titelbilder = await _db.Artikel.Where(a => a.UserId == name && a.Titelbild != "")
            .Select(a => a.Titelbild).ToListAsync();

        // Börsenspiel-Depot zuerst aus dem Speicher nehmen, sonst schreibt der Order-Motor es wieder zurück.
        await _boerse.VergessenAsync(name);
        await _boersenGruppen.NutzerEntfernenAsync(name);
        Services.Boerse.BoersenAssistentKonto.Entfernen(name);

        await using var tx = await _db.Database.BeginTransactionAsync();
        // Reihenfolge: abhängige Daten zuerst. Karten und Chat-Nachrichten gehen per Kaskade mit.
        string[] sql =
        {
            "DELETE FROM CommunityReaktionen WHERE NachrichtId IN (SELECT Id FROM CommunityNachrichten WHERE UserId = {0}) OR UserId = {0}",
            "DELETE FROM CommunityErwaehnungen WHERE ErwaehntUserId = {0} OR NachrichtId IN (SELECT Id FROM CommunityNachrichten WHERE UserId = {0})",
            "DELETE FROM CommunityBerichte WHERE MelderId = {0} OR NachrichtId IN (SELECT Id FROM CommunityNachrichten WHERE UserId = {0})",
            "DELETE FROM CommunityNachrichten WHERE UserId = {0}",
            "DELETE FROM CommunityBlockierungen WHERE BlockiererId = {0} OR BlockierterId = {0}",
            "DELETE FROM ArtikelReaktionen WHERE UserId = {0} OR ArtikelId IN (SELECT Id FROM Artikel WHERE UserId = {0})",
            "DELETE FROM ArtikelKommentare WHERE UserId = {0} OR ArtikelId IN (SELECT Id FROM Artikel WHERE UserId = {0})",
            "DELETE FROM Artikel WHERE UserId = {0}",
            "DELETE FROM ChatDateien WHERE UserId = {0}",
            "DELETE FROM ChatNachrichten WHERE ChatId IN (SELECT Id FROM Chats WHERE UserId = {0})",
            "DELETE FROM Chats WHERE UserId = {0}",
            "DELETE FROM ChatOrdner WHERE UserId = {0}",
            "DELETE FROM ChatVorlagen WHERE UserId = {0}",
            "DELETE FROM ApiProfile WHERE UserId = {0}",
            "DELETE FROM ApiEinstellungen WHERE UserId = {0}",
            "DELETE FROM NotizVersionen WHERE UserId = {0}",
            "DELETE FROM Notizen WHERE UserId = {0}",
            "DELETE FROM NotizOrdner WHERE UserId = {0}",
            "DELETE FROM Karten WHERE StapelId IN (SELECT Id FROM Stapel WHERE UserId = {0})",
            "DELETE FROM Stapel WHERE UserId = {0}",
            "DELETE FROM Gruppen WHERE UserId = {0}",
            "DELETE FROM StapelBerichte WHERE MelderId = {0} OR StapelId IN (SELECT Id FROM Stapel WHERE UserId = {0})",
            "DELETE FROM Lernprotokolle WHERE UserId = {0}",
            "DELETE FROM BoersenDepots WHERE UserId = {0}",
            // Mitschrift der Modellnutzung (Services/Modellmitschrift.cs) – die
            // Datenschutzerklaerung sagt zu, dass sie mit dem Konto verschwindet.
            "DELETE FROM Modellnutzungen WHERE Benutzer = {0}",
            // Bedeutungs-Vektoren der semantischen Suche. Sie stehen zwar fuer sich, lassen
            // sich aber dem Konto zuordnen und haetten ohne Karten und Notizen keinen Zweck mehr.
            "DELETE FROM Einbettungen WHERE UserId = {0}",
            // Die beiden Zugangstoken haengen an der Benutzer-Id, nicht am Namen – deshalb
            // ueber eine Unterabfrage, und zwingend vor dem Loeschen der Benutzerzeile.
            "DELETE FROM PcBrueckeSchluessel WHERE BenutzerId IN (SELECT Id FROM Benutzer WHERE Benutzername = {0})",
            "DELETE FROM DawWolkeSchluessel WHERE BenutzerId IN (SELECT Id FROM Benutzer WHERE Benutzername = {0})",
            "DELETE FROM Benutzer WHERE Benutzername = {0}",
        };
        foreach (var befehl in sql)
            await _db.Database.ExecuteSqlRawAsync(befehl, name);
        await tx.CommitAsync();

        BildSpeicher.LoescheAlle(titelbilder, _umgebung);
        PdfSpeicher.LoescheAlle(pdfs, _umgebung);
        await InhaltPflege.AufraeumenAsync(_db, bilder, _umgebung);

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Meldung"] = "Dein Konto und alle Daten wurden gelöscht.";
        return RedirectToPage("/Index");
    }
}
