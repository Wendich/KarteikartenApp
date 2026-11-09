using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Sichert den Stand einer Notiz vor dem Überschreiben (begrenzt je Notiz).</summary>
public static class NotizVerlauf
{
    public const int MaxVersionen = 30;
    public static readonly TimeSpan AutospeicherAbstand = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Legt eine Version des bisherigen Stands an, wenn sich Titel/Inhalt/Tags ändern.
    /// Beim Autospeichern höchstens alle <see cref="AutospeicherAbstand"/>.
    /// Die Änderung wird mit dem nächsten SaveChanges gespeichert.
    /// </summary>
    public static async Task SichernAsync(AppDbContext db, Notiz alt, string neuTitel, string neuInhalt, string neuTags, bool auto)
    {
        if (alt.Titel == neuTitel && alt.Inhalt == neuInhalt && alt.Tags == neuTags)
            return;
        if (string.IsNullOrWhiteSpace(alt.Titel) && string.IsNullOrWhiteSpace(alt.Inhalt))
            return;

        var letzte = await db.NotizVersionen.AsNoTracking()
            .Where(v => v.NotizId == alt.Id && v.UserId == alt.UserId)
            .OrderByDescending(v => v.Erstellt)
            .Select(v => (DateTime?)v.Erstellt)
            .FirstOrDefaultAsync();
        if (auto && letzte is not null && DateTime.Now - letzte.Value < AutospeicherAbstand)
            return;

        db.NotizVersionen.Add(new NotizVersion
        {
            NotizId = alt.Id,
            UserId = alt.UserId,
            Titel = alt.Titel,
            Inhalt = alt.Inhalt,
            Tags = alt.Tags,
            Erstellt = DateTime.Now
        });

        var ueberzaehlig = await db.NotizVersionen
            .Where(v => v.NotizId == alt.Id && v.UserId == alt.UserId)
            .OrderByDescending(v => v.Erstellt)
            .Skip(MaxVersionen - 1)
            .ToListAsync();
        db.NotizVersionen.RemoveRange(ueberzaehlig);
    }
}
