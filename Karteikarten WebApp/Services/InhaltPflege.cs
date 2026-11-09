using Karteikarten_WebApp.Data;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Aufräumen nach dem Löschen oder Ändern von Karten, deren Inhalte gemeinsam genutzt werden.</summary>
public static class InhaltPflege
{
    /// <summary>Entfernt Inhalte, die keine Karte mehr verwendet (ein einziger Index-gestützter Befehl).</summary>
    public static Task VerwaisteInhalteLoeschenAsync(AppDbContext db) =>
        db.Database.ExecuteSqlRawAsync(
            "DELETE FROM KarteInhalte WHERE NOT EXISTS (SELECT 1 FROM Karten WHERE Karten.InhaltId = KarteInhalte.Id)");

    /// <summary>
    /// Löscht verwaiste Inhalte und danach nur diejenigen Bilddateien, die kein Inhalt mehr nutzt –
    /// ein Bild kann zu einem Stapel gehören, den jemand anderes kopiert hat.
    /// </summary>
    public static async Task AufraeumenAsync(AppDbContext db, IEnumerable<string?> bilder, IWebHostEnvironment umgebung)
    {
        await VerwaisteInhalteLoeschenAsync(db);

        var kandidaten = bilder.Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b!).Distinct().ToList();
        foreach (var teil in kandidaten.Chunk(400))
        {
            var liste = teil.ToList();
            var benutzt = await db.KarteInhalte
                .Where(i => liste.Contains(i.BildVorderseite) || liste.Contains(i.BildRueckseite))
                .Select(i => new[] { i.BildVorderseite, i.BildRueckseite })
                .ToListAsync();
            var inBenutzung = benutzt.SelectMany(x => x).ToHashSet();
            BildSpeicher.LoescheAlle(liste.Where(p => !inBenutzung.Contains(p)), umgebung);
        }
    }
}
