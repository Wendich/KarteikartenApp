using System.Text;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Ein mitgeliefertes Vokabelset (Deutsch → Fremdsprache, ein Niveau).</summary>
public record VokabelSet(string Id, string Sprache, string Flagge, string Niveau, string Stufe, string Datei)
{
    public string Titel => $"Deutsch - {Sprache} {Niveau}";

    /// <summary>Name der Gruppierung, in der die Niveaustufen einer Sprache liegen.</summary>
    public string GruppenName => $"Deutsch - {Sprache}";
}

/// <summary>Katalog der mitgelieferten Vokabel-CSVs (Ordner Data/Vokabelsets) und der Import in Stapel.</summary>
public static class VokabelSets
{
    public const string Ordner = "Data/Vokabelsets";
    public const string SystemBenutzer = "blueprinthub-system";

    private static readonly (string Kuerzel, string Sprache, string Flagge)[] Sprachen =
    {
        ("en", "Englisch", "🇬🇧"),
        ("fr", "Französisch", "🇫🇷"),
        ("es", "Spanisch", "🇪🇸"),
    };

    private static readonly (string Kuerzel, string Niveau, string Stufe)[] Niveaus =
    {
        ("a1", "A1", "Niveau 1"),
        ("a2", "A2", "Niveau 2"),
        ("b1", "B1", "Niveau 3"),
        ("b2", "B2", "Niveau 4"),
    };

    public static IReadOnlyList<VokabelSet> Alle { get; } =
        Sprachen.SelectMany(s => Niveaus.Select(n =>
            new VokabelSet($"{s.Kuerzel}-{n.Kuerzel}", s.Sprache, s.Flagge, n.Niveau, n.Stufe, $"{s.Kuerzel}-{n.Kuerzel}.csv")))
        .ToList();

    /// <summary>Sucht ein Set ausschließlich im festen Katalog (keine freien Dateipfade vom Client).</summary>
    public static VokabelSet? Finden(string? id) =>
        Alle.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));

    public static async Task<List<CsvKarte>> LadenAsync(VokabelSet set, string contentRoot)
    {
        var pfad = Path.Combine(contentRoot, Ordner, set.Datei);
        var text = await File.ReadAllTextAsync(pfad, Encoding.UTF8);
        return KartenCsv.Parsen(text);
    }

    private static string Norm(string wert) => wert.Trim().Normalize(NormalizationForm.FormC);

    /// <summary>Stellt die mitgelieferten Vokabelsets als öffentliche, systemverwaltete Stapel bereit.</summary>
    public static async Task SynchronisierenOeffentlicheSetsAsync(
        AppDbContext db,
        string contentRoot,
        ILogger logger)
    {
        var stapel = await db.Stapel
            .Where(s => s.UserId == SystemBenutzer)
            .ToListAsync();

        foreach (var set in Alle)
        {
            List<CsvKarte> karten;
            try
            {
                karten = await LadenAsync(set, contentRoot);
            }
            catch (IOException ex)
            {
                logger.LogError(ex, "Öffentliches Vokabelset {SetId} konnte aus {Ordner} nicht geladen werden.", set.Id, Ordner);
                continue;
            }

            if (karten.Count == 0)
            {
                logger.LogError("Öffentliches Vokabelset {SetId} enthält keine Karten.", set.Id);
                continue;
            }

            var marker = $"vokabelset-{set.Id}";
            var gruppe = await GruppenDienst.FindenOderAnlegenAsync(db, SystemBenutzer, set.GruppenName);
            var deck = stapel.FirstOrDefault(s => s.TagListe.Contains(marker, StringComparer.OrdinalIgnoreCase));
            if (deck is null)
            {
                deck = new Stapel
                {
                    Name = set.Titel,
                    Beschreibung = $"Deutsch – {set.Sprache}, Niveau {set.Niveau} ({set.Stufe}).",
                    Gruppe = gruppe,
                    Tags = Stapel.TagsNormalisieren($"Vokabeln, {set.Sprache}, {set.Niveau}, {marker}"),
                    UserId = SystemBenutzer,
                    Oeffentlich = true
                };
                deck.OrganisationBereinigen();
                db.Stapel.Add(deck);
                stapel.Add(deck);
            }

            // Name und Gruppe auch dann anpassen, wenn sich die Karten nicht geändert haben.
            deck.Oeffentlich = true;
            deck.Name = set.Titel;
            deck.Beschreibung = $"Deutsch – {set.Sprache}, Niveau {set.Niveau} ({set.Stufe}).";
            deck.Gruppe = gruppe;

            var bestehendeKarten = await db.Karten
                .Where(k => k.StapelId == deck.Id)
                .OrderBy(k => k.Id)
                .ToListAsync();
            var istAktuell = deck.Oeffentlich
                && bestehendeKarten.Count == karten.Count
                && bestehendeKarten.Zip(karten).All(p =>
                    Norm(p.First.Vorderseite) == Norm(p.Second.Vorderseite)
                    && Norm(p.First.Rueckseite) == Norm(p.Second.Rueckseite));
            if (istAktuell)
            {
                await db.SaveChangesAsync();
                continue;
            }

            if (bestehendeKarten.Count > 0)
                db.Karten.RemoveRange(bestehendeKarten);

            deck.Tags = Stapel.TagsNormalisieren($"Vokabeln, {set.Sprache}, {set.Niveau}, {marker}");
            var jetzt = DateTime.Now;
            foreach (var karte in karten)
            {
                db.Karten.Add(new Karte
                {
                    Stapel = deck,
                    Vorderseite = karte.Vorderseite,
                    Rueckseite = karte.Rueckseite,
                    SpracheVorne = "de",
                    SpracheHinten = set.Id[..2],
                    Box = 1,
                    NaechsteFaelligkeit = jetzt,
                    Erstellt = jetzt
                });
            }

            await db.SaveChangesAsync();
            logger.LogInformation("Öffentliches Vokabelset {SetId} wurde mit {Anzahl} Karten bereitgestellt.", set.Id, karten.Count);
        }
    }
}
