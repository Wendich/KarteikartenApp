namespace Karteikarten_WebApp.Services;

/// <summary>
/// PhotoCraft: die Bildbearbeitung von Hand im Reiter „✏️ Bild bearbeiten“.
///
/// Dasselbe Muster wie openDAW: ausgeliefert wird ein fertiger Build aus einem Ordner außerhalb
/// des Projekts (standardmäßig ~/.local/share/blueprinthub/photocraft/app), geholt mit
/// deploy/photocraft/einrichten.sh. Dieses Programm liefert ihn nur aus.
///
/// Warum PhotoCraft und nicht miniPaint: Es ist der einzige selbst hostbare Browser-Editor mit
/// echten Reparaturwerkzeugen (Bereichsreparatur-Pinsel, Reparaturpinsel, Ausbessern,
/// Inhaltsbasiert verschieben). Dazu öffnet und speichert es PSD. Lizenz: MIT oder Apache-2.0
/// nach Wahl – es gibt also keine Pflicht zur Offenlegung wie bei openDAW (AGPL); die
/// Lizenztexte müssen aber mitgeliefert werden, deshalb <see cref="LizenzDatei"/>.
///
/// Zwei Dinge waren beim Bau dieser Seite nicht aus der Projektdokumentation zu klären und
/// müssen am fertigen Build geprüft werden:
/// 1. ob die Browser-Fassung Dateien vom Rechner laden und speichern kann,
/// 2. ob sie ohne WebGPU startet (das Projekt nennt nur „wgpu … WebGPU“).
/// Die Kopfzeilen hier sind so gesetzt, dass beide Fälle funktionieren.
/// </summary>
public static class PhotoCraftDienst
{
    /// <summary>Alles unter diesem Pfad gehört zu PhotoCraft.</summary>
    public const string Pfad = "/bildbearbeiten";

    /// <summary>Unter diesem Pfad liegen die gebauten Dateien der Anwendung selbst.</summary>
    public const string AppPfad = "/bildbearbeiten/app";

    /// <summary>Ordner mit „app/“ (Build) und den Lizenztexten. Einstellbar über PhotoCraft:Ordner.</summary>
    public static string Ordner(IConfiguration einstellungen)
        => einstellungen["PhotoCraft:Ordner"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "photocraft");

    /// <summary>Der Build der Anwendung (Inhalt von photocraft-web-&lt;Version&gt;.zip).</summary>
    public static string AppOrdner(IConfiguration einstellungen) => Path.Combine(Ordner(einstellungen), "app");

    /// <summary>Die Lizenztexte. MIT und Apache verlangen, dass sie mitgeliefert werden.</summary>
    public static string LizenzDatei(IConfiguration einstellungen)
        => Path.Combine(Ordner(einstellungen), "lizenz.txt");

    /// <summary>true, wenn der Build auf diesem Server liegt.</summary>
    public static bool Verfuegbar(IConfiguration einstellungen)
        => File.Exists(Path.Combine(AppOrdner(einstellungen), "index.html"));

    /// <summary>
    /// Isolations-Kopfzeilen. PhotoCraft ist in Rust geschrieben und übersetzt nach WebAssembly;
    /// sobald es mit mehreren Fäden rechnet, braucht es SharedArrayBuffer, und den gibt der
    /// Browser nur auf einer cross-origin-isolierten Seite frei. Ob dieser Build sie braucht,
    /// ist nicht dokumentiert – mit den Kopfzeilen läuft er in beiden Fällen.
    ///
    /// Die Rahmenseite muss sie ebenfalls tragen, sonst ist der iframe darin nicht isoliert.
    /// Deshalb setzt die Middleware in Program.cs sie für alles unter /bildbearbeiten.
    /// </summary>
    /// <summary>
    /// Die Kopfzeilen, die PhotoCraft laut seiner HOSTING.md braucht.
    ///
    /// Ausdruecklich KEINE Isolations-Kopfzeilen (COOP/COEP) – anders als bei openDAW.
    /// PhotoCraft benutzt keinen SharedArrayBuffer und braucht sie nicht; wer sie trotzdem
    /// setzt, handelt sich nur zusaetzliche CORP-Pflichten fuer jede Datei ein.
    ///
    /// Zwischenspeicher: Dateien mit Pruefsumme im Namen duerfen ewig liegen bleiben,
    /// index.html, photocraft-web.js und parts.txt behalten ihre Namen und muessen jedes Mal
    /// neu erfragt werden – sonst bekommt der Besucher nach einem Update eine Mischung aus
    /// alten und neuen Teilen.
    /// </summary>
    public static void KopfzeilenSetzen(HttpResponse antwort, string? pfad = null)
    {
        antwort.Headers["X-Content-Type-Options"] = "nosniff";

        var name = pfad is null ? "" : Path.GetFileName(pfad);
        var immerNeu = name is "index.html" or "photocraft-web.js" or "parts.txt";
        antwort.Headers["Cache-Control"] = immerNeu
            ? "no-cache"
            : "public, max-age=31536000, immutable";
    }
}
