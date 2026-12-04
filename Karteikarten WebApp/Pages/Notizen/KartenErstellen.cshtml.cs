using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Notizen;

/// <summary>
/// Erzeugt aus den Zeilen einer Notiz Karteikarten. Jede Zeile der Form „Frage :: Antwort“
/// (Trennzeichen wählbar oder automatisch erkannt) wird zu einer Karte. Die Karten lassen sich vor dem
/// Speichern bearbeiten. Ziel ist ein vorhandener Stapel oder ein neuer Stapel in einer beliebigen Kategorie.
/// </summary>
public class KartenErstellenModel : PageModel
{
    public const string Automatisch = "auto";
    public const int MaxVorne = 1000;
    public const int MaxHinten = 2000;

    private readonly AppDbContext _db;

    public KartenErstellenModel(AppDbContext db) => _db = db;

    public Notiz? Notiz { get; set; }

    /// <summary>Erkannte Karten (beim Absenden: die bearbeiteten Werte aus dem Formular).</summary>
    public List<NotizText.KartenPaar> Paare { get; set; } = new();

    /// <summary>Anzahl erkannter Karten je Trennzeichen (für die Auswahl).</summary>
    public Dictionary<string, int> AnzahlJeTrenner { get; set; } = new();

    /// <summary>Eine Kategorie mit ihren Stapeln für die Ziel-Auswahl. Wert ist „g:Id“ oder „std:Name“.</summary>
    public sealed record ZielKategorie(string Wert, string Name, List<(int Id, string Name, int Karten)> Stapel);

    public List<ZielKategorie> Kategorien { get; set; } = new();

    /// <summary>Gewählter Trenner (Schlüssel aus <see cref="NotizText.Trenner"/> oder „auto“).</summary>
    [BindProperty(SupportsGet = true)]
    public string Trenner { get; set; } = Automatisch;

    /// <summary>Tatsächlich verwendeter Trenner (bei „auto“ der erkannte).</summary>
    public string GenutzterTrenner { get; set; } = "doppelpunkt2";

    /// <summary>Ziel: „s:Id“ = vorhandener Stapel, „g:Id“/„std:Name“ = neuer Stapel in dieser Kategorie, „neu“ = neuer Stapel in neuer Kategorie.</summary>
    [BindProperty]
    public string Ziel { get; set; } = "";

    [BindProperty]
    public string? NeuerStapelName { get; set; }

    [BindProperty]
    public string? NeuerGruppenName { get; set; }

    [BindProperty]
    public List<string> Vorne { get; set; } = new();

    [BindProperty]
    public List<string> Hinten { get; set; } = new();

    /// <summary>Indizes der ausgewählten Karten.</summary>
    [BindProperty]
    public List<int> Auswahl { get; set; } = new();

    /// <summary>Zusätzlich die umgekehrten Karten (Antwort → Frage) anlegen.</summary>
    [BindProperty]
    public bool AuchUmgekehrt { get; set; }

    public string? Fehler { get; set; }

