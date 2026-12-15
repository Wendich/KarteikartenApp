using System.Net;
using System.Text;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("api")]
public class BearbeitenModel : PageModel
{
    private readonly AppDbContext _db;

    private readonly IWebHostEnvironment _umgebung;

    public BearbeitenModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    [BindProperty]
    public Notiz Notiz { get; set; } = new();

    /// <summary>true = nach dem Speichern im Editor bleiben (z. B. Strg+S).</summary>
    [BindProperty]
    public bool Weiter { get; set; }

    [TempData]
    public string? Meldung { get; set; }

    /// <summary>
    /// Vorschlag fuer den Titel: „Notiz 1“, „Notiz 2“ … Die Nummer richtet sich nach der
    /// Zahl der eigenen Notizen und zaehlt weiter, falls es den Namen schon gibt. Steht im
    /// Titelfeld als Platzhalter und wird eingesetzt, wenn nichts eingegeben wurde.
    /// </summary>
    public string TitelVorschlag { get; private set; } = "Notiz 1";

    /// <summary>true, wenn noch keine Notiz existiert (neue Notiz).</summary>
    public bool IstNeu => Notiz.Id == 0;

    public bool Eingebettet { get; set; }

    public bool IstGast => NotizZugriff.IstGast(HttpContext);
    private string Benutzer => User.Identity?.Name ?? "";
    private IQueryable<Notiz> Eigene => NotizZugriff.Eigene(_db, HttpContext);

    /// <summary>Ordner des Benutzers für die Auswahl.</summary>
    public List<NotizOrdner> Ordner { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (IstGast)
            NotizZugriff.GastHash(HttpContext, anlegen: true);
        if (id is not null)
        {
            var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
            if (notiz is null)
                return NotFound();

            Notiz = notiz;
            Notiz.Inhalt = HtmlBereinigung.Bereinigen(Notiz.Inhalt);
        }

        await LadeOrdnerAsync();
        await TitelVorschlagLadenAsync();
        return Page();
    }

    /// <summary>Sucht die naechste freie Nummer fuer „Notiz N“.</summary>
    private async Task TitelVorschlagLadenAsync()
    {
        var vorhandene = await Eigene.Select(n => n.Titel).ToListAsync();
        var nummer = vorhandene.Count + 1;
        while (vorhandene.Any(v => string.Equals(v, $"Notiz {nummer}", StringComparison.OrdinalIgnoreCase)))
            nummer++;
        TitelVorschlag = $"Notiz {nummer}";
    }

    /// <summary>
    /// Leeres Titelfeld? Dann den Vorschlag einsetzen, statt die Eingabe abzulehnen.
    /// </summary>
    private async Task TitelErgaenzenAsync()
    {
        if (!string.IsNullOrWhiteSpace(Notiz.Titel))
            return;
        await TitelVorschlagLadenAsync();
        Notiz.Titel = TitelVorschlag;
        ModelState.Remove("Notiz.Titel");
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await TitelErgaenzenAsync();
        if (!ModelState.IsValid)
        {
            await LadeOrdnerAsync();
            await TitelVorschlagLadenAsync();
            return Page();
        }

        var gespeichert = await SpeichernAsync(auto: false);
        if (gespeichert is null)
            return NotFound();

        if (Weiter)
        {
            Meldung = $"💾 Gespeichert um {DateTime.Now:HH:mm:ss}";
            return RedirectToPage("/Notizen/Bearbeiten", new { id = gespeichert.Id });
        }

        return RedirectToPage("/Notizen/Index");
    }

    /// <summary>PDF der eigenen Notiz anzeigen (inline) oder herunterladen (?herunterladen=true).</summary>
    public async Task<IActionResult> OnGetPdfAsync(int id, bool herunterladen)
    {
        var notiz = await Eigene.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is null || !notiz.HatPdf)
            return NotFound();

