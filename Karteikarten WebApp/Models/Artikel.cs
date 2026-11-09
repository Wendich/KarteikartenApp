using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>
/// Ein Beitrag im Community-Nachrichtenportal. Jeder Nutzer kann Artikel
/// anlegen, als Entwurf speichern und veröffentlichen.
///
/// Der Inhalt wird als einfacher Text mit leichter Auszeichnung (Markdown-ähnlich)
/// gespeichert und erst bei der Anzeige sicher in HTML umgewandelt
/// (siehe <see cref="Services.ArtikelFormat"/>). So kann kein Nutzer fremdes
/// HTML/JavaScript in die Seiten anderer Nutzer einschleusen.
/// </summary>
public class Artikel
{
    public int Id { get; set; }

    /// <summary>Benutzername des Autors (Verweis aufs Konto).</summary>
    public string UserId { get; set; } = "";

    [Display(Name = "Überschrift")]
    public string Titel { get; set; } = "";

    /// <summary>Kurzer Anreißer für die Übersicht (max. 300 Zeichen).</summary>
    [Display(Name = "Kurzbeschreibung")]
    public string Teaser { get; set; } = "";

    /// <summary>Artikeltext mit leichter Auszeichnung (## Überschrift, **fett**, - Liste …).</summary>
    [Display(Name = "Text")]
    public string Inhalt { get; set; } = "";

    /// <summary>Schlüssel der Rubrik, siehe <see cref="ArtikelKategorie"/>.</summary>
    [Display(Name = "Rubrik")]
    public string Kategorie { get; set; } = "allgemein";

    /// <summary>Schlagwörter, kommagetrennt.</summary>
    [Display(Name = "Schlagwörter")]
    public string Tags { get; set; } = "";

    /// <summary>Optionales Titelbild als Web-Pfad (/uploads/karten/…).</summary>
    [Display(Name = "Titelbild")]
    public string Titelbild { get; set; } = "";

    /// <summary>false = Entwurf (nur für den Autor sichtbar).</summary>
    public bool Veroeffentlicht { get; set; }

    /// <summary>Anzahl der Aufrufe durch andere Nutzer.</summary>
    public int Aufrufe { get; set; }

    /// <summary>Optional angehängter Karteikarten-Stapel des Autors, den Leser kopieren können.</summary>
    public int? StapelId { get; set; }

    public DateTime Erstellt { get; set; } = DateTime.Now;

    public DateTime Geaendert { get; set; } = DateTime.Now;

    /// <summary>Zeitpunkt der (ersten) Veröffentlichung.</summary>
    public DateTime? VeroeffentlichtAm { get; set; }
}

/// <summary>Ein Kommentar unter einem Artikel.</summary>
public class ArtikelKommentar
{
    public int Id { get; set; }

    public int ArtikelId { get; set; }

    /// <summary>Benutzername des Kommentierenden.</summary>
    public string UserId { get; set; } = "";

    /// <summary>Kommentartext (max. 2000 Zeichen, reiner Text).</summary>
    public string Inhalt { get; set; } = "";

    public DateTime Erstellt { get; set; } = DateTime.Now;
}

/// <summary>
/// Reaktion eines Nutzers auf einen Artikel: "like" (Gefällt mir) oder
/// "merken" (Lesezeichen). Pro Nutzer, Artikel und Typ höchstens einmal.
/// </summary>
public class ArtikelReaktion
{
    public int Id { get; set; }

    public int ArtikelId { get; set; }

    public string UserId { get; set; } = "";

    /// <summary>"like" oder "merken".</summary>
    public string Typ { get; set; } = "like";

    public DateTime Erstellt { get; set; } = DateTime.Now;
}

/// <summary>Feste Rubriken des Portals.</summary>
public static class ArtikelKategorie
{
    public static readonly (string Schluessel, string Name, string Emoji)[] Alle =
    {
        ("allgemein",  "Allgemein",            "📰"),
        ("lerntipps",  "Lerntipps",            "💡"),
        ("sprachen",   "Sprachen",             "🌍"),
        ("natur",      "Naturwissenschaften",  "🔬"),
        ("mathe",      "Mathematik",           "📐"),
        ("geschichte", "Geschichte & Politik", "🏛️"),
        ("technik",    "Technik & KI",         "🤖"),
        ("pruefungen", "Prüfungen",            "📝"),
        ("stapel",     "Geteilte Stapel",      "📇"),
        ("offtopic",   "Off-Topic",            "☕"),
    };

    public static bool Gueltig(string? schluessel) => Alle.Any(k => k.Schluessel == schluessel);

    public static string Bereinigen(string? schluessel) => Gueltig(schluessel) ? schluessel! : "allgemein";

    public static string Name(string? schluessel)
        => Alle.FirstOrDefault(k => k.Schluessel == schluessel).Name ?? "Allgemein";

    public static string Emoji(string? schluessel)
        => Alle.FirstOrDefault(k => k.Schluessel == schluessel).Emoji ?? "📰";

    public static string Titel(string? schluessel) => Emoji(schluessel) + " " + Name(schluessel);
}
