using System.Text.RegularExpressions;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Speichert PDF-Dateien zu Notizen. Die Dateien liegen bewusst außerhalb von wwwroot
/// (Data/NotizPdf) und werden nur über Seiten-Handler mit Besitzer- bzw. Freigabeprüfung ausgeliefert.
/// </summary>
public static partial class PdfSpeicher
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const long MaxGesamtBytes = 200L * 1024 * 1024;

    [GeneratedRegex("^[0-9a-f]{32}\\.pdf$")]
    private static partial Regex DateinameRegex();

    private static string Ordner(IWebHostEnvironment umgebung)
    {
        var pfad = Path.Combine(umgebung.ContentRootPath, "Data", "NotizPdf");
        Directory.CreateDirectory(pfad);
        return pfad;
    }

    /// <summary>Vollständiger Pfad der Datei oder null, wenn der Name nicht dem erzeugten Muster entspricht.</summary>
    public static string? Pfad(string? datei, IWebHostEnvironment umgebung)
        => !string.IsNullOrEmpty(datei) && DateinameRegex().IsMatch(datei)
            ? Path.Combine(Ordner(umgebung), datei)
            : null;

    /// <summary>Prüft und speichert die hochgeladene PDF. Wirft <see cref="InvalidOperationException"/> mit verständlichem Text.</summary>
    public static async Task<(string Datei, string Name, long Groesse)> SpeichernAsync(
        IFormFile? datei, string benutzer, AppDbContext db, IWebHostEnvironment umgebung)
    {
        if (datei is null || datei.Length == 0)
            throw new InvalidOperationException("Bitte eine PDF-Datei auswählen.");
        if (datei.Length > MaxBytes)
            throw new InvalidOperationException($"Die PDF ist zu groß (max. {MaxBytes / (1024 * 1024)} MB).");
        if (!string.Equals(Path.GetExtension(datei.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Es sind nur Dateien im Format PDF erlaubt.");

        // Echte PDFs beginnen (ggf. nach wenigen Bytes Vorspann) mit „%PDF-“.
        var kopf = new byte[1024];
        int gelesen;
        await using (var lesen = datei.OpenReadStream())
            gelesen = await lesen.ReadAsync(kopf.AsMemory(0, kopf.Length));
        if (!System.Text.Encoding.Latin1.GetString(kopf, 0, gelesen).Contains("%PDF-", StringComparison.Ordinal))
            throw new InvalidOperationException("Die Datei ist keine gültige PDF.");

        var belegt = await db.Notizen.Where(n => n.UserId == benutzer).SumAsync(n => (long?)n.PdfGroesse) ?? 0;
        if (belegt + datei.Length > MaxGesamtBytes)
            throw new InvalidOperationException($"Dein PDF-Speicher ist voll (max. {MaxGesamtBytes / (1024 * 1024)} MB). Lösche zuerst alte PDFs.");

        var name = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ".pdf";
        await using (var ziel = File.Create(Path.Combine(Ordner(umgebung), name)))
            await datei.CopyToAsync(ziel);

        return (name, AnzeigeName(datei.FileName), datei.Length);
    }

    /// <summary>Legt eine eigene Kopie der Datei an (für kopierte Notizen). Null, wenn die Quelle fehlt.</summary>
    public static string? Kopieren(string? datei, IWebHostEnvironment umgebung)
    {
        var quelle = Pfad(datei, umgebung);
        if (quelle is null || !File.Exists(quelle))
            return null;
        var name = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ".pdf";
        File.Copy(quelle, Path.Combine(Ordner(umgebung), name));
        return name;
    }

    public static void Loeschen(string? datei, IWebHostEnvironment umgebung)
    {
        try
        {
            var pfad = Pfad(datei, umgebung);
            if (pfad is not null && File.Exists(pfad))
                File.Delete(pfad);
        }
        catch (IOException)
        {
            // Eine nicht löschbare Datei soll das Löschen der Notiz nicht verhindern.
        }
    }

    public static void LoescheAlle(IEnumerable<string?> dateien, IWebHostEnvironment umgebung)
    {
        foreach (var d in dateien)
            Loeschen(d, umgebung);
    }

    /// <summary>Lesbare Größe, z. B. „85 KB“ oder „2,4 MB“.</summary>
    public static string GroesseText(long bytes)
        => bytes >= 1024 * 1024 ? (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB" : Math.Max(1, bytes / 1024) + " KB";

    /// <summary>Dateiname ohne Pfad und Steuerzeichen, auf sinnvolle Länge gekürzt.</summary>
    public static string AnzeigeName(string? name)
    {
        var n = Path.GetFileName((name ?? "").Replace('\\', '/'));
        n = new string(n.Where(c => !char.IsControl(c) && c != '"').ToArray()).Trim();
        if (n.Length > 120)
            n = n[..116] + ".pdf";
        return string.IsNullOrWhiteSpace(n) ? "dokument.pdf" : n;
    }

    /// <summary>
    /// Setzt die Sicherheits-Header für die Auslieferung (Einbettung nur auf der eigenen Seite, kein Zwischenspeichern)
    /// und liefert den Dateipfad, oder null, wenn die Datei fehlt.
    /// </summary>
    public static string? AuslieferungVorbereiten(Notiz notiz, IWebHostEnvironment umgebung, HttpResponse antwort)
    {
        var pfad = Pfad(notiz.PdfDatei, umgebung);
        if (pfad is null || !File.Exists(pfad))
            return null;

        antwort.Headers["X-Frame-Options"] = "SAMEORIGIN";
        antwort.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'self'";
        antwort.Headers["X-Content-Type-Options"] = "nosniff";
        antwort.Headers["Cache-Control"] = "no-store";
        return pfad;
    }
}