        var pfad = PdfSpeicher.AuslieferungVorbereiten(notiz, _umgebung, Response);
        if (pfad is null)
            return NotFound();
        return new PhysicalFileResult(pfad, "application/pdf") { FileDownloadName = herunterladen ? notiz.PdfName : null, EnableRangeProcessing = true };
    }

    /// <summary>Hängt eine PDF an die Notiz an (ersetzt eine vorhandene).</summary>
    public async Task<IActionResult> OnPostPdfHochladenAsync(int id, IFormFile? pdf)
    {
        // Upload-Quoten sind kontobasiert; für Gäste ist nur der Texteditor freigegeben.
        if (IstGast)
            return Forbid();
        var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is null)
            return NotFound();

        try
        {
            var (datei, name, groesse) = await PdfSpeicher.SpeichernAsync(pdf, Benutzer, _db, _umgebung);
            var alt = notiz.PdfDatei;
            notiz.PdfDatei = datei;
            notiz.PdfName = name;
            notiz.PdfGroesse = groesse;
            notiz.Geaendert = DateTime.Now;
            await _db.SaveChangesAsync();
            PdfSpeicher.Loeschen(alt, _umgebung);
            Meldung = $"📄 PDF „{name}“ wurde angehängt.";
        }
        catch (InvalidOperationException ex)
        {
            Meldung = "⚠️ " + ex.Message;
        }
        return RedirectToPage("/Notizen/Bearbeiten", new { id });
    }

    /// <summary>
    /// Nimmt ein Bild aus dem Editor entgegen und liefert seinen Web-Pfad zurück (JSON).
    /// Die Notiz muss dafür noch nicht gespeichert sein – die Datei gehört zum Konto,
    /// nicht zur Notiz.
    /// </summary>
    public async Task<IActionResult> OnPostBildHochladenAsync(IFormFile? bild)
    {
        // Wie beim PDF-Anhang: Platz auf der Platte gibt es nur für angemeldete Konten.
        if (IstGast || string.IsNullOrEmpty(Benutzer))
            return new JsonResult(new { ok = false, grund = "Bilder einfügen geht nur mit Konto." });

        try
        {
            var pfad = await NotizBildSpeicher.SpeichernAsync(bild, Benutzer, _umgebung);
            return new JsonResult(new { ok = true, pfad });
        }
        catch (InvalidOperationException ex)
        {
            return new JsonResult(new { ok = false, grund = ex.Message });
        }
    }

    public async Task<IActionResult> OnPostPdfEntfernenAsync(int id)
    {
        var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is null)
            return NotFound();

        var alt = notiz.PdfDatei;
        notiz.PdfDatei = "";
        notiz.PdfName = "";
        notiz.PdfGroesse = 0;
        notiz.Geaendert = DateTime.Now;
        await _db.SaveChangesAsync();
        PdfSpeicher.Loeschen(alt, _umgebung);
        Meldung = "PDF wurde entfernt.";
        return RedirectToPage("/Notizen/Bearbeiten", new { id });
    }

    /// <summary>Automatisches Zwischenspeichern aus dem Editor (JSON-Antwort).</summary>
    public async Task<IActionResult> OnPostAutospeichernAsync()
    {
        await TitelErgaenzenAsync();
        if (!ModelState.IsValid)
            return new JsonResult(new { ok = false, grund = "Ungültige Eingabe" });

        var gespeichert = await SpeichernAsync(auto: true);
        if (gespeichert is null)
            return NotFound();

        return new JsonResult(new { ok = true, id = gespeichert.Id, titel = gespeichert.Titel, zeit = DateTime.Now.ToString("HH:mm:ss") });
    }

    private async Task LadeOrdnerAsync()
    {
        if (!IstGast)
            Ordner = await _db.NotizOrdner.AsNoTracking().Where(o => o.UserId == Benutzer).OrderBy(o => o.Name).ToListAsync();
        // Auch bei fehlerhaften Formularen darf eingesandtes HTML nicht ausführbar gerendert werden.
        Notiz.Inhalt = HtmlBereinigung.Bereinigen(Notiz.Inhalt);
        Notiz.Farbe = Notiz.FarbeBereinigen(Notiz.Farbe);
    }

    /// <summary>Speichert die Notiz des Formulars; null, wenn sie nicht dem Benutzer gehört.</summary>
    private async Task<Notiz?> SpeichernAsync(bool auto)
    {
        var titel = (Notiz.Titel ?? "").Trim();
        if (titel.Length > 200)
            titel = titel[..200];
        var inhalt = HtmlBereinigung.Bereinigen(Notiz.Inhalt ?? "");
        var tags = string.Join(", ", Notiz.TagsZerlegen(Notiz.Tags));
        var farbe = Notiz.FarbeBereinigen(Notiz.Farbe);

        // Nur eigene Ordner zulassen.
        int? ordnerId = IstGast ? null : Notiz.OrdnerId;
        if (ordnerId is not null && !await _db.NotizOrdner.AnyAsync(o => o.Id == ordnerId && o.UserId == Benutzer))
            ordnerId = null;

        Notiz gespeichert;
        if (Notiz.Id == 0)
        {
            gespeichert = new Notiz
            {
                Titel = titel,
                Inhalt = inhalt,
                Tags = tags,
                Farbe = farbe,
                Angeheftet = Notiz.Angeheftet,
                OrdnerId = ordnerId,
                Erstellt = DateTime.Now,
                Geaendert = DateTime.Now,
                UserId = Benutzer
            };
            NotizZugriff.BesitzerSetzen(gespeichert, HttpContext);
            _db.Notizen.Add(gespeichert);
        }
        else
        {
            var existing = await Eigene.FirstOrDefaultAsync(n => n.Id == Notiz.Id);
            if (existing is null)
                return null;

            await NotizVerlauf.SichernAsync(_db, existing, titel, inhalt, tags, auto);
            existing.Titel = titel;
            existing.Inhalt = inhalt;
            existing.Tags = tags;
            existing.Farbe = farbe;
            existing.Angeheftet = Notiz.Angeheftet;
            existing.OrdnerId = ordnerId;
            existing.Geaendert = DateTime.Now;
            gespeichert = existing;
        }

        await _db.SaveChangesAsync();
        return gespeichert;
    }

    /// <summary>Notiz als Datei herunterladen: format = html (Standard) oder txt.</summary>
    public async Task<IActionResult> OnGetExportierenAsync(int id, string? format)
    {
        var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is null)
            return NotFound();

        var ungueltig = Path.GetInvalidFileNameChars();
        var dateiName = new string(notiz.Titel.Select(c => ungueltig.Contains(c) ? '_' : c).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(dateiName))
            dateiName = "notiz";

        if (format == "txt")
        {
            var text = NotizText.AlsText(notiz.Inhalt);
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(notiz.Titel + "\n\n" + text)).ToArray();
            return File(bytes, "text/plain; charset=utf-8", dateiName + ".txt");
        }

        var html = "<!DOCTYPE html>\n<html lang=\"de\"><head><meta charset=\"utf-8\" /><title>"
                   + WebUtility.HtmlEncode(notiz.Titel)
                   + "</title><style>body{font-family:\"Times New Roman\",Times,serif;max-width:800px;margin:2rem auto;line-height:calc(1em + 0.25mm)}</style></head><body><h1>"
                   + WebUtility.HtmlEncode(notiz.Titel) + "</h1>\n"
                   + HtmlBereinigung.Bereinigen(notiz.Inhalt)
                   + "\n</body></html>";
        return File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", dateiName + ".html");
    }
}
