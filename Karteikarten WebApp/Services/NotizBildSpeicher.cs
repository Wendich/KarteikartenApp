using System.Security.Cryptography;
using System.Text;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Speichert Bilder, die in eine Notiz eingefügt werden, unter
/// <c>wwwroot/uploads/notizen/&lt;Konto&gt;/</c>. Anders als die PDFs liegen sie in wwwroot,
/// denn sie stehen mitten im Notiztext und müssen auch in geteilten Notizen laden.
/// Der Kontoordner ist eine Streuung (SHA-256) des Benutzernamens: so steht kein Name im
/// Dateipfad, und das Kontingent lässt sich je Konto über die Ordnergröße ermitteln.
/// </summary>
public static class NotizBildSpeicher
{
    /// <summary>Unterordner in wwwroot.</summary>
    public const string Unterordner = "uploads/notizen";

    /// <summary>Höchstgröße eines einzelnen Bildes.</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>Höchstgröße aller Notizbilder eines Kontos.</summary>
    public const long MaxGesamtBytes = 100L * 1024 * 1024;

    /// <summary>Erlaubte Endungen – bewusst ohne SVG, das kann aktive Inhalte tragen.</summary>
    private static readonly string[] ErlaubteEndungen = { ".png", ".jpg", ".jpeg", ".gif", ".webp" };

    public static string ErlaubteEndungenText => string.Join(", ", ErlaubteEndungen);

    /// <summary>accept-Attribut für das Dateifeld im Editor.</summary>
    public static string AcceptAttribut => string.Join(",", ErlaubteEndungen) + ",image/*";

    /// <summary>
    /// Prüft und speichert ein hochgeladenes Bild. Liefert den Web-Pfad
    /// (<c>/uploads/notizen/…/abc.png</c>). Wirft <see cref="InvalidOperationException"/>
    /// mit verständlichem Text, wenn etwas nicht passt.
    /// </summary>
    public static async Task<string> SpeichernAsync(IFormFile? datei, string benutzer, IWebHostEnvironment umgebung)
    {
        if (datei is null || datei.Length == 0)
            throw new InvalidOperationException("Bitte ein Bild auswählen.");
        if (datei.Length > MaxBytes)
            throw new InvalidOperationException($"Das Bild ist zu groß (höchstens {MaxBytes / (1024 * 1024)} MB).");

        var endung = Path.GetExtension(datei.FileName).ToLowerInvariant();
        if (endung == ".jpe") endung = ".jpg";
        if (!ErlaubteEndungen.Contains(endung))
            throw new InvalidOperationException($"Das Format „{endung}“ geht nicht. Erlaubt sind: {ErlaubteEndungenText}.");

        // Der Dateiname sagt nichts darüber aus, was wirklich drinsteht: deshalb den Kopf lesen.
        var kopf = new byte[16];
        int gelesen;
        await using (var lesen = datei.OpenReadStream())
            gelesen = await lesen.ReadAsync(kopf.AsMemory(0, kopf.Length));
        if (!IstBild(kopf.AsSpan(0, gelesen)))
            throw new InvalidOperationException("Die Datei ist kein gültiges Bild.");

        var ordner = KontoOrdner(benutzer, umgebung);
        if (Belegt(ordner) + datei.Length > MaxGesamtBytes)
            throw new InvalidOperationException(
                $"Dein Bildspeicher ist voll (höchstens {MaxGesamtBytes / (1024 * 1024)} MB). " +
                "Lösche zuerst Bilder aus alten Notizen.");

        Directory.CreateDirectory(ordner);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + endung;
        await using (var ziel = File.Create(Path.Combine(ordner, name)))
            await datei.CopyToAsync(ziel);

        return $"/{Unterordner}/{KontoKennung(benutzer)}/{name}";
    }

    /// <summary>Wie viele Bytes das Konto bereits belegt, und wie viel es darf.</summary>
    public static (long Belegt, long Gesamt) Speicherstand(string benutzer, IWebHostEnvironment umgebung)
        => (Belegt(KontoOrdner(benutzer, umgebung)), MaxGesamtBytes);

    /// <summary>Erkennt die erlaubten Formate an ihren ersten Bytes.</summary>
    private static bool IstBild(ReadOnlySpan<byte> kopf)
    {
        if (kopf.Length >= 8 && kopf[0] == 0x89 && kopf[1] == 0x50 && kopf[2] == 0x4E && kopf[3] == 0x47)
            return true;                                            // PNG
        if (kopf.Length >= 3 && kopf[0] == 0xFF && kopf[1] == 0xD8 && kopf[2] == 0xFF)
            return true;                                            // JPEG
        if (kopf.Length >= 6 && kopf[0] == (byte)'G' && kopf[1] == (byte)'I' && kopf[2] == (byte)'F')
            return true;                                            // GIF
        if (kopf.Length >= 12 && kopf[0] == (byte)'R' && kopf[1] == (byte)'I' && kopf[2] == (byte)'F' && kopf[3] == (byte)'F'
            && kopf[8] == (byte)'W' && kopf[9] == (byte)'E' && kopf[10] == (byte)'B' && kopf[11] == (byte)'P')
            return true;                                            // WEBP
        return false;
    }

    private static long Belegt(string ordner)
        => Directory.Exists(ordner)
            ? Directory.EnumerateFiles(ordner).Sum(f => new FileInfo(f).Length)
            : 0;

    /// <summary>Kurze, eindeutige Kennung des Kontos für den Ordnernamen.</summary>
    private static string KontoKennung(string benutzer)
    {
        var streuung = SHA256.HashData(Encoding.UTF8.GetBytes(benutzer ?? ""));
        return Convert.ToHexString(streuung)[..16].ToLowerInvariant();
    }

    private static string KontoOrdner(string benutzer, IWebHostEnvironment umgebung)
    {
        var wurzel = string.IsNullOrWhiteSpace(umgebung.WebRootPath)
            ? Path.Combine(umgebung.ContentRootPath, "wwwroot")
            : umgebung.WebRootPath;
        return Path.Combine(wurzel, "uploads", "notizen", KontoKennung(benutzer));
    }
}
