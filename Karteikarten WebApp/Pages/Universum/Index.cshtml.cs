using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Universum;

/// <summary>
/// „🌌 Universum“: eine Linksammlung – gute Software, die nichts kostet.
///
/// Zwei Teile: oben Werkzeuge, die im Browser laufen (allen voran Photopea), unten Programme
/// zum Einrichten des eigenen Rechners (allen voran LibreOffice).
///
/// Bewusst nur Verweise, nichts Eingebettetes: Beim Einbetten fremder Seiten flösse die
/// IP-Adresse jedes Besuchers schon beim Aufruf zum fremden Anbieter, und unsere
/// Sicherheitsregel (CSP) müsste aufgeweicht werden. Ein Link tut das alles nicht.
/// Dieselbe Regel gilt im Reiter „Nachrichten“.
/// </summary>
public class IndexModel : PageModel
{
    /// <summary>Ein Eintrag der Sammlung.</summary>
    /// <param name="Name">Wie das Programm heißt.</param>
    /// <param name="Zweck">Wofür man es nimmt, in einem Satz.</param>
    /// <param name="Adresse">Offizielle Seite – nie ein Weiterverteiler.</param>
    /// <param name="Lizenz">Lizenz bzw. „quelloffen“/„kostenlos“.</param>
    /// <param name="Hinweis">Was man vorher wissen sollte (darf leer sein).</param>
    public sealed record Eintrag(string Name, string Zweck, string Adresse, string Lizenz, string Hinweis = "");

    /// <summary>
    /// Läuft im Browser, nichts zu installieren. Photopea steht oben, weil es als einziges
    /// Werkzeug seiner Art kostenlos, ohne Konto und ohne Hochladen arbeitet.
    /// </summary>
    public static readonly IReadOnlyList<Eintrag> ImBrowser =
    [
        new("Photopea", "Bildbearbeitung wie Photoshop: Ebenen, Masken, Reparaturpinsel, PSD öffnen und speichern.",
            "https://www.photopea.com/", "kostenlos, nicht quelloffen",
            "Kein Konto nötig. Die Bilder bleiben auf deinem Rechner – der Anbieter schreibt: „never leave your device“. Nur die KI-Knöpfe rechnen auswärts."),
        new("Pascal Editor", "Gebäude planen wie mit Revit oder ArchiCAD – im Browser, für Fachleute.",
            "https://editor.pascal.app/", "MIT",
            "Braucht einen Browser mit WebGPU (Chrome, Edge, neuere Safari)."),
        new("3D New Era AI", "Wohnung einrichten in 2D und 3D, mit Möbeln in echten Maßen.",
            "https://3dneweraai.com/app/", "MIT / Apache-2.0",
            "Öffnet auch Dateien von Sweet Home 3D."),
        new("OpenCalque", "Grundrisse zeichnen wie in einem Grafikprogramm, auf Deutsch.",
            "https://opencalque.com/", "MIT"),
        new("openPlan3D", "Grundriss-Editor mit Ausgabe als PDF, DXF und SVG.",
            "https://app.openplan3d.com/", "MIT", "Nur auf Englisch.")
    ];

    /// <summary>
    /// Zum Herunterladen und Einrichten auf dem eigenen Rechner. LibreOffice steht oben, weil es
    /// das ist, was die meisten zuerst brauchen.
    /// </summary>
    public static readonly IReadOnlyList<Eintrag> AufDemRechner =
    [
        new("LibreOffice", "Texte, Tabellen und Präsentationen. Öffnet und speichert auch Word, Excel und PowerPoint.",
            "https://de.libreoffice.org/", "MPL-2.0",
            "Der vollwertige Ersatz für Microsoft Office, ohne Abo."),
        new("GIMP", "Bildbearbeitung mit Ebenen, Masken und allen Reparaturwerkzeugen.",
            "https://www.gimp.org/", "GPL-3.0"),
        new("Krita", "Malen und Zeichnen – dafür deutlich besser als GIMP.",
            "https://krita.org/de/", "GPL-3.0"),
        new("Inkscape", "Vektorgrafik für Logos, Schilder und alles, was verlustfrei größer werden soll.",
            "https://inkscape.org/de/", "GPL-3.0"),
        new("darktable", "Fotos aus der Kamera entwickeln (RAW) und verwalten.",
            "https://www.darktable.org/", "GPL-3.0"),
        new("Sweet Home 3D", "Wohnung zeichnen und einrichten, mit großer Möbelsammlung.",
            "https://www.sweethome3d.com/de/", "GPL",
            "Zum Herunterladen deutlich schneller als jede Browser-Fassung."),
        new("VLC", "Spielt praktisch jedes Video und jede Tonaufnahme ab.",
            "https://www.videolan.org/vlc/index.de.html", "GPL-2.0"),
        new("Audacity", "Tonaufnahmen schneiden und säubern.",
            "https://www.audacityteam.org/", "GPL-2.0"),
        new("Thunderbird", "E-Mail, Kalender und Adressbuch auf dem eigenen Rechner.",
            "https://www.thunderbird.net/de/", "MPL-2.0"),
        new("Firefox", "Browser, der niemandem gehört, der Werbung verkauft.",
            "https://www.mozilla.org/de/firefox/new/", "MPL-2.0"),
        new("KeePassXC", "Passwörter sicher verwahren – auf dem eigenen Rechner, ohne Wolke.",
            "https://keepassxc.org/", "GPL-3.0"),
        new("7-Zip", "Archive packen und auspacken, auch ZIP, RAR und TAR.",
            "https://www.7-zip.de/", "LGPL-2.1"),
        new("Blender", "3D-Modellieren, Animation und Videoschnitt.",
            "https://www.blender.org/", "GPL-3.0",
            "Mächtig, aber mit steiler Lernkurve."),
        new("FreeCAD", "Technisches Konstruieren, auch für den 3D-Druck.",
            "https://www.freecad.org/", "LGPL-2.1")
    ];

    public void OnGet() { }
}
