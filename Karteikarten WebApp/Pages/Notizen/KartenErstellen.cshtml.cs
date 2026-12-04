using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>
/// Erzeugt aus den Zeilen einer Notiz Karteikarten. Jede Zeile der Form
/// „Frage :: Antwort“ (Trennzeichen wählbar) wird zu einer Karte.
/// </summary>
public class KartenErstellenModel : PageModel
{
    private readonly AppDbContext _db;

    public KartenErstellenModel(AppDbContext db) => _db = db;

    public Notiz? Notiz { get; set; }

    public List<NotizText.KartenPaar> Paare { get; set; } = new();

    public List<Models.Stapel> MeineStapel { get; set; } = new();

    /// <summary>Gewähltes Trennzeichen (Schlüssel aus <see cref="NotizText.Trenner"/>).</summary>
    [BindProperty(SupportsGet = true)]
    public string Trenner { get; set; } = "doppelpunkt2";

    /// <summary>Zielstapel; 0 = neuen Stapel anlegen.</summary>
    [BindProperty]
    public int ZielStapelId { get; set; }

    [BindProperty]
    public string? NeuerStapelName { get; set; }

    /// <summary>Indizes der ausgewählten Paare (Checkboxen).</summary>
    [BindProperty]
    public List<int> Auswahl { get; set; } = new();

    /// <summary>Zusätzlich die umgekehrten Karten (Antwort → Frage) anlegen.</summary>
    [BindProperty]
    public bool AuchUmgekehrt { get; set; }

    public string? Fehler { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        var gewaehlt = Auswahl.Where(i => i >= 0 && i < Paare.Count).Distinct().Select(i => Paare[i]).ToList();
        if (gewaehlt.Count == 0)
        {
            Fehler = "Bitte mindestens eine Karte auswählen.";
            return Page();
        }

        Models.Stapel? stapel;
        if (ZielStapelId == 0)
        {
            var name = (NeuerStapelName ?? "").Trim();
            if (name.Length == 0)
                name = Notiz!.Titel;
            if (name.Length > 100)
                name = name[..100];

            stapel = new Models.Stapel
            {
                Name = name,
                Beschreibung = $"Erstellt aus der Notiz „{Notiz!.Titel}“",
                UserId = Benutzer,
                // Kategorie der Notiz übernehmen, sonst „Allgemein“.
                Gruppe = await GruppenDienst.FindenOderAnlegenAsync(_db, Benutzer,
                    await _db.Gruppen.Where(g => g.Id == Notiz.GruppeId).Select(g => g.Name).FirstOrDefaultAsync() ?? "")
            };
            _db.Stapel.Add(stapel);
            await _db.SaveChangesAsync();
        }
        else
        {
            stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == ZielStapelId && s.UserId == Benutzer);
            if (stapel is null)
            {
                Fehler = "Der gewählte Stapel wurde nicht gefunden.";
                return Page();
            }
        }

        var neueKartenAnzahl = AuchUmgekehrt ? gewaehlt.Count * 2 : gewaehlt.Count;
        var vorhanden = stapel.Id == 0
            ? 0
            : await _db.Karten.CountAsync(k => k.StapelId == stapel.Id);
        if (vorhanden + neueKartenAnzahl > Models.Stapel.MaxKartenProStapel)
        {
            Fehler = $"Der Stapel hat {vorhanden:N0} Karten und dürfte mit den {neueKartenAnzahl:N0} ausgewählten Karten das Maximum von {Models.Stapel.MaxKartenProStapel:N0} überschreiten. Bitte wähle weniger Karten oder einen anderen Stapel.";
            return Page();
        }

        var jetzt = DateTime.Now;
        var anzahl = 0;
        foreach (var p in gewaehlt)
        {
            _db.Karten.Add(NeueKarte(stapel.Id, p.Frage, p.Antwort, jetzt));
            anzahl++;
            if (AuchUmgekehrt)
            {
                _db.Karten.Add(NeueKarte(stapel.Id, p.Antwort, p.Frage, jetzt));
                anzahl++;
            }
        }
        await _db.SaveChangesAsync();

        // Meldung erscheint auf der Stapel-Seite (gleicher TempData-Schlüssel "Meldung").
        TempData["Meldung"] = $"✅ {anzahl} Karten aus der Notiz „{Notiz!.Titel}“ erstellt.";
        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }

    private static Karte NeueKarte(int stapelId, string vorne, string hinten, DateTime jetzt) => new()
    {
        StapelId = stapelId,
        Vorderseite = vorne,
        Rueckseite = hinten,
        Box = 1,
        NaechsteFaelligkeit = jetzt,
        Erstellt = jetzt
    };

    private async Task<bool> LadenAsync(int id)
    {
        Notiz = await _db.Notizen.FirstOrDefaultAsync(n => n.Id == id && n.UserId == Benutzer);
        if (Notiz is null)
            return false;

        if (!NotizText.Trenner.Any(t => t.Schluessel == Trenner))
            Trenner = "doppelpunkt2";

        Paare = NotizText.KartenErkennen(Notiz.Inhalt, Trenner);
        MeineStapel = await _db.Stapel.Where(s => s.UserId == Benutzer).OrderBy(s => s.Name).ToListAsync();
        return true;
    }
}
