using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Stapel;

[AllowAnonymous]
public class NeuModel : PageModel
{
    private readonly AppDbContext _db;

    public NeuModel(AppDbContext db) => _db = db;

    [BindProperty]
    public Models.Stapel Stapel { get; set; } = new();

    /// <summary>Statusmeldung (z. B. nach einem PDF-Import) – überlebt den Redirect.</summary>
    [TempData]
    public string? Meldung { get; set; }

    /// <summary>Welcher Reiter beim Rendern geöffnet ist („manuell“, „pdf“, „csv“ oder „anki“).</summary>
    public string AktiverTab { get; set; } = "manuell";

    /// <summary>Die hochgeladene Quizlet-PDF für den direkten Stapel-Import.</summary>
    [BindProperty]
    public IFormFile? PdfDatei { get; set; }

    private const long MaxPdfBytes = 20 * 1024 * 1024;

    /// <summary>Die hochgeladene CSV-Datei für den direkten Stapel-Import.</summary>
    [BindProperty]
    public IFormFile? CsvDatei { get; set; }

    /// <summary>Name des Stapels beim CSV-Import; leer = Dateiname.</summary>
    [BindProperty]
    public string? CsvName { get; set; }

    /// <summary>Beim CSV-Import die Bilder aus Spalte 3 und 4 herunterladen.</summary>
    [BindProperty]
    public bool BilderLaden { get; set; }

    private const long MaxCsvBytes = 5 * 1024 * 1024;

    /// <summary>Das hochgeladene Anki-Paket (.apkg) für den direkten Stapel-Import.</summary>
    [BindProperty]
    public IFormFile? AnkiDatei { get; set; }

    /// <summary>Name des Stapels beim Anki-Import; leer = Name aus dem Paket.</summary>
    [BindProperty]
    public string? AnkiName { get; set; }

    /// <summary>Gewählte Kategorie (Id oder „neu“) – jeder Stapel muss in einer Kategorie liegen.</summary>
    [BindProperty]
    public string? GruppeWahl { get; set; }

    /// <summary>Name einer neuen Kategorie, wenn „neu“ gewählt ist.</summary>
    [BindProperty]
    public string? NeuerGruppenName { get; set; }

    /// <summary>Die Kategorien des Benutzers für die Auswahl.</summary>
    public List<Gruppe> Gruppen { get; set; } = new();

    public string? GruppeFehler { get; set; }

    /// <summary>Daten der Kategorie-Auswahl für ein Formular (Präfix macht die Ids eindeutig).</summary>
    public GruppeAuswahlModel GruppeAuswahl(string praefix) =>
        new(Gruppen, GruppeWahl, NeuerGruppenName, GruppeFehler, praefix);