    /// <summary>Beim erneuten Anzeigen nach einem Fehler: welche Karten angehakt waren.</summary>
    public HashSet<int>? Angehakt { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();
        Paare = NotizText.KartenErkennen(Notiz!.Inhalt, GenutzterTrenner);
        Ziel = Notiz.GruppeId is { } g && Kategorien.Any(k => k.Wert == "g:" + g)
            ? "g:" + g
            : Kategorien.FirstOrDefault()?.Wert ?? "neu";
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        // Die bearbeiteten Karten aus dem Formular übernehmen.
        var anzahl = Math.Min(Vorne.Count, Hinten.Count);
        Paare = Enumerable.Range(0, anzahl)
            .Select(i => new NotizText.KartenPaar(Kuerzen(Vorne[i], MaxVorne), Kuerzen(Hinten[i], MaxHinten)))
            .ToList();
        Angehakt = Auswahl.Where(i => i >= 0 && i < anzahl).ToHashSet();

        var gewaehlt = Angehakt.Order().Select(i => Paare[i])
            .Where(p => p.Frage.Length > 0 && p.Antwort.Length > 0).ToList();
        if (gewaehlt.Count == 0)
        {
            Fehler = "Bitte mindestens eine Karte mit Vorder- und Rückseite auswählen.";
            return Page();
        }

        var neue = gewaehlt.Select(p => (p.Frage, p.Antwort)).ToList();
        if (AuchUmgekehrt)
            neue.AddRange(gewaehlt.Select(p => (p.Antwort, p.Frage)));

        Models.Stapel? stapel;
        if (Ziel.StartsWith("s:", StringComparison.Ordinal))
        {
            stapel = int.TryParse(Ziel[2..], out var sid)
                ? await _db.Stapel.FirstOrDefaultAsync(s => s.Id == sid && s.UserId == Benutzer)
                : null;
            if (stapel is null)
            {
                Fehler = "Der gewählte Stapel wurde nicht gefunden.";
                return Page();
            }
            var vorhanden = await _db.Karten.CountAsync(k => k.StapelId == stapel.Id);
            if (vorhanden + neue.Count > Models.Stapel.MaxKartenProStapel)
            {
                Fehler = $"Der Stapel hat {vorhanden:N0} Karten und würde mit {neue.Count:N0} neuen Karten das Maximum von {Models.Stapel.MaxKartenProStapel:N0} überschreiten. Bitte wähle weniger Karten oder einen anderen Stapel.";
                return Page();
            }
        }
        else
        {
            if (neue.Count > Models.Stapel.MaxKartenProStapel)
            {
                Fehler = $"Ein Stapel darf höchstens {Models.Stapel.MaxKartenProStapel:N0} Karten haben.";
                return Page();
            }

            // „g:5“ → vorhandene Kategorie 5, „std:Name“ → Standard-Kategorie, „neu“ → neue Kategorie mit Namen
            var wahl = Ziel.StartsWith("g:", StringComparison.Ordinal) ? Ziel[2..] : Ziel;
            var (gruppe, gruppeFehler) = await GruppenDienst.AufloesenAsync(_db, Benutzer, wahl, NeuerGruppenName);
            if (gruppe is null)
            {
                Fehler = gruppeFehler;
                return Page();
            }

            var name = (NeuerStapelName ?? "").Trim();
            if (name.Length == 0)
                name = Notiz!.Titel;
            stapel = new Models.Stapel
            {
                Name = name.Length > 100 ? name[..100] : name,
                Beschreibung = $"Erstellt aus der Notiz „{Notiz!.Titel}“",
                UserId = Benutzer,
                Gruppe = gruppe
            };
            _db.Stapel.Add(stapel);
            await _db.SaveChangesAsync();
        }

        var ergebnis = await KartenImport.KartenHinzufuegenAsync(_db, stapel.Id, neue);

        // Meldung erscheint auf der Stapel-Seite (gleicher TempData-Schlüssel "Meldung").
        TempData["Meldung"] = $"✅ {ergebnis.Importiert} Karten aus der Notiz „{Notiz!.Titel}“ erstellt."
            + (ergebnis.DuplikateUebersprungen > 0
                ? $" {ergebnis.DuplikateUebersprungen} waren schon im Stapel und wurden übersprungen."
                : "");
        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }

    private static string Kuerzen(string? s, int max)
    {
        s = (s ?? "").Trim();
        return s.Length > max ? s[..max] : s;
    }

    private async Task<bool> LadenAsync(int id)
    {
        Notiz = await _db.Notizen.FirstOrDefaultAsync(n => n.Id == id && n.UserId == Benutzer);
        if (Notiz is null)
            return false;

        foreach (var t in NotizText.Trenner)
            AnzahlJeTrenner[t.Schluessel] = NotizText.KartenErkennen(Notiz.Inhalt, t.Schluessel).Count;
        if (Trenner != Automatisch && !NotizText.Trenner.Any(t => t.Schluessel == Trenner))
            Trenner = Automatisch;
        GenutzterTrenner = Trenner == Automatisch ? NotizText.TrennerErkennen(Notiz.Inhalt) : Trenner;

        // Alle Kategorien (auch leere und die Standard-Kategorien) mit ihren Stapeln.
        var gruppen = await GruppenDienst.LadenAsync(_db, Benutzer);
        var stapel = await _db.Stapel.Where(s => s.UserId == Benutzer)
            .Select(s => new { s.Id, s.Name, s.GruppeId, Karten = s.Karten.Count })
            .ToListAsync();
        Kategorien = GruppenDienst.AuswahlEintraege(gruppen)
            .Select(e => new ZielKategorie(
                e.Wert.StartsWith(GruppenDienst.StandardPraefix, StringComparison.Ordinal) ? e.Wert : "g:" + e.Wert,
                e.Name,
                stapel.Where(s => s.GruppeId?.ToString() == e.Wert)
                    .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(s => (s.Id, s.Name, s.Karten)).ToList()))
            .ToList();
        var ohne = stapel.Where(s => s.GruppeId is null || !gruppen.Any(g => g.Id == s.GruppeId)).ToList();
        if (ohne.Count > 0)
            Kategorien.Add(new ZielKategorie("", "Ohne Kategorie",
                ohne.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).Select(s => (s.Id, s.Name, s.Karten)).ToList()));
        return true;
    }
}
