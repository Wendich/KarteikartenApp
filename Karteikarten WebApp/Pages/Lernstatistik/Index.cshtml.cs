using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Lernstatistik;

/// <summary>
/// Lern-Statistik: zeigt, was die App ohnehin schon mitschreibt – Lerntage, Verteilung der
/// Karten auf die Gruppen, die nächsten Fälligkeiten und die Karten, die am meisten Ärger
/// machen. Reine Anzeige: Hier wird nichts verändert und nichts nachgerechnet.
/// </summary>
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;

    public IndexModel(AppDbContext db) => _db = db;

    /// <summary>Wie viele Tage die Kachelgrafik zurückreicht (ein Jahr plus angebrochene Woche).</summary>
    public const int Tage = 371;

    /// <summary>Ein Tag in der Kachelgrafik.</summary>
    public readonly record struct Tag(DateTime Datum, int Anzahl, int Stufe);

    /// <summary>Eine Karte, die immer wieder aus dem Gedächtnis fällt.</summary>
    public sealed record Aergernis(int StapelId, string Stapel, string Vorderseite,
        int Aussetzer, double Schwierigkeit, double Stabilitaet);

    /// <summary>Fällige Karten an einem der nächsten Tage.</summary>
    public readonly record struct Vorschau(DateTime Datum, int Anzahl);

    public LernFortschritt.Stand Fortschritt { get; private set; } = new(0, 0);
    public List<Tag> Kacheln { get; } = new();
    public int[] GruppenAnzahl { get; } = new int[KarteGruppe.Anzahl];
    public List<Aergernis> Aergernisse { get; } = new();
    public List<Vorschau> NaechsteTage { get; } = new();

    public int KartenGesamt { get; private set; }
    public int StapelGesamt { get; private set; }
    public int Faellig { get; private set; }
    public int NieGelernt { get; private set; }
    public int BewertungenGesamt { get; private set; }
    public int LerntageGesamt { get; private set; }
    public int KartenImJahr { get; private set; }
    public int BesterTag { get; private set; }

    /// <summary>Durchschnittliche Stabilität der schon bewerteten Karten, in Tagen.</summary>
    public double StabilitaetSchnitt { get; private set; }

    /// <summary>Der Montag, mit dem die Kachelgrafik beginnt (für die Monatsbeschriftung).</summary>
    public DateTime Beginn { get; private set; }

    public async Task OnGetAsync()
    {
        var benutzer = User.Identity!.Name!;
        var heute = DateTime.Today;
        var jetzt = DateTime.Now;

        Fortschritt = await LernFortschritt.LadenAsync(_db, benutzer);

        // --- Kachelgrafik: ein Jahr Lerntage -------------------------------------------------
        // Die Grafik beginnt an einem Montag, damit die Spalten echte Wochen sind.
        var ab = heute.AddDays(-(Tage - 1));
        Beginn = ab.AddDays(-(((int)ab.DayOfWeek + 6) % 7));

        var protokoll = await _db.Lernprotokolle.AsNoTracking()
            .Where(l => l.UserId == benutzer && l.Datum >= Beginn)
            .ToDictionaryAsync(l => l.Datum.Date, l => l.Anzahl);

        KartenImJahr = protokoll.Values.Sum();
        BesterTag = protokoll.Values.Count > 0 ? protokoll.Values.Max() : 0;
        LerntageGesamt = await _db.Lernprotokolle.AsNoTracking()
            .CountAsync(l => l.UserId == benutzer && l.Anzahl > 0);

        for (var datum = Beginn; datum <= heute; datum = datum.AddDays(1))
        {
            var anzahl = protokoll.TryGetValue(datum, out var n) ? n : 0;
            Kacheln.Add(new Tag(datum, anzahl, Stufe(anzahl)));
        }

        // --- Karten des Benutzers ------------------------------------------------------------
        var eigene = _db.Karten.AsNoTracking().Where(k => k.Stapel!.UserId == benutzer);

        KartenGesamt = await eigene.CountAsync();
        StapelGesamt = await _db.Stapel.AsNoTracking().CountAsync(s => s.UserId == benutzer);
        Faellig = await eigene.CountAsync(k => k.NaechsteFaelligkeit <= jetzt);
        NieGelernt = await eigene.CountAsync(k => k.Wiederholungen == 0);
        BewertungenGesamt = await eigene.SumAsync(k => (int?)k.Wiederholungen) ?? 0;
        StabilitaetSchnitt = await eigene.Where(k => k.Stabilitaet > 0)
            .Select(k => (double?)k.Stabilitaet).AverageAsync() ?? 0;

        foreach (var g in await eigene.GroupBy(k => k.Box)
                     .Select(g => new { Box = g.Key, Anzahl = g.Count() }).ToListAsync())
            GruppenAnzahl[KarteGruppe.BoxKlammern(g.Box) - 1] += g.Anzahl;

        // --- Was in den nächsten sieben Tagen ansteht -----------------------------------------
        for (var i = 0; i < 7; i++)
        {
            var von = heute.AddDays(i);
            var bis = von.AddDays(1);
            // Überfälliges zählt zum heutigen Tag, sonst fiele es aus der Vorschau heraus.
            var anzahl = i == 0
                ? await eigene.CountAsync(k => k.NaechsteFaelligkeit < bis)
                : await eigene.CountAsync(k => k.NaechsteFaelligkeit >= von && k.NaechsteFaelligkeit < bis);
            NaechsteTage.Add(new Vorschau(von, anzahl));
        }

        // --- Die zehn zähesten Karten ----------------------------------------------------------
        // Erst die, die nach gekonntem Wissen wieder vergessen wurden, dann die schwierigsten.
        Aergernisse.AddRange(await eigene
            .Where(k => k.Aussetzer > 0 || k.Schwierigkeit >= 7)
            .OrderByDescending(k => k.Aussetzer)
            .ThenByDescending(k => k.Schwierigkeit)
            .Take(10)
            .Select(k => new Aergernis(
                k.StapelId,
                k.Stapel!.Name,
                k.Inhalt!.Vorderseite,
                k.Aussetzer,
                k.Schwierigkeit,
                k.Stabilitaet))
            .ToListAsync());
    }

    /// <summary>Farbstufe einer Kachel (0 = nichts gelernt … 4 = viel gelernt).</summary>
    private static int Stufe(int anzahl) => anzahl switch
    {
        <= 0 => 0,
        < 10 => 1,
        < 25 => 2,
        < 50 => 3,
        _ => 4
    };

    /// <summary>Lesbarer Abstand einer Stabilität („11 Tage“), wie im Lernmodus.</summary>
    public static string AbstandText(double stabilitaet)
        => KarteGruppe.AbstandText(TimeSpan.FromDays(Fsrs.AbstandTage(stabilitaet)));
}