    /// <summary>Lädt die Kategorien (auch für die Startseite, die dieses Modell einbettet).</summary>
    public async Task GruppenLadenAsync()
    {
        if (User.Identity?.IsAuthenticated == true)
            Gruppen = await GruppenDienst.LadenAsync(_db, User.Identity.Name!);
    }

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        await GruppenLadenAsync();
        await next();
    }

    /// <summary>Ermittelt die gewählte Kategorie; bei Fehler steht der Hinweis in <see cref="GruppeFehler"/>.</summary>
    private async Task<Gruppe?> KategorieAsync()
    {
        var (gruppe, fehler) = await GruppenDienst.AufloesenAsync(_db, User.Identity!.Name!, GruppeWahl, NeuerGruppenName);
        GruppeFehler = fehler;
        return gruppe;
    }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToPage("/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        var benutzer = User.Identity!.Name!;
        if (!ModelState.IsValid)
        {
            _db.ChangeTracker.Clear();
            return Page();
        }

        var gruppe = await KategorieAsync();
        if (gruppe is null)
            return Page();

        Stapel.OrganisationBereinigen();
        Stapel.UserId = benutzer;
        Stapel.Gruppe = gruppe;
        _db.Stapel.Add(Stapel);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Stapel/Detail", new { id = Stapel.Id });
    }

    /// <summary>Legt einen neuen Stapel direkt aus einer Quizlet-PDF an (Titelseite und Kopf-/Fußzeilen werden übersprungen).</summary>
    public async Task<IActionResult> OnPostPdfImportAsync()
    {
        AktiverTab = "pdf";

        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        ModelState.Clear();
        var gruppe = await KategorieAsync();
        if (gruppe is null)
            return Page();

        if (PdfDatei is null || PdfDatei.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst eine PDF-Datei auswählen.";
            return Page();
        }
        if (PdfDatei.Length > MaxPdfBytes)
        {
            Meldung = "⚠️ Die PDF-Datei darf höchstens 20 MB groß sein.";
            return Page();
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
            return Page();
        }

        if (ergebnis.Karten.Count == 0)
        {
            Meldung = "⚠️ In der PDF wurden keine Karten gefunden. Erwartet wird ein Quizlet-Set mit der Liste „Terms in this set“.";
            return Page();
        }

        if (ergebnis.Karten.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Import abgelehnt: Die PDF enthält {ergebnis.Karten.Count:N0} Karten, erlaubt sind höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. Bitte das Set vor dem Drucken in mehrere kleinere Sets aufteilen.";
            return Page();
        }

        var name = ergebnis.Titel.Trim();
        if (name.Length == 0)
            name = "Quizlet-Import";
        if (name.Length > 200)
            name = name[..200];

        var stapel = new Models.Stapel
        {
            Name = name,
            UserId = User.Identity!.Name!,
            Gruppe = gruppe
        };
        stapel.OrganisationBereinigen();
        _db.Stapel.Add(stapel);
        await _db.SaveChangesAsync();

        var importErgebnis = await KartenImport.KartenHinzufuegenAsync(_db, stapel.Id, ergebnis.Karten);

        Meldung = $"✅ Stapel „{name}“ mit {importErgebnis.Importiert} {KartenImport.KartenText(importErgebnis.Importiert)} aus der Quizlet-PDF angelegt.";
        Meldung += KartenImport.DuplikateSatz(importErgebnis.DuplikateUebersprungen);

        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }

    /// <summary>Legt einen neuen Stapel direkt aus einer CSV-Datei an (gleiches Format wie der Import im Stapel).</summary>
    public async Task<IActionResult> OnPostCsvImportAsync([FromServices] IWebHostEnvironment umgebung)
    {
        AktiverTab = "csv";

        if (User.Identity?.IsAuthenticated != true)
            return Challenge();

        // Der Reiter „Manuell“ prüft den Stapelnamen; beim CSV-Import gilt nur CsvName.
        ModelState.Clear();
        var gruppe = await KategorieAsync();
        if (gruppe is null)
            return Page();

        if (CsvDatei is null || CsvDatei.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst eine CSV-Datei auswählen.";
            return Page();
        }
        if (CsvDatei.Length > MaxCsvBytes)
        {
            Meldung = "⚠️ Die CSV-Datei darf höchstens 5 MB groß sein. Teile größere Dateien in mehrere kleinere Dateien auf.";
            return Page();
        }

        var zeilen = KartenCsv.Parsen(await KartenImport.CsvTextLesenAsync(CsvDatei));
        if (zeilen.Count == 0)
        {
            Meldung = "⚠️ In der Datei wurden keine Karten gefunden. Erwartet wird: eine Karte pro Zeile – Vorder- und Rückseite getrennt durch Komma, Semikolon oder Tabulator.";
            return Page();
        }
        if (zeilen.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Import abgelehnt: Die Datei enthält {zeilen.Count:N0} Karten, erlaubt sind höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. Bitte auf mehrere Dateien aufteilen.";
            return Page();
        }

        var name = (CsvName ?? "").Trim();
        if (name.Length == 0)
            name = Path.GetFileNameWithoutExtension(CsvDatei.FileName).Trim();
        if (name.Length == 0)
            name = "CSV-Import";
        if (name.Length > 200)
            name = name[..200];

        var stapel = new Models.Stapel
        {
            Name = name,
            UserId = User.Identity!.Name!,
            Gruppe = gruppe
        };
        stapel.OrganisationBereinigen();
        _db.Stapel.Add(stapel);
        await _db.SaveChangesAsync();

        var ergebnis = await KartenImport.CsvHinzufuegenAsync(_db, stapel.Id, zeilen,
            BilderLaden ? adresse => BildSpeicher.LadeVonUrlAsync(adresse, umgebung) : null);

        Meldung = $"✅ Stapel „{name}“ mit {ergebnis.Importiert} {KartenImport.KartenText(ergebnis.Importiert)} aus der CSV-Datei angelegt.";
        Meldung += KartenImport.CsvZusatz(ergebnis);

        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }

    /// <summary>
    /// Legt einen neuen Stapel aus einem Anki-Paket (.apkg) an – das Gegenstück zum
    /// Anki-Paket-Export auf der Stapelseite.
    /// </summary>
    public async Task<IActionResult> OnPostAnkiImportAsync([FromServices] IWebHostEnvironment umgebung,
        CancellationToken abbruch)
    {
        AktiverTab = "anki";

        if (User.Identity?.IsAuthenticated != true)
            return Challenge();

        // Der Reiter „Manuell“ prüft den Stapelnamen; hier gilt nur AnkiName.
        ModelState.Clear();
        var gruppe = await KategorieAsync();
        if (gruppe is null)
            return Page();

        if (AnkiDatei is null || AnkiDatei.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst eine .apkg-Datei auswählen.";
            return Page();
        }
        if (AnkiDatei.Length > AnkiImport.MaxBytes)
        {
            Meldung = $"⚠️ Das Anki-Paket darf höchstens {AnkiImport.MaxBytes / (1024 * 1024)} MB groß sein. "
                + "Exportiere in Anki einzelne Stapel statt der ganzen Sammlung.";
            return Page();
        }

        AnkiImport.Ergebnis gelesen;
        try
        {
            await using var strom = AnkiDatei.OpenReadStream();
            gelesen = await AnkiImport.LesenAsync(strom, umgebung, abbruch);
        }
        catch (InvalidOperationException ex)
        {
            Meldung = "⚠️ " + ex.Message;
            return Page();
        }

        if (gelesen.Karten.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Import abgelehnt: Das Paket enthält {gelesen.Karten.Count:N0} Karten, erlaubt sind "
                + $"höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. "
                + "Exportiere in Anki kleinere Stapel.";
            return Page();
        }

        var name = (AnkiName ?? "").Trim();
        if (name.Length == 0)
            name = gelesen.StapelName;
        if (name.Length > 200)
            name = name[..200];

        var stapel = new Models.Stapel
        {
            Name = name,
            UserId = User.Identity!.Name!,
            Gruppe = gruppe
        };
        stapel.OrganisationBereinigen();
        _db.Stapel.Add(stapel);
        await _db.SaveChangesAsync();

        // Die Bilder sind beim Lesen schon gespeichert; der Pfad wird nur durchgereicht.
        var ergebnis = await KartenImport.CsvHinzufuegenAsync(_db, stapel.Id, gelesen.Karten,
            pfad => Task.FromResult<string?>(pfad));

        Meldung = $"✅ Stapel „{name}“ mit {ergebnis.Importiert} {KartenImport.KartenText(ergebnis.Importiert)} "
            + "aus dem Anki-Paket angelegt.";
        Meldung += KartenImport.DuplikateSatz(ergebnis.DuplikateUebersprungen);
        if (gelesen.Bilder > 0)
            Meldung += $" 🖼️ {gelesen.Bilder} Bilder übernommen.";
        if (gelesen.Hinweis is not null)
            Meldung += " ⚠️ " + gelesen.Hinweis;
        Meldung += " ℹ️ Der Lernstand aus Anki wurde nicht übernommen – alle Karten starten als neu.";

        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }
}
