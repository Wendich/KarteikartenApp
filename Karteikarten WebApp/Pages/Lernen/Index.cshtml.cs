using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Lernen;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;

    public IndexModel(AppDbContext db) => _db = db;

    [BindProperty(SupportsGet = true)]
    public int StapelId { get; set; }

    [BindProperty]
    public int KarteId { get; set; }

    /// <summary>Die vom Benutzer gewählte Lern-Gruppe (Box 1–5).</summary>
    [BindProperty]
    public int GruppeBox { get; set; }

    /// <summary>Optionaler Gruppen-Filter: nur Karten dieser Lern-Gruppe (1–5) lernen.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Gruppe { get; set; }

    /// <summary>Selbstbewertung: 1 Nochmal, 2 Schwer, 3 Gut, 4 Leicht.</summary>
    [BindProperty]
    public int Bewertung { get; set; }

    /// <summary>Rückseite zuerst zeigen.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Umgekehrt { get; set; }

    /// <summary>Fällige Karten in zufälliger Reihenfolge.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Mischen { get; set; }

    /// <summary>Nur mit Stern markierte Karten.</summary>
    [BindProperty(SupportsGet = true)]
    public bool NurMarkierte { get; set; }

    /// <summary>Zuletzt gezeigte Karte – wird nicht sofort wiederholt.</summary>
    [BindProperty(SupportsGet = true)]
    public int Zuletzt { get; set; }

    public Models.Stapel? Stapel { get; set; }
    public Karte? Karte { get; set; }
    public bool Aufgedeckt { get; set; }
    public int Faellig { get; set; }
    public int Gesamt { get; set; }
    public int NeuAnzahl { get; set; }
    public int MarkiertAnzahl { get; set; }
    public int[] GruppenAnzahl { get; set; } = new int[KarteGruppe.Anzahl];
    public LernFortschritt.Stand? Fortschritt { get; set; }

    public object RouteWerte => new
    {
        stapelId = StapelId,
        gruppe = Gruppe,
        umgekehrt = Umgekehrt ? "true" : null,
        mischen = Mischen ? "true" : null,
        nurMarkierte = NurMarkierte ? "true" : null,
        zuletzt = Zuletzt > 0 ? Zuletzt : (int?)null
    };

    /// <summary>Lernstand der gerade gezeigten Karte für die FSRS-Rechnung.</summary>
    private Fsrs.Stand Stand() => new(Karte?.Stabilitaet ?? 0, Karte?.Schwierigkeit ?? 0);

    /// <summary>Zeit seit der letzten Bewertung dieser Karte (0, wenn sie neu ist).</summary>
    private TimeSpan Vergangen() => Karte?.ZuletztGelernt is { } zuletzt
        ? DateTime.Now - zuletzt
        : TimeSpan.Zero;

    /// <summary>
    /// Einzeiler über den Lernstand der gezeigten Karte („sitzt 11 Tage, Schwierigkeit 5,3 von
    /// 10“). Leer bei einer Karte, die noch nie bewertet wurde.
    /// </summary>
    public string Lernstand => Karte is null || Karte.Stabilitaet <= 0
        ? ""
        : $"sitzt {KarteGruppe.AbstandText(TimeSpan.FromDays(Fsrs.AbstandTage(Karte.Stabilitaet)))}"
          + $" · Schwierigkeit {Karte.Schwierigkeit:0.0} von 10"
          + (Karte.Aussetzer > 0 ? $" · {Karte.Aussetzer}× wieder vergessen" : "");

    /// <summary>
    /// Vorschau unter den Bewertungs-Knöpfen: Wann käme die Karte bei dieser Bewertung wieder?
    /// Gerechnet mit FSRS, also für jede Karte verschieden.
    /// </summary>
    public string Abstand(KarteGruppe.Bewertung b) =>
        KarteGruppe.AbstandText(Fsrs.Bewerten(Stand(), Vergangen(), b).Abstand);

    public async Task<IActionResult> OnGetAsync()
    {
        Stapel = await LadeStapelAsync();
        if (Stapel is null)
            return NotFound();

        await LadeZahlenAsync();

        var karte = await NaechsteKarteAsync();
        if (karte is null)
            return Page(); // Keine Karte fällig -> "Alles geschafft"

        Karte = karte;
        KarteId = karte.Id;
        Aufgedeckt = false;
        return Page();
    }

    public async Task<IActionResult> OnPostAufdeckenAsync()
    {
        Stapel = await LadeStapelAsync();
        if (Stapel is null)
            return RedirectToPage("/Index", new { ansicht = "stapel" });

        Karte = await _db.Karten.FirstOrDefaultAsync(k => k.Id == KarteId && k.StapelId == StapelId);
        if (Karte is null)
            return RedirectToPage(RouteWerte);

        await LadeZahlenAsync();
        Aufgedeckt = true;
        return Page();
    }

    /// <summary>Selbstbewertung (Nochmal / Schwer / Gut / Leicht) mit Wiederholungsabstand.</summary>
    public async Task<IActionResult> OnPostBewertenAsync()
    {
        var karte = await HoleEigeneKarteAsync();
        if (karte is not null && Bewertung is >= 1 and <= 4)
        {
            var vergangen = karte.ZuletztGelernt is { } zuletzt ? DateTime.Now - zuletzt : TimeSpan.Zero;
            var ergebnis = Fsrs.Bewerten(new Fsrs.Stand(karte.Stabilitaet, karte.Schwierigkeit),
                vergangen, (KarteGruppe.Bewertung)Bewertung);

            // Einen Aussetzer zählen: „Nochmal“ bei einer Karte, die vorher schon saß.
            if (Bewertung == 1 && karte.Stabilitaet > 0)
                karte.Aussetzer++;

            karte.Stabilitaet = ergebnis.Stabilitaet;
            karte.Schwierigkeit = ergebnis.Schwierigkeit;
            Speichern(karte, KarteGruppe.BoxAusStabilitaet(ergebnis.Stabilitaet),
                DateTime.Now + ergebnis.Abstand);
            await LernFortschritt.RegistrierenAsync(_db, User.Identity!.Name!);
            await _db.SaveChangesAsync();
        }

        Zuletzt = KarteId;
        return RedirectToPage(RouteWerte);
    }

    /// <summary>Die Karte direkt in die gewählte Lern-Gruppe (Box 1–5) einsortieren.</summary>
    public async Task<IActionResult> OnPostEinstufenAsync()
    {
        var karte = await HoleEigeneKarteAsync();
        if (karte is not null)
        {
            // Von Hand einsortieren: Die Gruppe gibt die Stabilität vor, FSRS rechnet von dort
            // aus weiter. Die Schwierigkeit bleibt, wie sie war (bei neuen Karten: Mittelwert).
            var box = KarteGruppe.BoxKlammern(GruppeBox);
            karte.Stabilitaet = KarteGruppe.StabilitaetFuerBox(box);
            if (karte.Schwierigkeit <= 0)
                karte.Schwierigkeit = 5;
            Speichern(karte, box, DateTime.Now.AddDays(Fsrs.AbstandTage(karte.Stabilitaet)));
            await LernFortschritt.RegistrierenAsync(_db, User.Identity!.Name!);
            await _db.SaveChangesAsync();
        }

        Zuletzt = KarteId;
        return RedirectToPage(RouteWerte);
    }

    /// <summary>Stern an der Karte umschalten.</summary>
    public async Task<IActionResult> OnPostMarkierenAsync()
    {
        var karte = await HoleEigeneKarteAsync();
        if (karte is not null)
        {
            karte.Markiert = !karte.Markiert;
            await _db.SaveChangesAsync();
        }

        return RedirectToPage(RouteWerte);
    }

    private static void Speichern(Karte karte, int box, DateTime faellig)
    {
        karte.Box = box;
        karte.NaechsteFaelligkeit = faellig;
        karte.Wiederholungen++;
        karte.ZuletztGelernt = DateTime.Now;
    }

    private Task<Karte?> HoleEigeneKarteAsync() =>
        _db.Karten.FirstOrDefaultAsync(k => k.Id == KarteId && k.StapelId == StapelId
            && k.Stapel!.UserId == User.Identity!.Name!);

    private async Task<Models.Stapel?> LadeStapelAsync()
    {
        return await _db.Stapel
            .FirstOrDefaultAsync(s => s.Id == StapelId && s.UserId == User.Identity!.Name!);
    }

    private IQueryable<Karte> Basis() =>
        _db.Karten.Where(k => k.StapelId == StapelId && (!NurMarkierte || k.Markiert));

    private async Task LadeZahlenAsync()
    {
        var jetzt = DateTime.Now;
        Gesamt = await _db.Karten.CountAsync(k => k.StapelId == StapelId);
        MarkiertAnzahl = await _db.Karten.CountAsync(k => k.StapelId == StapelId && k.Markiert);
        NeuAnzahl = await Basis().CountAsync(k => k.Wiederholungen == 0);

        // Im Gruppen-Modus: Anzahl der Karten in der Gruppe (nicht nur fällige).
        Faellig = Gruppe is >= 1 and <= 5
            ? await Basis().CountAsync(k => k.Box == Gruppe.Value)
            : await Basis().CountAsync(k => k.NaechsteFaelligkeit <= jetzt);

        var proBox = await _db.Karten.Where(k => k.StapelId == StapelId)
            .GroupBy(k => k.Box).Select(g => new { Box = g.Key, Anzahl = g.Count() }).ToListAsync();
        foreach (var g in proBox)
            GruppenAnzahl[KarteGruppe.BoxKlammern(g.Box) - 1] += g.Anzahl;

        Fortschritt = await LernFortschritt.LadenAsync(_db, User.Identity!.Name!);
    }

    private async Task<Karte?> NaechsteKarteAsync()
    {
        List<int> ids;
        var zufall = Mischen;

        // Gruppen-Modus: alle Karten der gewählten Gruppe, egal ob fällig, in zufälliger Reihenfolge.
        if (Gruppe is >= 1 and <= 5)
        {
            zufall = true;
            ids = await Basis().Where(k => k.Box == Gruppe.Value).Select(k => k.Id).ToListAsync();
        }
        else
        {
            var jetzt = DateTime.Now;
            ids = await Basis().Where(k => k.NaechsteFaelligkeit <= jetzt)
                .OrderBy(k => k.NaechsteFaelligkeit).ThenBy(k => k.Id)
                .Select(k => k.Id).ToListAsync();
        }

        // Die gerade bewertete Karte nicht sofort wieder zeigen, wenn es Alternativen gibt.
        if (ids.Count > 1)
            ids.Remove(Zuletzt);
        if (ids.Count == 0)
            return null;

        var id = zufall ? ids[Random.Shared.Next(ids.Count)] : ids[0];
        return await _db.Karten.FirstAsync(k => k.Id == id);
    }
}
