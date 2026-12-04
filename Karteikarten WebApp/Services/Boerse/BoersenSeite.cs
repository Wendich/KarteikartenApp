using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Liefert wwwroot/boerse/spiel/index.html mit Versionsnummern an den eigenen Dateien
/// (app.js → app.js?v=1a2b3c4d…). Cloudflare und Browser speichern .js/.css bis zu 4 Stunden;
/// mit der Versionsnummer gilt nach jedem Deploy jede geänderte Datei als neue Adresse.
/// </summary>
public static partial class BoersenSeite
{
    public const string Pfad = "/boerse/spiel/index.html";
    private static readonly object Sperre = new();
    private static (DateTime Stand, string Html)? _zwischen;

    [GeneratedRegex(@"(src|href)=""([A-Za-z0-9_\-]+\.(?:js|css|svg))""")]
    private static partial Regex Verweis();

    public static string Html(string webRoot)
    {
        var ordner = Path.Combine(webRoot, "boerse", "spiel");
        // Neu aufbauen, sobald sich irgendeine Datei im Ordner geändert hat
        var stand = Directory.EnumerateFiles(ordner).Max(File.GetLastWriteTimeUtc);
        lock (Sperre)
        {
            if (_zwischen is { } z && z.Stand == stand) return z.Html;
            var html = Verweis().Replace(File.ReadAllText(Path.Combine(ordner, "index.html")), m =>
            {
                var datei = Path.Combine(ordner, m.Groups[2].Value);
                if (!File.Exists(datei)) return m.Value;
                var kurz = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(datei)))[..12].ToLowerInvariant();
                return $"{m.Groups[1].Value}=\"{m.Groups[2].Value}?v={kurz}\"";
            });
            _zwischen = (stand, html);
            return html;
        }
    }
}
