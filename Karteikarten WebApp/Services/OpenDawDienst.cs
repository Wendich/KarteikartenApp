namespace Karteikarten_WebApp.Services;

/// <summary>
/// openDAW: die selbst gehostete Musikwerkstatt im Reiter „openDAW“.
///
/// Ausgeliefert werden fertig gebaute, statische Dateien aus einem Ordner außerhalb des
/// Projekts (standardmäßig ~/.local/share/blueprinthub/opendaw). Gebaut wird mit
/// deploy/opendaw/einrichten.sh; dieses Programm liefert sie nur aus.
///
/// Zwei Dinge sind dabei zwingend:
/// 1. openDAW braucht SharedArrayBuffer. Den gibt der Browser nur auf einer
///    „cross-origin-isolierten“ Seite frei – dafür müssen auf JEDER Antwort unter /daw
///    die drei Kopfzeilen COOP/COEP/CORP stehen (<see cref="KopfzeilenSetzen"/>).
/// 2. openDAW steht unter AGPL-3.0: wer es über das Netz benutzt, muss den Quelltext
///    angeboten bekommen – auch unsere Änderungen. Deshalb liegt neben den Dateien ein
///    Quellpaket, das die Seite zum Herunterladen anbietet (<see cref="QuellPaket"/>).
/// </summary>
public static class OpenDawDienst
{
    /// <summary>Alles unter diesem Pfad gehört zu openDAW.</summary>
    public const string Pfad = "/daw";

    /// <summary>Unter diesem Pfad liegen die gebauten Dateien der Anwendung selbst.</summary>
    public const string AppPfad = "/daw/app";

    /// <summary>
    /// Die Handbücher von openDAW. Der Pfad ist nicht frei gewählt: openDAW verweist an
    /// hunderten Stellen fest auf „/manuals/…“ (Fragezeichen im Kopf, Gerätemenüs, Hinweise
    /// in der Fußzeile). Liegen die Handbücher hier, stimmen all diese Verweise von selbst.
    /// </summary>
    public const string HandbuchPfad = "/manuals";

    /// <summary>Ordner mit „app/“ (Build) und dem Quellpaket. Einstellbar über OpenDaw:Ordner.</summary>
    public static string Ordner(IConfiguration einstellungen)
        => einstellungen["OpenDaw:Ordner"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "opendaw");

    /// <summary>Der Build der Anwendung.</summary>
    public static string AppOrdner(IConfiguration einstellungen) => Path.Combine(Ordner(einstellungen), "app");

    /// <summary>Die gebauten Handbücher (eigene kleine Anwendung im openDAW-Quelltext).</summary>
    public static string HandbuchOrdner(IConfiguration einstellungen) => Path.Combine(Ordner(einstellungen), "manuals");

    /// <summary>Das Quellpaket für die AGPL (kann fehlen, dann verweist die Seite nur auf GitHub).</summary>
    public static string QuellPaket(IConfiguration einstellungen)
        => Path.Combine(Ordner(einstellungen), "quelltext.tar.gz");

    /// <summary>true, wenn der Build auf diesem Server liegt.</summary>
    public static bool Verfuegbar(IConfiguration einstellungen)
        => File.Exists(Path.Combine(AppOrdner(einstellungen), "index.html"));

    /// <summary>true, wenn die Handbücher auf diesem Server liegen.</summary>
    public static bool HandbuecherDa(IConfiguration einstellungen)
        => File.Exists(Path.Combine(HandbuchOrdner(einstellungen), "index.html"));

    /// <summary>
    /// Die drei Kopfzeilen, ohne die openDAW nicht startet. Sie müssen auf jeder Antwort
    /// unter /daw stehen – auch auf der Seite, die den Rahmen enthält, sonst ist der Rahmen
    /// nicht isoliert und die Audio-Engine bleibt stumm.
    /// </summary>
    public static void KopfzeilenSetzen(HttpResponse antwort)
    {
        antwort.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
        antwort.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        antwort.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
    }
}
