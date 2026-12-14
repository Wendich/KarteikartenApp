using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Karteikarten_WebApp.Services.Ocr;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Karten;

/// <summary>
/// „Foto einlesen“: ein abfotografiertes Vokabelheft oder eine Buchseite wird zu Karteikarten.
///
/// Bewusst in zwei Schritten. Texterkennung liest nie fehlerfrei – ein „l“ wird zur „1“, zwei
/// Spalten rutschen ineinander. Deshalb legt die Seite nicht sofort Karten an, sondern zeigt
/// den erkannten Text zum Nachbessern. Erst der zweite Knopf macht daraus Karten.
/// </summary>
[RequestSizeLimit(13 * 1024 * 1024)]
public class FotoModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly Texterkennung _erkennung;

    public FotoModel(AppDbContext db, Texterkennung erkennung)
    {
        _db = db;
        _erkennung = erkennung;
    }

    [BindProperty(SupportsGet = true)]
    public int StapelId { get; set; }

    /// <summary>Das hochgeladene Foto bzw. der Scan.</summary>
    [BindProperty]
    public IFormFile? Bild { get; set; }

    /// <summary>Sprache für die Texterkennung („deu“, „deu+eng“ …).</summary>
    [BindProperty]
    public string Sprache { get; set; } = "deu";

    /// <summary>Der erkannte Text – nachbesserbar, bevor Karten daraus werden.</summary>
    [BindProperty]
    public string Text { get; set; } = "";

    /// <summary>Womit Vorder- und Rückseite in einer Zeile getrennt sind.</summary>
    [BindProperty]
    public string Trenner { get; set; } = "::";

    public Models.Stapel? Stapel { get; set; }
    public string? Meldung { get; set; }

    /// <summary>true, sobald es einen erkannten Text zum Nachbessern gibt.</summary>
    public bool HatText => Text.Trim().Length > 0;

    public bool Verfuegbar => _erkennung.Verfuegbar;
    public string WasFehlt => _erkennung.WasFehlt;

    /// <summary>Die Sprachen, deren Dateien tatsächlich installiert sind.</summary>
    public IEnumerable<(string Kuerzel, string Name)> MoeglicheSprachen =>
        Texterkennung.Sprachen.Where(s => _erkennung.SpracheVorhanden(s.Kuerzel));

    /// <summary>Die Trennzeichen zur Auswahl: Kennung, Beschriftung, tatsächliches Zeichen.</summary>
    public static readonly (string Kennung, string Name)[] Trennzeichen =
    [
        ("::", "Doppelter Doppelpunkt   Vorderseite :: Rückseite"),
        ("tab", "Tabulator   Vorderseite⇥Rückseite"),
        (";", "Semikolon   Vorderseite ; Rückseite"),
        ("-", "Bindestrich mit Leerzeichen   Vorderseite - Rückseite"),
        ("|", "Senkrechter Strich   Vorderseite | Rückseite"),
        ("zeile", "Gar nicht – jede Zeile wird eine Vorderseite, die Rückseite bleibt leer")
    ];

    public async Task<IActionResult> OnGetAsync()
    {
        Stapel = await StapelAsync();
        return Stapel is null ? NotFound() : Page();
    }

    /// <summary>Schritt 1: Bild hochladen und Text erkennen lassen.</summary>
    public async Task<IActionResult> OnPostErkennenAsync(CancellationToken abbruch)
    {
        Stapel = await StapelAsync();
        if (Stapel is null)
            return NotFound();

        if (!_erkennung.Verfuegbar)
        {
            Meldung = "⚠️ Die Texterkennung ist auf diesem Server nicht eingerichtet.";
            return Page();
        }
        if (Bild is null || Bild.Length == 0)
        {
            Meldung = "⚠️ Bitte zuerst ein Bild auswählen.";
            return Page();
        }
        if (Bild.Length > Texterkennung.MaxBytes)
        {
            Meldung = $"⚠️ Das Bild darf höchstens {Texterkennung.MaxBytes / (1024 * 1024)} MB groß sein.";
            return Page();
        }

        string? erkannt;
        try
        {
            erkannt = await _erkennung.ErkennenAsync(Bild, Sprache, abbruch);
        }
        catch (OperationCanceledException)
        {
            Meldung = "⚠️ Die Texterkennung hat zu lange gebraucht und wurde abgebrochen. "
                + "Versuche es mit einem kleineren Ausschnitt.";
            return Page();
        }

        if (erkannt is null)
        {
            Meldung = "⚠️ Das Bild ließ sich nicht lesen. Erlaubt sind "
                + string.Join(", ", Texterkennung.ErlaubteEndungen) + ".";
            return Page();
        }

        Text = erkannt;
        Meldung = Text.Trim().Length == 0
            ? "⚠️ Auf dem Bild wurde kein Text gefunden. Hilft meist: näher heran, gerade halten, mehr Licht."
            : "✅ Text erkannt. Bitte durchsehen und Vorder- und Rückseite trennen, dann unten Karten anlegen.";
        return Page();
    }

    /// <summary>Schritt 2: Aus dem nachgebesserten Text Karten anlegen.</summary>
    public async Task<IActionResult> OnPostAnlegenAsync()
    {
        Stapel = await StapelAsync();
        if (Stapel is null)
            return NotFound();

        var paare = Zerlegen(Text, Trenner);
        if (paare.Count == 0)
        {
            Meldung = "⚠️ In dem Text stehen keine Zeilen, aus denen sich Karten machen ließen.";
            return Page();
        }

        var vorhanden = await _db.Karten.CountAsync(k => k.StapelId == StapelId);
        if (vorhanden + paare.Count > Models.Stapel.MaxKartenProStapel)
        {
            Meldung = $"⚠️ Abgelehnt: Der Stapel hat {vorhanden:N0} Karten, dazu kämen {paare.Count:N0}. "
                + $"Erlaubt sind höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel.";
            return Page();
        }

        var ergebnis = await KartenImport.KartenHinzufuegenAsync(_db, StapelId, paare);

        TempData["Meldung"] = $"✅ {ergebnis.Importiert} neue "
            + $"{KartenImport.KartenText(ergebnis.Importiert)} aus dem Foto angelegt."
            + KartenImport.DuplikateSatz(ergebnis.DuplikateUebersprungen);
        return RedirectToPage("/Stapel/Detail", new { id = StapelId });
    }

    private Task<Models.Stapel?> StapelAsync() =>
        _db.Stapel.FirstOrDefaultAsync(s => s.Id == StapelId && s.UserId == User.Identity!.Name!);

    /// <summary>
    /// Macht aus dem Text Karten-Paare. Zeile für Zeile, getrennt am ersten Vorkommen des
    /// gewählten Zeichens; findet sich keines, wird die ganze Zeile zur Vorderseite.
    /// </summary>
    public static List<(string Vorne, string Hinten)> Zerlegen(string? text, string trenner)
    {
        var paare = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(text))
            return paare;

        var zeichen = trenner switch
        {
            "tab" => "\t",
            "-" => " - ",
            "zeile" => "",
            _ => trenner
        };

        foreach (var roh in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var zeile = roh.Trim();
            if (zeile.Length == 0)
                continue;

            string vorne = zeile, hinten = "";
            if (zeichen.Length > 0)
            {
                var stelle = zeile.IndexOf(zeichen, StringComparison.Ordinal);
                if (stelle > 0)
                {
                    vorne = zeile[..stelle].Trim();
                    hinten = zeile[(stelle + zeichen.Length)..].Trim();
                }
            }

            if (vorne.Length == 0)
                continue;
            paare.Add((Kuerzen(vorne), Kuerzen(hinten)));
        }

        return paare;
    }

    private static string Kuerzen(string wert) => wert.Length > 2000 ? wert[..2000] : wert;
}
