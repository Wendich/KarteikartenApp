using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Stapel;

/// <summary>
/// „Stapel übersetzen“: Macht aus einem vorhandenen Stapel einen neuen, in dem eine Seite (oder
/// beide) in einer anderen Sprache steht. Der alte Stapel bleibt unangetastet – das ist Absicht,
/// eine Übersetzung soll niemandem seine Karten überschreiben.
///
/// Übersetzt wird mit <see cref="Services.Uebersetzer.Uebersetzer"/> (OPUS-MT auf der CPU),
/// gespeichert mit <see cref="KartenImport.KartenHinzufuegenAsync"/> wie bei den KI-Karteikarten.
/// </summary>
public class UebersetzenModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly Services.Uebersetzer.Uebersetzer _uebersetzer;

    public UebersetzenModel(AppDbContext db, Services.Uebersetzer.Uebersetzer uebersetzer)
    {
        _db = db;
        _uebersetzer = uebersetzer;
    }

    private string Benutzer => User.Identity!.Name!;

    public Models.Stapel? Stapel { get; set; }
    public int KartenAnzahl { get; set; }
    public List<Gruppe> Gruppen { get; set; } = new();

    /// <summary>Welche Seite übersetzt wird: vorne, hinten oder beide.</summary>
    [BindProperty] public string Seite { get; set; } = "hinten";

    [BindProperty] public string Von { get; set; } = "de";
    [BindProperty] public string Nach { get; set; } = "en";
    [BindProperty] public string? StapelName { get; set; }
    [BindProperty] public string? GruppeWahl { get; set; }
    [BindProperty] public string? NeuerGruppenName { get; set; }

    public string? Fehler { get; set; }
    public string? NameFehler { get; set; }
    public string? GruppeFehler { get; set; }

    public bool Verfuegbar => _uebersetzer.Verfuegbar;
    public string WasFehlt => _uebersetzer.WasFehlt;
    public int HoechstTexte => _uebersetzer.HoechstTexte;
    public bool UeberEnglisch => _uebersetzer.UeberEnglisch(Von, Nach);
    public static (string Kuerzel, string Name)[] Sprachen => Services.Uebersetzer.Uebersetzer.Sprachen;

    /// <summary>Wie viele Texte dieser Lauf braucht (beide Seiten = zwei je Karte).</summary>
    public int TexteGebraucht => KartenAnzahl * (Seite == "beide" ? 2 : 1);

    private async Task<bool> LadenAsync(int id)
    {
        Stapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == id && s.UserId == Benutzer);
        if (Stapel is null)
            return false;
        KartenAnzahl = await _db.Karten.CountAsync(k => k.StapelId == id);
        Gruppen = await GruppenDienst.LadenAsync(_db, Benutzer);
        return true;
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LadenAsync(id))
            return NotFound();

        // Vorschläge aus den Karten selbst: Welche Sprache steht laut den Karten auf welcher Seite?
        var karten = await _db.Karten.Where(k => k.StapelId == id)
            .Select(k => new { k.SpracheVorne, k.SpracheHinten }).Take(200).ToListAsync();
        var hinten = HaeufigsteSprache(karten.Select(k => k.SpracheHinten));
        var vorne = HaeufigsteSprache(karten.Select(k => k.SpracheVorne));
        Von = hinten ?? vorne ?? "de";
        Nach = Sprachen.First(s => s.Kuerzel != Von).Kuerzel;
        if (hinten is null && vorne is not null)
            Seite = "vorne";

        StapelName = NameVorschlag(Stapel!.Name, Nach);
        GruppeWahl = Stapel.GruppeId is not null
            ? Stapel.GruppeId.ToString()
            : GruppenDienst.AuswahlEintraege(Gruppen).FirstOrDefault().Wert;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, CancellationToken abbruch)
    {
        if (!await LadenAsync(id))
            return NotFound();

        if (!Verfuegbar)
        {
            Fehler = "Die Übersetzung ist auf diesem Server gerade nicht eingerichtet.";
            return Page();
        }
        if (Seite is not ("vorne" or "hinten" or "beide"))
            Seite = "hinten";
        if (!_uebersetzer.Moeglich(Von, Nach))
        {
            Fehler = "Diese Sprachrichtung gibt es hier nicht.";
            return Page();
        }
        if (Von == Nach)
        {
            Fehler = "Ausgangs- und Zielsprache sind dieselbe.";
            return Page();
        }
        if (KartenAnzahl == 0)
        {
            Fehler = "Dieser Stapel hat noch keine Karten.";
            return Page();
        }
        if (TexteGebraucht > HoechstTexte)
        {
            Fehler = $"Der Stapel ist für einen Durchgang zu groß: {TexteGebraucht:N0} Texte, erlaubt sind {HoechstTexte:N0}. "
                   + "Übersetze eine Seite statt beider, oder teile den Stapel.";
            return Page();
        }

        // Name und Kategorie prüfen, bevor gerechnet wird – sonst wartet der Besucher umsonst.
        var name = (StapelName ?? "").Trim();
        if (name.Length > 100)
            name = name[..100];
        if (name.Length == 0)
            NameFehler = "Bitte gib dem neuen Stapel einen Namen.";
        else if (await _db.Stapel.AnyAsync(s => s.UserId == Benutzer && s.Name.ToLower() == name.ToLower()))
            NameFehler = $"Du hast schon einen Stapel „{name}“. Bitte gib einen neuen Namen ein.";
        var (gruppe, gruppeFehler) = await GruppenDienst.AufloesenAsync(_db, Benutzer, GruppeWahl, NeuerGruppenName);
        GruppeFehler = gruppeFehler;
        if (NameFehler is not null || gruppe is null)
        {
            _db.ChangeTracker.Clear();
            return Page();
        }

        var karten = await _db.Karten.Where(k => k.StapelId == id)
            .OrderBy(k => k.Id)
            .Select(k => new { k.Vorderseite, k.Rueckseite })
            .ToListAsync(abbruch);

        // Ein einziger Lauf für alles: Das Modell wird nur einmal geladen.
        var quelle = new List<string?>();
        if (Seite is "vorne" or "beide") quelle.AddRange(karten.Select(k => k.Vorderseite));
        if (Seite is "hinten" or "beide") quelle.AddRange(karten.Select(k => k.Rueckseite));

        string[]? uebersetzt;
        try
        {
            uebersetzt = await _uebersetzer.UebersetzenAsync(quelle, Von, Nach, abbruch);
        }
        catch (OperationCanceledException)
        {
            Fehler = "Die Übersetzung hat zu lange gedauert und wurde abgebrochen.";
            return Page();
        }
        if (uebersetzt is null)
        {
            Fehler = "Die Übersetzung hat nicht geklappt. Bitte später noch einmal versuchen.";
            return Page();
        }

        // Wieder auf Vorder- und Rückseite verteilen, in derselben Reihenfolge wie oben gepackt.
        var paare = new List<(string Vorne, string Hinten)>(karten.Count);
        for (var i = 0; i < karten.Count; i++)
        {
            var vorne = Seite is "vorne" or "beide" ? uebersetzt[i] : karten[i].Vorderseite;
            var hinten = Seite switch
            {
                "hinten" => uebersetzt[i],
                "beide" => uebersetzt[karten.Count + i],
                _ => karten[i].Rueckseite
            };
            if (!string.IsNullOrWhiteSpace(vorne) || !string.IsNullOrWhiteSpace(hinten))
                paare.Add((vorne, hinten));
        }

        var neuerStapel = new Models.Stapel
        {
            Name = name,
            Beschreibung = $"Übersetzt aus „{Stapel!.Name}“ ({Services.Uebersetzer.Uebersetzer.SprachName(Von)} → "
                         + $"{Services.Uebersetzer.Uebersetzer.SprachName(Nach)}).",
            Tags = "Übersetzt",
            UserId = Benutzer,
            Gruppe = gruppe
        };
        _db.Stapel.Add(neuerStapel);
        await _db.SaveChangesAsync(abbruch);

        var ergebnis = await KartenImport.KartenHinzufuegenAsync(_db, neuerStapel.Id, paare);
        TempData["Meldung"] = $"✅ {ergebnis.Importiert} {KartenImport.KartenText(ergebnis.Importiert)} übersetzt "
            + $"({Services.Uebersetzer.Uebersetzer.SprachName(Von)} → {Services.Uebersetzer.Uebersetzer.SprachName(Nach)})."
            + KartenImport.DuplikateSatz(ergebnis.DuplikateUebersprungen)
            + " Der ursprüngliche Stapel ist unverändert.";
        return RedirectToPage("/Stapel/Detail", new { id = neuerStapel.Id });
    }

    /// <summary>Häufigste echte Sprache (nicht „auto“) in einer Liste, sonst null.</summary>
    private static string? HaeufigsteSprache(IEnumerable<string?> sprachen) => sprachen
        .Where(s => !string.IsNullOrEmpty(s) && s != "auto" && Sprachen.Any(x => x.Kuerzel == s))
        .GroupBy(s => s!)
        .OrderByDescending(g => g.Count())
        .Select(g => g.Key)
        .FirstOrDefault();

    /// <summary>„Vokabeln“ → „Vokabeln (Spanisch)“, auf 100 Zeichen gekürzt.</summary>
    private static string NameVorschlag(string name, string nach)
    {
        var vorschlag = $"{name} ({Services.Uebersetzer.Uebersetzer.SprachName(nach)})";
        return vorschlag.Length > 100 ? vorschlag[..100] : vorschlag;
    }
}
