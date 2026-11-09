using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Lernserie und Tagesprotokoll je Benutzer.</summary>
public static class LernFortschritt
{
    public sealed record Stand(int HeuteGelernt, int Serie);

    /// <summary>Zählt eine eingestufte Karte für heute (wird mit dem nächsten SaveChanges gespeichert).</summary>
    public static async Task RegistrierenAsync(AppDbContext db, string userId)
    {
        var heute = DateTime.Today;
        var eintrag = await db.Lernprotokolle.FirstOrDefaultAsync(l => l.UserId == userId && l.Datum == heute);
        if (eintrag is null)
            db.Lernprotokolle.Add(new Lernprotokoll { UserId = userId, Datum = heute, Anzahl = 1 });
        else
            eintrag.Anzahl++;
    }

    public static async Task<Stand> LadenAsync(AppDbContext db, string userId)
    {
        var tage = await db.Lernprotokolle.AsNoTracking()
            .Where(l => l.UserId == userId && l.Anzahl > 0)
            .OrderByDescending(l => l.Datum)
            .Select(l => l.Datum)
            .Take(1000)
            .ToListAsync();
        var gelernt = tage.Select(d => d.Date).ToHashSet();

        var heute = DateTime.Today;
        var heuteAnzahl = await db.Lernprotokolle.AsNoTracking()
            .Where(l => l.UserId == userId && l.Datum == heute)
            .Select(l => l.Anzahl)
            .FirstOrDefaultAsync();

        // Die Serie bleibt bestehen, solange gestern gelernt wurde – heute ist noch Zeit.
        var tag = gelernt.Contains(heute) ? heute : heute.AddDays(-1);
        var serie = 0;
        while (gelernt.Contains(tag))
        {
            serie++;
            tag = tag.AddDays(-1);
        }

        return new Stand(heuteAnzahl, serie);
    }
}
