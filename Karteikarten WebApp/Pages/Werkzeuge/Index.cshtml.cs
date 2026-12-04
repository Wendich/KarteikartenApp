using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Werkzeuge;

public class IndexModel : PageModel
{
    public record Werkzeug(string Slug, string Symbol, string Name, string Text, string Gruppe);

    public static readonly Werkzeug[] Alle =
    {
        new("notenschnitt", "🎓", "Notendurchschnitt", "Gewichteter Durchschnitt aus Noten und Gewichtung.", "Lernen"),
        new("schulnoten", "🏫", "Schulnoten & Fächergewichtung", "Haupt-/Nebenfächer, Noten oder Oberstufenpunkte und eigene Berechnungsprofile.", "Lernen"),
        new("pomodoro", "🍅", "Pomodoro-Timer", "Lern- und Pausenphasen mit Signalton.", "Lernen"),
        new("datum", "📅", "Datumsrechner & Prüfungs-Countdown", "Tage bis zur Prüfung, Tage und Werktage zwischen zwei Daten, Datum plus/minus Tage.", "Lernen"),
        new("stoppuhr", "⏱️", "Stoppuhr & Timer", "Stoppuhr mit Rundenzeiten und Countdown-Timer mit Signalton.", "Lernen"),
        new("rechnen", "％", "Prozent & Dreisatz", "Prozentwert, Prozentsatz, Grundwert und Dreisatz.", "Rechnen"),
        new("rechner", "🧮", "Wissenschaftlicher Taschenrechner", "Rechnen, Funktionsplot, Matrizen, Statistik und Gleichungslöser.", "Rechnen"),
        new("einheiten", "📏", "Einheitenumrechner", "Länge, Gewicht, Volumen, Temperatur, Datenmengen.", "Rechnen"),
        new("zaehler", "🔤", "Zeichen- & Wortzähler", "Zeichen, Wörter, Sätze und Lesezeit.", "Text"),
        new("textvergleich", "🆚", "Texte vergleichen", "Zwei Texte Zeile für Zeile vergleichen: Hinzugefügtes und Entferntes farbig.", "Text"),
        new("qr", "▦", "QR-Code-Generator", "QR-Code aus Text oder Link, als PNG speichern.", "Dateien"),
        new("bildkonverter", "🖼️", "Bildkonverter", "PNG, JPG und WebP ineinander umwandeln – im Browser.", "Dateien"),
        new("pdf", "📑", "PDF zusammenfügen & teilen", "PDFs verbinden oder Seiten extrahieren – ohne Upload.", "Dateien"),
        new("subnetz", "🌐", "Subnetzrechner", "IPv4 und IPv6 mit CIDR: Netz, Broadcast, Hosts.", "Netzwerk"),
        new("zahlensysteme", "🔢", "Zahlensysteme", "Dual, oktal, dezimal, hexadezimal.", "Zahlensysteme"),
        new("base64", "🔐", "Base64", "Text kodieren und dekodieren.", "Kodierung & Hashing"),
        new("json", "{ }", "JSON-Formatter", "JSON prüfen, formatieren und verdichten.", "Entwicklung"),
        new("hash", "#️⃣", "Hash-Rechner", "SHA-1, SHA-256, SHA-384, SHA-512.", "Kodierung & Hashing"),
        new("passwort", "🔑", "Passwort-Generator", "Sichere Zufallspasswörter mit Stärke in Bit.", "Kodierung & Hashing"),
        new("regex", "🔍", "Regex-Tester", "Reguläre Ausdrücke live testen.", "Entwicklung"),
        new("gluecksrad", "🎡", "Glücksrad & Zufallszahl", "Zufallszahl oder Eintrag per Drehrad auslosen.", "Zufall"),
        new("gruppen", "👥", "Gruppen einteilen", "Namen zufällig auf Gruppen oder Teams verteilen.", "Zufall"),
    };

    /// <summary>Diese Werkzeuge haben einen eigenen Reiter in der oberen Leiste (nicht im Werkzeuge-Menü).</summary>
    public static readonly (string Slug, string Reiter)[] EigeneReiter =
    {
        ("rechner", "🧮 Taschenrechner"),
        ("qr", "▦ QR-Code"),
        ("gluecksrad", "🎡 Glücksrad"),
    };

    /// <summary>Werkzeuge für das Menü und die Übersicht (ohne die mit eigenem Reiter).</summary>
    public static IEnumerable<Werkzeug> ImMenue => Alle.Where(w => !EigeneReiter.Any(r => r.Slug == w.Slug));

    [BindProperty(SupportsGet = true)]
    public string? Tool { get; set; }

    public Werkzeug? Aktuell { get; set; }

    public IActionResult OnGet()
    {
        if (string.IsNullOrEmpty(Tool))
            return Page();
        Aktuell = Alle.FirstOrDefault(w => w.Slug == Tool);
        return Aktuell is null ? NotFound() : Page();
    }
}
