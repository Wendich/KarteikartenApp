using System.Net;
using System.Text.RegularExpressions;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("api")]
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;

    private readonly IWebHostEnvironment _umgebung;

    public IndexModel(AppDbContext db, IWebHostEnvironment umgebung)
    {
        _db = db;
        _umgebung = umgebung;
        NeuerEditor = new(db, umgebung) { Eingebettet = true };
        Oeffentlich = new(db);
    }

    public BearbeitenModel NeuerEditor { get; }
    public OeffentlichModel Oeffentlich { get; }

    [BindProperty(SupportsGet = true)]
    public string? OeffentlichQ { get; set; }

    public List<Notiz> Notizen { get; set; } = new();

    /// <summary>Alle Schlagwörter des Nutzers mit Häufigkeit (für die Filterleiste).</summary>
    public List<(string Tag, int Anzahl)> AlleTags { get; set; } = new();

    public int Gesamt { get; set; }

    /// <summary>Volltextsuche in Titel, Inhalt und Schlagwörtern.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    /// <summary>Filter auf ein Schlagwort.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Tag { get; set; }

    /// <summary>Filter auf eine Farbe.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Farbe { get; set; }

    /// <summary>Sortierung: geaendert (Standard), erstellt, titel.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Sortierung { get; set; }

    /// <summary>Ordnerfilter: Ordner-Id, "keiner" (ohne Ordner) oder leer (alle).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Ordner { get; set; }

    /// <summary>true = Archiv anzeigen statt der aktiven Notizen.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Archiv { get; set; }

    public List<NotizOrdner> OrdnerListe { get; set; } = new();

    /// <summary>Anzahl aktiver Notizen je Ordner-Id.</summary>
    public Dictionary<int, int> OrdnerAnzahl { get; set; } = new();

    public int OhneOrdnerAnzahl { get; set; }
    public int ArchivAnzahl { get; set; }

    [BindProperty]
    public string? NeuerOrdnerName { get; set; }

    [TempData]
    public string? Meldung { get; set; }

    public bool IstGast => NotizZugriff.IstGast(HttpContext);
    private string Benutzer => User.Identity?.Name ?? "";
    private IQueryable<Notiz> Eigene => NotizZugriff.Eigene(_db, HttpContext);

    public async Task OnGetAsync()
    {
        NeuerEditor.PageContext = PageContext;
        await NeuerEditor.OnGetAsync(null);
        Oeffentlich.Q = OeffentlichQ;
        await Oeffentlich.LadenAsync(kartenLaden: false);
        OeffentlichQ = Oeffentlich.Q;
        var alle = await Eigene.ToListAsync();

        OrdnerListe = await _db.NotizOrdner.AsNoTracking()
            .Where(o => !IstGast && o.UserId == Benutzer)
            .OrderBy(o => o.Name)
            .ToListAsync();

        ArchivAnzahl = alle.Count(n => n.Archiviert);
        var aktive = alle.Where(n => !n.Archiviert).ToList();
        OrdnerAnzahl = aktive.Where(n => n.OrdnerId != null)
            .GroupBy(n => n.OrdnerId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());
        OhneOrdnerAnzahl = aktive.Count(n => n.OrdnerId == null);

        // Archiv und aktive Notizen getrennt anzeigen; Schlagwörter passend dazu.
        alle = alle.Where(n => n.Archiviert == Archiv).ToList();
        Gesamt = aktive.Count;

        AlleTags = alle
            .SelectMany(n => n.TagListe())
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First(), g.Count()))
            .OrderByDescending(t => t.Item2)
            .ThenBy(t => t.Item1)
            .ToList();

        IEnumerable<Notiz> gefiltert = alle;

        if (!string.IsNullOrWhiteSpace(Q))
        {
            var such = Q.Trim();
            gefiltert = gefiltert.Where(n =>
                n.Titel.Contains(such, StringComparison.OrdinalIgnoreCase)
                || n.Tags.Contains(such, StringComparison.OrdinalIgnoreCase)
                || NurText(n.Inhalt).Contains(such, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(Tag))
            gefiltert = gefiltert.Where(n => n.TagListe().Any(t => t.Equals(Tag, StringComparison.OrdinalIgnoreCase)));

        if (!string.IsNullOrWhiteSpace(Farbe))
            gefiltert = gefiltert.Where(n => n.Farbe == Farbe);

        if (Ordner == "keiner")
            gefiltert = gefiltert.Where(n => n.OrdnerId == null);
        else if (int.TryParse(Ordner, out var ordnerId))
            gefiltert = gefiltert.Where(n => n.OrdnerId == ordnerId);

        // Angeheftete Notizen immer zuerst, danach die gewählte Sortierung.
        var sortiert = gefiltert.OrderByDescending(n => n.Angeheftet);
        Notizen = (Sortierung switch
        {
            "erstellt" => sortiert.ThenByDescending(n => n.Erstellt),
            "titel" => sortiert.ThenBy(n => n.Titel, StringComparer.CurrentCultureIgnoreCase),
            _ => sortiert.ThenByDescending(n => n.Geaendert)
        }).ToList();
    }

    /// <summary>Notiz oben anheften bzw. lösen.</summary>
    public async Task<IActionResult> OnPostAnheftenAsync(int id)
    {
        var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is not null)
        {
            notiz.Angeheftet = !notiz.Angeheftet;
            await _db.SaveChangesAsync();
        }

        return RedirectToPage(new { Q, OeffentlichQ, Tag, Farbe, Sortierung, Ordner, Archiv });
    }

    /// <summary>Notiz ins Archiv verschieben bzw. wiederherstellen.</summary>
    public async Task<IActionResult> OnPostArchivierenAsync(int id)
    {
        var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is not null)
        {
            notiz.Archiviert = !notiz.Archiviert;
            if (notiz.Archiviert)
                notiz.Angeheftet = false;
            await _db.SaveChangesAsync();
            Meldung = notiz.Archiviert
                ? $"🗄️ „{notiz.Titel}“ wurde archiviert."
                : $"📤 „{notiz.Titel}“ wurde aus dem Archiv geholt.";
        }

        return RedirectToPage(new { Q, OeffentlichQ, Tag, Farbe, Sortierung, Ordner, Archiv });
    }

    public async Task<IActionResult> OnPostOrdnerAnlegenAsync()
    {
        if (IstGast) return Forbid();
        var name = (NeuerOrdnerName ?? "").Trim();
        if (name.Length > 60)
            name = name[..60];
        if (name.Length == 0)
        {
            Meldung = "⚠️ Bitte einen Ordnernamen eingeben.";
        }
        else if (await _db.NotizOrdner.AnyAsync(o => o.UserId == Benutzer && o.Name == name))
        {
            Meldung = "⚠️ Diesen Ordner gibt es schon.";
        }
        else
        {
            var ordner = new NotizOrdner { UserId = Benutzer, Name = name };
            _db.NotizOrdner.Add(ordner);
            await _db.SaveChangesAsync();
            Meldung = $"📁 Ordner „{name}“ angelegt.";
            return RedirectToPage(new { Ordner = ordner.Id.ToString(), OeffentlichQ });
        }

        return RedirectToPage(new { Q, OeffentlichQ, Tag, Farbe, Sortierung, Ordner, Archiv });
    }

    public async Task<IActionResult> OnPostOrdnerUmbenennenAsync(int id)
    {
        if (IstGast) return Forbid();
        var name = (NeuerOrdnerName ?? "").Trim();
        if (name.Length > 60)
            name = name[..60];
        var ordner = await _db.NotizOrdner.FirstOrDefaultAsync(o => o.Id == id && o.UserId == Benutzer);
        if (ordner is not null && name.Length > 0
            && !await _db.NotizOrdner.AnyAsync(o => o.UserId == Benutzer && o.Name == name && o.Id != id))
        {
            ordner.Name = name;
            await _db.SaveChangesAsync();
            Meldung = "✏️ Ordner umbenannt.";
        }
        else
        {
            Meldung = "⚠️ Ordner konnte nicht umbenannt werden (Name leer oder schon vergeben).";
        }

        return RedirectToPage(new { Q, OeffentlichQ, Tag, Farbe, Sortierung, Ordner, Archiv });
    }

    /// <summary>Löscht nur den Ordner; die Notizen bleiben erhalten (ohne Ordner).</summary>
    public async Task<IActionResult> OnPostOrdnerLoeschenAsync(int id)
    {
        if (IstGast) return Forbid();
        var ordner = await _db.NotizOrdner.FirstOrDefaultAsync(o => o.Id == id && o.UserId == Benutzer);
        if (ordner is not null)
        {
            var betroffene = await _db.Notizen.Where(n => n.UserId == Benutzer && n.OrdnerId == id).ToListAsync();
            foreach (var n in betroffene)
                n.OrdnerId = null;
            _db.NotizOrdner.Remove(ordner);
            await _db.SaveChangesAsync();
            Meldung = $"🗑️ Ordner „{ordner.Name}“ gelöscht. Die Notizen bleiben erhalten.";
        }

        return RedirectToPage(new { Q, OeffentlichQ, Tag, Farbe, Sortierung, Archiv });
    }

    /// <summary>Kopie einer Notiz anlegen.</summary>
    public async Task<IActionResult> OnPostDuplizierenAsync(int id)
    {
        var notiz = await Eigene.FirstOrDefaultAsync(n => n.Id == id);
        if (notiz is not null)
        {
            var titel = notiz.Titel + " (Kopie)";
            var pdfKopie = notiz.HatPdf ? PdfSpeicher.Kopieren(notiz.PdfDatei, _umgebung) : null;
            _db.Notizen.Add(new Notiz
            {
                Titel = titel.Length > 200 ? titel[..200] : titel,
                PdfDatei = pdfKopie ?? "",
                PdfName = pdfKopie is null ? "" : notiz.PdfName,
                PdfGroesse = pdfKopie is null ? 0 : notiz.PdfGroesse,
                Inhalt = notiz.Inhalt,
                Tags = notiz.Tags,
                Farbe = notiz.Farbe,
                Angeheftet = false,
                OrdnerId = notiz.OrdnerId,
                UserId = IstGast ? "" : Benutzer,
                GastBesitzHash = IstGast ? NotizZugriff.GastHash(HttpContext) : "",
                Erstellt = DateTime.Now,
                Geaendert = DateTime.Now
            });
            await _db.SaveChangesAsync();
            Meldung = $"📄 „{notiz.Titel}“ wurde kopiert.";
        }

        return RedirectToPage(new { Q, OeffentlichQ, Tag, Farbe, Sortierung, Ordner, Archiv });
    }

    /// <summary>Reiner Text aus dem HTML-Inhalt (ohne Tags).</summary>
    public static string NurText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";

        var text = Regex.Replace(html, "<[^>]*>", " ");
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    /// <summary>Kurze Text-Vorschau aus dem HTML-Inhalt (ohne Tags).</summary>
    public static string Vorschau(string? html)
    {
        var text = NurText(html);
        return text.Length <= 160 ? text : text[..160] + "…";
    }

    /// <summary>Anzahl der Wörter im Inhalt.</summary>
    public static int Woerter(string? html)
    {
        var text = NurText(html);
        return text.Length == 0 ? 0 : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    }
}
