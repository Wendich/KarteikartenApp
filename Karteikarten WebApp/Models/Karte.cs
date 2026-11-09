// ### AUSBAUSTAND 2026-10-25-A ###
using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>
/// Eine einzelne Karteikarte mit Vorder- und Rückseite.
/// Enthält die Leitner-Box (1-5) für den Lernmodus.
/// </summary>
public class Karte
{
    public int Id { get; set; }

    /// <summary>Der Stapel, zu dem die Karte gehört.</summary>
    public int StapelId { get; set; }

    /// <summary>Gemeinsam genutzter Inhalt (Texte und Bilder).</summary>
    public int InhaltId { get; set; }

    public KarteInhalt? Inhalt { get; set; }

    // Die vier Inhaltsfelder gehören zu KarteInhalt. Änderungen werden beim Speichern
    // (AppDbContext.SaveChanges) auf einen passenden, möglichst bereits vorhandenen Inhalt umgelenkt.
    private string? _vorne, _hinten, _bildVorne, _bildHinten;

    internal (string Vorne, string Hinten, string BildVorne, string BildHinten) InhaltWerte() =>
        (Vorderseite, Rueckseite, BildVorderseite, BildRueckseite);

    internal void InhaltUebernommen()
    {
        _vorne = _hinten = _bildVorne = _bildHinten = null;
        InhaltGeaendert = false;
    }

    /// <summary>True, wenn Inhaltsfelder gesetzt wurden und beim Speichern aufgelöst werden müssen.</summary>
    internal bool InhaltGeaendert { get; set; }

    /// <summary>Text der Vorderseite. Darf leer sein, wenn stattdessen ein Bild hinterlegt ist.</summary>
    [Display(Name = "Vorderseite")]
    public string Vorderseite
    {
        get => _vorne ?? Inhalt?.Vorderseite ?? "";
        set { _vorne = value ?? ""; InhaltGeaendert = true; }
    }

    /// <summary>Text der Rückseite. Darf leer sein, wenn stattdessen ein Bild hinterlegt ist.</summary>
    [Display(Name = "Rückseite")]
    public string Rueckseite
    {
        get => _hinten ?? Inhalt?.Rueckseite ?? "";
        set { _hinten = value ?? ""; InhaltGeaendert = true; }
    }

    /// <summary>Sprache der Vorderseite für Vokabelvorschläge.</summary>
    [RegularExpression("^(auto|de|en|es|fr)$")]
    public string SpracheVorne { get; set; } = "auto";

    /// <summary>Sprache der Rückseite für Vokabelvorschläge.</summary>
    [RegularExpression("^(auto|de|en|es|fr)$")]
    public string SpracheHinten { get; set; } = "auto";

    /// <summary>
    /// Optionales Bild zur Vorderseite als Web-Pfad, z. B. "/uploads/karten/abc.jpg".
    /// Leer = kein Bild. Die Datei liegt unterhalb von wwwroot.
    /// </summary>
    [Display(Name = "Bild Vorderseite")]
    public string BildVorderseite
    {
        get => _bildVorne ?? Inhalt?.BildVorderseite ?? "";
        set { _bildVorne = value ?? ""; InhaltGeaendert = true; }
    }

    /// <summary>Optionales Bild zur Rückseite (Web-Pfad, siehe <see cref="BildVorderseite"/>).</summary>
    [Display(Name = "Bild Rückseite")]
    public string BildRueckseite
    {
        get => _bildHinten ?? Inhalt?.BildRueckseite ?? "";
        set { _bildHinten = value ?? ""; InhaltGeaendert = true; }
    }

    /// <summary>Leitner-Box (1-5) = Lern-Gruppe (1 = Neu … 5 = Verstanden), Start in Box 1.</summary>
    [Display(Name = "Lern-Gruppe")]
    public int Box { get; set; } = 1;

    /// <summary>Datum, ab dem die Karte wieder gelernt werden soll.</summary>
    [Display(Name = "Nächste Fälligkeit")]
    public DateTime NaechsteFaelligkeit { get; set; }

    /// <summary>Zeitpunkt der Erstellung.</summary>
    public DateTime Erstellt { get; set; } = DateTime.Now;

    /// <summary>Mit Stern markiert (z. B. „schwierig“) – lässt sich gezielt lernen.</summary>
    [Display(Name = "Markiert")]
    public bool Markiert { get; set; }

    /// <summary>Optionaler Tipp / Eselsbrücke, die beim Lernen aufgeklappt werden kann.</summary>
    [Display(Name = "Tipp / Eselsbrücke")]
    public string Hinweis { get; set; } = "";

    /// <summary>Wie oft die Karte bereits eingestuft (gelernt) wurde.</summary>
    public int Wiederholungen { get; set; }

    /// <summary>Zeitpunkt der letzten Einstufung im Lernmodus.</summary>
    public DateTime? ZuletztGelernt { get; set; }

    public Stapel? Stapel { get; set; }
}
