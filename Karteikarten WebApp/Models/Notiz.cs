using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>
/// Eine Notiz bzw. ein freies Dokument mit formatiertem Inhalt (HTML).
/// </summary>
public class Notiz
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Der Titel ist Pflicht.")]
    [Display(Name = "Titel")]
    public string Titel { get; set; } = "";

    /// <summary>Formatierter Inhalt (HTML, aus dem Rich-Text-Editor).</summary>
    [Display(Name = "Inhalt")]
    public string Inhalt { get; set; } = "";

    public DateTime Erstellt { get; set; } = DateTime.Now;

    public DateTime Geaendert { get; set; } = DateTime.Now;

    /// <summary>Benutzername des Besitzers.</summary>
    public string UserId { get; set; } = "local";

    /// <summary>SHA-256 der Gast-Capability; Gastnotizen haben keine Konto-UserId.</summary>
    public string GastBesitzHash { get; set; } = "";

    /// <summary>Schlagwörter, kommagetrennt (z. B. „Bio, Prüfung“).</summary>
    [Display(Name = "Schlagwörter")]
    public string Tags { get; set; } = "";

    /// <summary>Angeheftete Notizen stehen in der Übersicht immer oben.</summary>
    [Display(Name = "Oben anheften")]
    public bool Angeheftet { get; set; }

    /// <summary>Farbmarkierung der Kachel ("", gelb, gruen, blau, rosa, lila).</summary>
    [Display(Name = "Farbe")]
    public string Farbe { get; set; } = "braun";

    /// <summary>Optionaler Ordner (<see cref="NotizOrdner"/>) des gleichen Besitzers.</summary>
    public int? OrdnerId { get; set; }

    /// <summary>Archivierte Notizen sind in der Standardübersicht ausgeblendet.</summary>
    public bool Archiviert { get; set; }

    /// <summary>Kurzbeschreibung, was die Notiz enthält (für geteilte Notizen).</summary>
    [Display(Name = "Beschreibung")]
    public string Beschreibung { get; set; } = "";

    /// <summary>0 = privat, 1 = nur per Link, 2 = öffentlich sichtbar.</summary>
    public int Freigabe { get; set; }

    /// <summary>Gruppierung für die Liste „Öffentlich“; bei öffentlichen Notizen Pflicht, sonst leer.</summary>
    public int? GruppeId { get; set; }

    public Gruppe? Gruppe { get; set; }

    /// <summary>Zufälliger Link-Schlüssel; nur gesetzt, solange die Notiz geteilt wird.</summary>
    public string FreigabeToken { get; set; } = "";

    /// <summary>UTC-Ablauf der Freigabe. Alte Kontofreigaben dürfen unbefristet bleiben.</summary>
    public DateTime? FreigabeBis { get; set; }

    /// <summary>Gespeicherter Dateiname der angehängten PDF (leer = keine PDF). Die Datei liegt außerhalb von wwwroot.</summary>
    public string PdfDatei { get; set; } = "";

    /// <summary>Ursprünglicher Dateiname der PDF für Anzeige und Download.</summary>
    public string PdfName { get; set; } = "";

    public long PdfGroesse { get; set; }

    public bool HatPdf => !string.IsNullOrEmpty(PdfDatei);

    public const int Privat = 0;
    public const int NurLink = 1;
    public const int Oeffentlich = 2;
    public const int BeschreibungMaxLaenge = 500;
    public const int BeschreibungMinLaenge = 10;

    /// <summary>Erlaubte Farben inkl. Anzeigename.</summary>
    public static readonly (string Wert, string Name)[] Farben =
    {
        ("", "Keine"),
        ("braun", "Braun"),
        ("gelb", "Gelb"),
        ("gruen", "Grün"),
        ("blau", "Blau"),
        ("rosa", "Rosa"),
        ("lila", "Lila"),
    };

    /// <summary>Nur bekannte Farbwerte zulassen (landen in CSS-Klassen).</summary>
    public static string FarbeBereinigen(string? farbe)
        => Farben.Any(f => f.Wert == farbe) ? farbe! : "";

    /// <summary>Schlagwörter als bereinigte Liste.</summary>
    public IEnumerable<string> TagListe()
        => TagsZerlegen(Tags);

    public static List<string> TagsZerlegen(string? tags)
        => (tags ?? "")
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 0)
            .Select(t => t.Length > 30 ? t[..30] : t)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
}
