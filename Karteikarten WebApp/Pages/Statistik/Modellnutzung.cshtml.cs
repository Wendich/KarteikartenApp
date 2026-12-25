using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Statistik;

/// <summary>
/// Zeigt die Mitschrift des Sprachmodells: wer wann welche KI-Funktion benutzt hat.
/// Geschrieben wird sie von <see cref="Modellmitschrift"/>; hier wird nur gelesen.
///
/// Nur für das Konto ADM – es geht um die Nutzung anderer Leute, und dafür nennt die
/// Datenschutzerklärung genau dieses eine Konto.
/// </summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ModellnutzungModel(AppDbContext db, Modellmitschrift mitschrift) : PageModel
{
    /// <summary>Eine Zeile der Übersicht „wer“.</summary>
    public sealed record ProKonto(string Benutzer, DateTime Letzter, int Anfragen, int Fehler,
        long Tokens, long DauerMs, string Dienste);

    /// <summary>Eine Zeile der Übersicht „womit“.</summary>
    public sealed record ProDienst(string Dienst, DateTime Letzter, int Anfragen, long DauerMs);

    [BindProperty(SupportsGet = true)]
    public int Tage { get; set; } = 7;

    /// <summary>Auf ein Konto eingeschränkt (leer = alle).</summary>
    [BindProperty(SupportsGet = true)]
    public string Konto { get; set; } = "";

    public bool Eingeschaltet => mitschrift.Aktiv;
    public List<ProKonto> Konten { get; private set; } = [];
    public List<ProDienst> Dienste { get; private set; } = [];
    public List<Modellnutzung> Letzte { get; private set; } = [];
    public List<string> AlleKonten { get; private set; } = [];
    public int AnfragenGesamt { get; private set; }
    public long TokensGesamt { get; private set; }
    public long DauerGesamtMs { get; private set; }
    public DateTime? AeltesteZeile { get; private set; }

    /// <summary>Wie viele Zeilen die Liste unten höchstens zeigt.</summary>
    public const int ListenLaenge = 200;

    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        if (!StatistikZugriff.IstAdm(User))
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken abbruch)
    {
        if (Tage is not (1 or 7 or 30 or 90 or 365))
            return BadRequest("Bitte einen Zeitraum von 1, 7, 30, 90 oder 365 Tagen wählen.");

        var ab = DateTime.Now.AddDays(-Tage);
        var zeilen = db.Modellnutzungen.AsNoTracking().Where(m => m.Zeitpunkt >= ab);
        if (!string.IsNullOrWhiteSpace(Konto))
            zeilen = zeilen.Where(m => m.Benutzer == Konto);

        Konten = await zeilen
            .GroupBy(m => m.Benutzer)
            .Select(g => new ProKonto(
                g.Key,
                g.Max(m => m.Zeitpunkt),
                g.Count(),
                g.Count(m => !m.Erfolg),
                g.Sum(m => (long)m.TokensEin + m.TokensAus),
                g.Sum(m => (long)m.DauerMs),
                ""))
            .OrderByDescending(k => k.Letzter)
            .ToListAsync(abbruch);

        // Welche Funktionen das Konto benutzt hat – als kurze Aufzählung hinter dem Namen.
        // Getrennt abgefragt, weil SQLite kein „string_agg“ über EF Core anbietet.
        var kontoDienste = await zeilen
            .GroupBy(m => new { m.Benutzer, m.Dienst })
            .Select(g => new { g.Key.Benutzer, g.Key.Dienst, Anzahl = g.Count() })
            .ToListAsync(abbruch);
        Konten = Konten
            .Select(k => k with
            {
                Dienste = string.Join(", ", kontoDienste
                    .Where(d => d.Benutzer == k.Benutzer)
                    .OrderByDescending(d => d.Anzahl)
                    .Select(d => $"{d.Dienst} ({d.Anzahl})"))
            })
            .ToList();

        Dienste = await zeilen
            .GroupBy(m => m.Dienst)
            .Select(g => new ProDienst(g.Key, g.Max(m => m.Zeitpunkt), g.Count(), g.Sum(m => (long)m.DauerMs)))
            .OrderByDescending(d => d.Anfragen)
            .ToListAsync(abbruch);

        Letzte = await zeilen
            .OrderByDescending(m => m.Zeitpunkt)
            .Take(ListenLaenge)
            .ToListAsync(abbruch);

        AnfragenGesamt = Konten.Sum(k => k.Anfragen);
        TokensGesamt = Konten.Sum(k => k.Tokens);
        DauerGesamtMs = Konten.Sum(k => k.DauerMs);

        AlleKonten = await db.Modellnutzungen.AsNoTracking()
            .Select(m => m.Benutzer).Distinct().OrderBy(b => b).ToListAsync(abbruch);
        AeltesteZeile = await db.Modellnutzungen.AsNoTracking()
            .OrderBy(m => m.Zeitpunkt).Select(m => (DateTime?)m.Zeitpunkt).FirstOrDefaultAsync(abbruch);

        return Page();
    }

    /// <summary>„vor 3 Minuten“, „vor 2 Stunden“, „vor 5 Tagen“ – lesbarer als ein nacktes Datum.</summary>
    public static string Vorhin(DateTime zeitpunkt)
    {
        var her = DateTime.Now - zeitpunkt;
        if (her < TimeSpan.FromMinutes(1)) return "gerade eben";
        if (her < TimeSpan.FromHours(1)) return $"vor {(int)her.TotalMinutes} Minuten";
        if (her < TimeSpan.FromDays(1)) return $"vor {(int)her.TotalHours} Stunden";
        return $"vor {(int)her.TotalDays} Tagen";
    }

    /// <summary>Millisekunden als „0,8 s“, „1:05 min“ oder „2,3 h“.</summary>
    public static string Dauer(long millisekunden)
    {
        var sekunden = millisekunden / 1000.0;
        if (sekunden < 60)
            return sekunden.ToString("N1", Deutsch) + " s";
        if (sekunden < 3600)
            return $"{(int)(sekunden / 60)}:{(int)Math.Round(sekunden % 60):00} min";
        return (sekunden / 3600).ToString("N1", Deutsch) + " h";
    }

    /// <summary>Eine Zahl mit Tausenderpunkt.</summary>
    public static string Zahl(long wert) => wert.ToString("N0", Deutsch);

    private static readonly System.Globalization.CultureInfo Deutsch =
        System.Globalization.CultureInfo.GetCultureInfo("de-DE");
}
