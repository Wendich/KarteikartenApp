// ### AUSBAUSTAND 2026-10-24-A ###
using System.Text;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Stapel;

[RequestSizeLimit(21 * 1024 * 1024)]
public class DetailModel : PageModel
{
    private const long MaxCsvBytes = 5 * 1024 * 1024;
    private const long MaxPdfBytes = 20 * 1024 * 1024;
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _umgebung;

    public DetailModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
    }

    public Models.Stapel? Stapel { get; set; }
    public List<Karte> Karten { get; set; } = new();
    public int Faellig { get; set; }
    public int HeuteGelernt { get; set; }

    /// <summary>Statusmeldung (z. B. nach einem Import) – überlebt den Redirect.</summary>
    [TempData]
    public string? Meldung { get; set; }

    /// <summary>Die hochgeladene CSV-Datei für den Karten-Import.</summary>
    [BindProperty]
    public IFormFile? CsvDatei { get; set; }

    /// <summary>Beim Import die Bilder aus den Bild-Spalten herunterladen und lokal speichern.</summary>
    [BindProperty]
    public bool BilderLaden { get; set; } = true;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (Stapel is null)
            return NotFound();

        Karten = await _db.Karten
            .Where(k => k.StapelId == id)
            .OrderBy(k => k.Box)
            .ThenBy(k => k.Inhalt!.Vorderseite)
            .ToListAsync();

        Faellig = Karten.Count(k => k.NaechsteFaelligkeit <= DateTime.Now);
        HeuteGelernt = Karten.Count(k => k.ZuletztGelernt >= DateTime.Today);
        return Page();
    }

    public async Task<IActionResult> OnPostFavoritAsync(int id)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        stapel.Favorit = !stapel.Favorit;
        await _db.SaveChangesAsync();
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostSichtbarkeitAsync(int id)
    {
        var stapel = await _db.Stapel
            .Include(s => s.Karten)
            .FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        if (!stapel.Oeffentlich
            && stapel.Karten.Count < Models.Stapel.MindestKartenZumVeroeffentlichen)
        {
            Meldung = $"Zum Veröffentlichen braucht ein Stapel mindestens {Models.Stapel.MindestKartenZumVeroeffentlichen} Karteikarten. Dieser Stapel hat {stapel.Karten.Count}.";
            return RedirectToPage(new { id });
        }

        stapel.Oeffentlich = !stapel.Oeffentlich;
        await _db.SaveChangesAsync();

        Meldung = stapel.Oeffentlich
            ? "🌐 Der ganze Stapel wurde veröffentlicht und ist jetzt auffindbar."
            : "🔒 Der ganze Stapel wurde auf privat gesetzt.";
        return RedirectToPage(new { id });
    }

    /// <summary>Exportiert alle Karten als Anki-importierbare Textdatei.</summary>
    public async Task<IActionResult> OnGetAnkiAsync(int id)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        var karten = await _db.Karten.Where(k => k.StapelId == id).OrderBy(k => k.Inhalt!.Vorderseite).ToListAsync();
        var bytes = Encoding.UTF8.GetBytes(KartenCsv.AnkiExportieren(karten));
        var ungueltig = Path.GetInvalidFileNameChars();
        var dateiName = new string(stapel.Name.Select(c => ungueltig.Contains(c) ? '_' : c).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(dateiName))
            dateiName = "stapel";
        return File(bytes, "text/plain", dateiName + "-anki.txt");
    }

    /// <summary>Exportiert alle Karten des Stapels als Quizlet-kompatible CSV-Datei.</summary>
    public async Task<IActionResult> OnGetExportierenAsync(int id)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        var karten = await _db.Karten
            .Where(k => k.StapelId == id)
            .OrderBy(k => k.Inhalt!.Vorderseite)
            .ToListAsync();

        // Bildpfade als vollständige Adresse exportieren, damit die Bilder auch
        // außerhalb der App (bzw. beim Import auf einem anderen Gerät) erreichbar sind.
        var basisUrl = $"{Request.Scheme}://{Request.Host}";
        var csv = KartenCsv.Exportieren(karten, basisUrl);

        // UTF-8 mit BOM, damit Excel & Co. die Umlaute korrekt anzeigen.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();

        var ungueltig = Path.GetInvalidFileNameChars();
        var dateiName = new string(stapel.Name.Select(c => ungueltig.Contains(c) ? '_' : c).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(dateiName))
            dateiName = "stapel";

        return File(bytes, "text/csv", dateiName + ".csv");
    }

    /// <summary>Importiert Karten aus einer CSV-Datei (Quizlet-kompatibel) in diesen Stapel.</summary>
    public async Task<IActionResult> OnPostImportierenAsync(int id)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        if (CsvDatei is null || CsvDatei.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst eine CSV-Datei auswählen.";
            return RedirectToPage(new { id });
        }
        if (CsvDatei.Length > MaxCsvBytes)
        {
            Meldung = "⚠️ Die CSV-Datei darf höchstens 5 MB groß sein. Teile größere Dateien in mehrere kleinere Dateien auf.";
            return RedirectToPage(new { id });
        }

        string text;
        using (var reader = new StreamReader(CsvDatei.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            text = await reader.ReadToEndAsync();
        }

        var zeilen = KartenCsv.Parsen(text);
        if (zeilen.Count == 0)
        {
            Meldung = "⚠️ In der Datei wurden keine Karten gefunden. Erwartet wird: eine Karte pro Zeile – Vorder- und Rückseite getrennt durch Komma, Semikolon oder Tabulator.";
            return RedirectToPage(new { id });
        }

        var vorhanden = await _db.Karten.CountAsync(k => k.StapelId == id);
        if (vorhanden + zeilen.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Import abgelehnt: Der Stapel hat {vorhanden:N0} Karten, die Datei enthält {zeilen.Count:N0}. Erlaubt sind höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. Bitte auf mehrere Stapel aufteilen.";
            return RedirectToPage(new { id });
        }

        var bekannteKarten = await KartenImport.BekannteKartenLadenAsync(_db, id);
        var importiert = 0;
        var duplikateUebersprungen = 0;
        var bilderGeladen = 0;
        var bilderFehler = 0;

        foreach (var zeile in zeilen)
        {
            var schluessel = (Vorderseite: KartenImport.Normalisieren(zeile.Vorderseite), Rueckseite: KartenImport.Normalisieren(zeile.Rueckseite));
            if (!bekannteKarten.Add(schluessel))
            {
                duplikateUebersprungen++;
                continue;
            }

            var bildVorne = "";
            var bildHinten = "";

            if (BilderLaden)
            {
                (bildVorne, var okVorne) = await BildHolenAsync(zeile.BildVorderseite);
                (bildHinten, var okHinten) = await BildHolenAsync(zeile.BildRueckseite);

                if (okVorne) bilderGeladen++;
                else if (!string.IsNullOrWhiteSpace(zeile.BildVorderseite)) bilderFehler++;

                if (okHinten) bilderGeladen++;
                else if (!string.IsNullOrWhiteSpace(zeile.BildRueckseite)) bilderFehler++;
            }

            _db.Karten.Add(new Karte
            {
                StapelId = id,
                Vorderseite = zeile.Vorderseite,
                Rueckseite = zeile.Rueckseite,
                BildVorderseite = bildVorne,
                BildRueckseite = bildHinten,
                Box = 1,
                NaechsteFaelligkeit = DateTime.Now,
                Erstellt = DateTime.Now
            });
            importiert++;
        }
        await _db.SaveChangesAsync();

        Meldung = $"✅ {importiert} neue {KartenImport.KartenText(importiert)} importiert.";
        Meldung += KartenImport.DuplikateSatz(duplikateUebersprungen);
        if (bilderGeladen > 0)
            Meldung += $" 🖼️ {bilderGeladen} Bilder übernommen.";
        if (bilderFehler > 0)
            Meldung += $" ⚠️ {bilderFehler} Bilder konnten nicht geladen werden (Adresse nicht erreichbar oder kein unterstütztes Format) – die Karten wurden trotzdem angelegt.";

        return RedirectToPage(new { id });
    }

    [BindProperty]
    public IFormFile? PdfDatei { get; set; }

    /// <summary>Importiert ein als PDF gedrucktes Quizlet-Set (ohne KI) in diesen Stapel.</summary>
    public async Task<IActionResult> OnPostPdfImportierenAsync(int id)
    {
        var stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (stapel is null)
            return NotFound();

        if (PdfDatei is null || PdfDatei.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst eine PDF-Datei auswählen.";
            return RedirectToPage(new { id });
        }
        if (PdfDatei.Length > MaxPdfBytes)
        {
            Meldung = "⚠️ Die PDF-Datei darf höchstens 20 MB groß sein.";
            return RedirectToPage(new { id });
        }

        QuizletPdf.Ergebnis ergebnis;
        try
        {
            using var ms = new MemoryStream();
            await PdfDatei.CopyToAsync(ms);
            ms.Position = 0;
            ergebnis = QuizletPdf.Lesen(ms);
        }
        catch (Exception)
        {
            Meldung = "⚠️ Die PDF konnte nicht gelesen werden. Bitte ein Quizlet-Set über „Drucken → Als PDF speichern“ erzeugen.";
            return RedirectToPage(new { id });
        }

        if (ergebnis.Karten.Count == 0)
        {
            Meldung = "⚠️ In der PDF wurden keine Karten gefunden. Erwartet wird ein Quizlet-Set mit der Liste „Terms in this set“.";
            return RedirectToPage(new { id });
        }

        var vorhanden = await _db.Karten.CountAsync(k => k.StapelId == id);
        if (vorhanden + ergebnis.Karten.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Import abgelehnt: Der Stapel hat {vorhanden:N0} Karten, die PDF enthält {ergebnis.Karten.Count:N0}. Erlaubt sind höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. Bitte auf mehrere Stapel aufteilen.";
            return RedirectToPage(new { id });
        }

        var importErgebnis = await KartenImport.KartenHinzufuegenAsync(_db, id, ergebnis.Karten);

        Meldung = $"✅ {importErgebnis.Importiert} neue {KartenImport.KartenText(importErgebnis.Importiert)} aus der Quizlet-PDF importiert.";
        Meldung += KartenImport.DuplikateSatz(importErgebnis.DuplikateUebersprungen);
        return RedirectToPage(new { id });
    }

    /// <summary>Lädt ein Bild aus einer CSV-Spalte herunter. Liefert Pfad und ob es geklappt hat.</summary>
    private async Task<(string Pfad, bool Erfolg)> BildHolenAsync(string? adresse)
    {
        if (string.IsNullOrWhiteSpace(adresse))
            return ("", false);

        var pfad = await BildSpeicher.LadeVonUrlAsync(adresse, _umgebung);
        return (pfad ?? "", pfad is not null);
    }
}
