using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>
/// Erzeugt per KI eine NEUE Notiz (Zusammenfassung, Quiz oder Lernplan) aus Text, den der
/// Benutzer hier ausdrücklich einfügt. Bestehende Notizen werden weder gelesen noch
/// verändert und nicht an die KI gesendet.
/// </summary>
public class KiErstellenModel : PageModel
{
    public const int MaxZeichen = 20000;

    public static readonly (string Wert, string Name, string Titel, string Anweisung)[] Arten =
    {
        ("zusammenfassung", "Zusammenfassung", "Zusammenfassung",
            "Fasse den folgenden Text auf Deutsch übersichtlich zusammen. Nutze kurze Abschnitte mit Überschriften (Zeilen mit „## “) und Stichpunkte (Zeilen mit „- “). Erfinde nichts dazu."),
        ("quiz", "Quiz (Frage :: Antwort)", "Quiz",
            "Erstelle aus dem folgenden Text auf Deutsch ein Quiz mit 8 bis 15 Fragen. Schreibe genau eine Zeile pro Frage im Format „Frage :: Antwort“, ohne Nummerierung und ohne weitere Texte. Nutze nur Informationen aus dem Text."),
        ("lernplan", "Lernplan", "Lernplan",
            "Erstelle aus dem folgenden Text auf Deutsch einen realistischen Lernplan in Etappen (Überschriften mit „## “, Aufgaben als Stichpunkte mit „- “), inklusive Wiederholungen. Nutze nur Themen aus dem Text."),
    };

    private readonly AppDbContext _db;
    private readonly LokaleKi _lokal;
    private readonly Modellmitschrift _mitschrift;

    public KiErstellenModel(AppDbContext db, LokaleKi lokal, Modellmitschrift mitschrift)
    {
        _db = db;
        _lokal = lokal;
        _mitschrift = mitschrift;
    }

    [BindProperty]
    [Required(ErrorMessage = "Bitte füge einen Text ein.")]
    [StringLength(MaxZeichen, ErrorMessage = "Der Text ist zu lang (höchstens 20.000 Zeichen).")]
    [Display(Name = "Text")]
    public string Text { get; set; } = "";

    [BindProperty]
    public string Art { get; set; } = "zusammenfassung";

    [BindProperty]
    public int ProfilId { get; set; }

    // Nur im Browser gespeicherter Schlüssel (kommt pro Anfrage vom Client).
    [BindProperty]
    public string ClientApiKey { get; set; } = "";

    public List<ApiProfil> Profile { get; set; } = new();
    public string? Fehler { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task OnGetAsync() => await LadeProfileAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        await LadeProfileAsync();
        if (!ModelState.IsValid)
            return Page();

        var art = Arten.FirstOrDefault(a => a.Wert == Art);
        if (art.Wert is null)
        {
            Fehler = "Unbekannte Art.";
            return Page();
        }

        var profil = Profile.FirstOrDefault(p => p.Id == ProfilId) ?? Profile.FirstOrDefault();
        if (profil is null)
        {
            Fehler = "Es ist noch kein API-Zugang hinterlegt.";
            return Page();
        }

        KiZugang zugang;
        try
        {
            zugang = _lokal.Zugang(profil, Benutzer, Schluessel.Bereinigen(ClientApiKey));
        }
        catch (InvalidOperationException ex)
        {
            Fehler = ex.Message;
            return Page();
        }

        if (string.IsNullOrWhiteSpace(zugang.ApiKey))
        {
            Fehler = "Für diesen Zugang ist auf diesem Gerät kein Schlüssel gespeichert. Trage ihn in den API-Einstellungen erneut ein.";
            return Page();
        }

        string antwort;
        var stoppuhr = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var ergebnis = await AiClient.SendeAsync(zugang.Anbieter, zugang.BaseUrl, zugang.ApiKey, profil.Model,
                new[] { ("user", Text.Trim()) },
                art.Anweisung + " Gib ausschließlich das Ergebnis aus.",
                new AiParameter { MaxTokens = 4096 });
            antwort = ergebnis.Text;
            _mitschrift.Festhalten(Benutzer, Modellmitschrift.DienstNotiz, zugang.Anbieter, profil.Model,
                ergebnis.TokensEin, ergebnis.TokensAus, stoppuhr.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _mitschrift.Festhalten(Benutzer, Modellmitschrift.DienstNotiz, zugang.Anbieter, profil.Model,
                dauerMs: stoppuhr.ElapsedMilliseconds, erfolg: false, hinweis: ex.GetType().Name);
            Fehler = "Die KI-Anfrage ist fehlgeschlagen. Bitte API-Zugang, Modell und Verbindung prüfen.";
            return Page();
        }

        if (string.IsNullOrWhiteSpace(antwort))
        {
            Fehler = "Die KI hat keine Antwort geliefert.";
            return Page();
        }

        var erster = Text.Trim().Split('\n', 2)[0].Trim();
        if (erster.Length > 50)
            erster = erster[..50] + "…";
        var notiz = new Notiz
        {
            Titel = $"{art.Titel}: {erster}",
            Inhalt = InHtml(antwort),
            Tags = "KI, " + art.Titel,
            UserId = Benutzer,
            Erstellt = DateTime.Now,
            Geaendert = DateTime.Now
        };
        _db.Notizen.Add(notiz);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Notizen/Bearbeiten", new { id = notiz.Id });
    }

    private async Task LadeProfileAsync()
        => Profile = await _db.ApiProfile.AsNoTracking().Where(p => p.UserId == Benutzer).OrderBy(p => p.Name).ToListAsync();

    /// <summary>Wandelt den einfachen KI-Text sicher (HTML-maskiert) in Notiz-HTML um.</summary>
    public static string InHtml(string text)
    {
        var sb = new StringBuilder();
        var inListe = false;
        foreach (var roh in text.Replace("\r", "").Split('\n'))
        {
            var zeile = roh.Trim();
            var punkt = zeile.StartsWith("- ") || zeile.StartsWith("* ");
            if (inListe && !punkt)
            {
                sb.Append("</ul>");
                inListe = false;
            }
            if (zeile.Length == 0)
                continue;

            if (punkt)
            {
                if (!inListe)
                {
                    sb.Append("<ul>");
                    inListe = true;
                }
                sb.Append("<li>").Append(WebUtility.HtmlEncode(zeile[2..].Trim())).Append("</li>");
            }
            else if (zeile.StartsWith('#'))
            {
                sb.Append("<h2>").Append(WebUtility.HtmlEncode(zeile.TrimStart('#').Trim())).Append("</h2>");
            }
            else
            {
                sb.Append("<p>").Append(WebUtility.HtmlEncode(zeile)).Append("</p>");
            }
        }
        if (inListe)
            sb.Append("</ul>");
        return sb.ToString();
    }
}
