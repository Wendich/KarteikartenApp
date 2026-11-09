using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>
/// Ein Stapel (Themenbereich) mit mehreren Karten.
/// </summary>
public class Stapel
{
    public const int MindestKartenZumVeroeffentlichen = 10;

    /// <summary>Maximale Anzahl Karten pro Stapel – größere Stapel werden abgelehnt.</summary>
    public const int MaxKartenProStapel = 10_000;

    public int Id { get; set; }

    [Required(ErrorMessage = "Der Name ist Pflicht.")]
    [Display(Name = "Name")]
    public string Name { get; set; } = "";

    [Display(Name = "Beschreibung")]
    public string? Beschreibung { get; set; }

    /// <summary>Der gesamte Stapel ist in der öffentlichen Suche sichtbar.</summary>
    [Display(Name = "Stapel veröffentlichen")]
    public bool Oeffentlich { get; set; }

    /// <summary>Veraltet: Die frühere Freitext-Kategorie wurde durch <see cref="Gruppe"/> ersetzt. Die Spalte bleibt aus Kompatibilitätsgründen erhalten.</summary>
    public string? Kategorie { get; set; } = "";

    /// <summary>Veraltet: Die Gruppenzuordnung wurde aus der Oberfläche entfernt. Altbestand bleibt erhalten und sortiert veröffentlichte Stapel weiterhin ein.</summary>
    public int? GruppeId { get; set; }

    public Gruppe? Gruppe { get; set; }

    /// <summary>Veraltet: Tags wurden aus der Oberfläche entfernt; Altbestand bleibt für die öffentliche Suche erhalten.</summary>
    [Display(Name = "Tags")]
    [StringLength(300, ErrorMessage = "Die Tags dürfen höchstens 300 Zeichen lang sein.")]
    public string? Tags { get; set; } = "";

    /// <summary>Als Favorit markierte Stapel erscheinen oben.</summary>
    [Display(Name = "Favorit")]
    public bool Favorit { get; set; }

    /// <summary>
    /// Bereits vorbereitet für den späteren Login.
    /// Vorerst steht hier immer "local".
    /// </summary>
    public string UserId { get; set; } = "local";

    /// <summary>Alle Karten dieses Stapels (Navigation).</summary>
    public List<Karte> Karten { get; set; } = new();

    /// <summary>Die Tags als Liste.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public IReadOnlyList<string> TagListe =>
        (Tags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Bereinigt Tags: trimmen, doppelte entfernen, höchstens 10 Tags à 30 Zeichen.</summary>
    public static string TagsNormalisieren(string? eingabe) =>
        string.Join(",", (eingabe ?? "")
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.Length > 30 ? t[..30] : t)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10));

    /// <summary>Bereinigt die Tags vor dem Speichern.</summary>
    public void OrganisationBereinigen()
    {
        Tags = TagsNormalisieren(Tags);
    }
}
