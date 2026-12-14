// ### AUSBAUSTAND 2026-10-24-A ###
namespace Karteikarten_WebApp.Services;

/// <summary>
/// Speichert Bilder für Karteikarten unterhalb von <c>wwwroot/uploads/karten</c>.
/// Es werden zwei Wege unterstützt: Datei-Upload aus dem Formular und das
/// Herunterladen einer Bild-URL (z. B. aus einer CSV-Datei).
/// Zurückgegeben wird immer der Web-Pfad, z. B. <c>/uploads/karten/abc.jpg</c>.
/// </summary>
public static class BildSpeicher
{
    /// <summary>Unterordner in wwwroot, in dem die Bilder liegen.</summary>
    public const string Unterordner = "uploads/karten";

    /// <summary>Maximale Größe eines Bildes (5 MB).</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>Erlaubte Dateiendungen – bewusst ohne SVG (kann aktive Inhalte enthalten).</summary>
    private static readonly string[] ErlaubteEndungen = { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp" };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Für die Anzeige im Formular („erlaubt sind …“).</summary>
    public static string ErlaubteEndungenText => string.Join(", ", ErlaubteEndungen);

    /// <summary>accept-Attribut für das Datei-Feld im Formular.</summary>
    public static string AcceptAttribut => string.Join(",", ErlaubteEndungen) + ",image/*";

    /// <summary>
    /// Speichert eine hochgeladene Bilddatei. Liefert den Web-Pfad oder null,
    /// wenn keine Datei gewählt wurde. Bei ungültigen Dateien wird eine
    /// <see cref="InvalidOperationException"/> mit verständlichem Text geworfen.
    /// </summary>
    public static async Task<string?> SpeichereUploadAsync(IFormFile? datei, IWebHostEnvironment umgebung)
    {
        if (datei is null || datei.Length == 0)
            return null;

        if (datei.Length > MaxBytes)
            throw new InvalidOperationException($"Das Bild „{datei.FileName}“ ist zu groß (max. {MaxBytes / (1024 * 1024)} MB).");

        var endung = Path.GetExtension(datei.FileName).ToLowerInvariant();
        if (!ErlaubteEndungen.Contains(endung))
            throw new InvalidOperationException($"Das Dateiformat „{endung}“ wird nicht unterstützt. Erlaubt sind: {ErlaubteEndungenText}.");

        var (vollerPfad, webPfad) = NeuerDateiName(endung, umgebung);
        await using (var ziel = File.Create(vollerPfad))
        {
            await datei.CopyToAsync(ziel);
        }

        return webPfad;
    }

    /// <summary>
    /// Speichert ein Bild, das der Browser bereits auf Karteikartenformat (3:2)
    /// gebracht hat. Erwartet eine Daten-URL der Form
    /// <c>data:image/jpeg;base64,…</c> aus dem versteckten Formularfeld.
    /// Liefert den Web-Pfad oder null, wenn nichts übergeben wurde bzw. die
    /// Daten-URL unbrauchbar ist.
    /// </summary>
    public static async Task<string?> SpeichereDatenUrlAsync(string? datenUrl, IWebHostEnvironment umgebung)
    {
        if (string.IsNullOrWhiteSpace(datenUrl))
            return null;

        const string praefix = "data:";
        if (!datenUrl.StartsWith(praefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var komma = datenUrl.IndexOf(',');
        if (komma < 0)
            return null;

        // Kopf sieht so aus: "image/jpeg;base64"
        var kopf = datenUrl[praefix.Length..komma];
        if (!kopf.Contains("base64", StringComparison.OrdinalIgnoreCase))
            return null;

        var medienTyp = kopf.Split(';')[0].Trim().ToLowerInvariant();
        var endung = EndungAus(medienTyp, "");
        if (endung is null)
            return null;

        byte[] inhalt;
        try
        {
            inhalt = Convert.FromBase64String(datenUrl[(komma + 1)..]);
        }
        catch (FormatException)
        {
            return null;   // beschädigte Daten-URL – dann greift der normale Upload
        }

        if (inhalt.Length == 0)
            return null;
        if (inhalt.LongLength > MaxBytes)
            throw new InvalidOperationException($"Das zugeschnittene Bild ist zu groß (max. {MaxBytes / (1024 * 1024)} MB).");

        var (vollerPfad, webPfad) = NeuerDateiName(endung, umgebung);
        await File.WriteAllBytesAsync(vollerPfad, inhalt);
        return webPfad;
    }

    /// <summary>
    /// Speichert ein Bild, das schon als Bytefolge vorliegt – z. B. aus einem Anki-Paket, in
    /// dem die Bilder im Archiv liegen. Die Endung kommt aus dem mitgelieferten Dateinamen;
    /// passt sie nicht zu den erlaubten Formaten, wird nichts gespeichert (null).
    /// </summary>
    public static async Task<string?> SpeichereDatenAsync(Stream quelle, string herkunftsName,
        IWebHostEnvironment umgebung, CancellationToken abbruch = default)
    {
        var endung = Path.GetExtension(herkunftsName).ToLowerInvariant();
        if (!ErlaubteEndungen.Contains(endung))
            return null;

        var (vollerPfad, webPfad) = NeuerDateiName(endung, umgebung);
        try
        {
            await using (var ziel = File.Create(vollerPfad))
            {
                // Mitzählen: Ein Archiv kann beim Auspacken viel größer werden, als es aussieht.
                var puffer = new byte[81920];
                long gesamt = 0;
                int gelesen;
                while ((gelesen = await quelle.ReadAsync(puffer, abbruch)) > 0)
                {
                    gesamt += gelesen;
                    if (gesamt > MaxBytes)
                    {
                        ziel.Close();
                        File.Delete(vollerPfad);
                        return null;
                    }
                    await ziel.WriteAsync(puffer.AsMemory(0, gelesen), abbruch);
                }
            }
            return webPfad;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(vollerPfad); } catch { /* war vielleicht nie da */ }
            return null;
        }
    }

    /// <summary>
    /// Lädt ein Bild von einer http(s)-Adresse herunter und speichert es lokal.
    /// Liefert den Web-Pfad oder null, wenn die Adresse leer/ungültig ist oder
    /// der Download fehlschlägt (der Import soll daran nicht scheitern).
    /// Ist bereits ein lokaler Pfad angegeben (/uploads/...), wird er übernommen.
    /// </summary>
    public static async Task<string?> LadeVonUrlAsync(string? url, IWebHostEnvironment umgebung)
    {
        url = url?.Trim();
        if (string.IsNullOrWhiteSpace(url))
            return null;

        // Bereits ein lokaler Pfad aus einem früheren Export dieser App?
        if (url.StartsWith("/" + Unterordner, StringComparison.OrdinalIgnoreCase))
            return ExistiertLokal(url, umgebung) ? url : null;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var adresse))
            return null;
        if (adresse.Scheme != Uri.UriSchemeHttp && adresse.Scheme != Uri.UriSchemeHttps)
            return null;

        // Verweist die Adresse auf einen eigenen Export dieser App? Dann lokal übernehmen.
        if (adresse.AbsolutePath.StartsWith("/" + Unterordner, StringComparison.OrdinalIgnoreCase)
            && ExistiertLokal(adresse.AbsolutePath, umgebung))
        {
            return adresse.AbsolutePath;
        }

        try
        {
            using var antwort = await Http.GetAsync(adresse, HttpCompletionOption.ResponseHeadersRead);
            if (!antwort.IsSuccessStatusCode)
                return null;

            var typ = antwort.Content.Headers.ContentType?.MediaType ?? "";
            if (!typ.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return null;

            if (antwort.Content.Headers.ContentLength is > MaxBytes)
                return null;

            var endung = EndungAus(typ, adresse.AbsolutePath);
            if (endung is null)
                return null;

            var (vollerPfad, webPfad) = NeuerDateiName(endung, umgebung);

            await using (var quelle = await antwort.Content.ReadAsStreamAsync())
            await using (var ziel = File.Create(vollerPfad))
            {
                // Mitzählen, damit auch ohne Content-Length nicht unbegrenzt geschrieben wird.
                var puffer = new byte[81920];
                long gesamt = 0;
                int gelesen;
                while ((gelesen = await quelle.ReadAsync(puffer)) > 0)
                {
                    gesamt += gelesen;
                    if (gesamt > MaxBytes)
                    {
                        ziel.Close();
                        File.Delete(vollerPfad);
                        return null;
                    }
                    await ziel.WriteAsync(puffer.AsMemory(0, gelesen));
                }
            }

            return webPfad;
        }
        catch
        {
            // Netzwerkfehler, Zeitüberschreitung, ungültige Adresse … – Karte wird dann ohne Bild angelegt.
            return null;
        }
    }

    /// <summary>Löscht ein gespeichertes Bild (still, falls es nicht mehr existiert).</summary>
    public static void Loeschen(string? webPfad, IWebHostEnvironment umgebung)
    {
        if (string.IsNullOrWhiteSpace(webPfad))
            return;

        // Nur eigene Dateien im Bilder-Ordner anfassen.
        if (!webPfad.StartsWith("/" + Unterordner, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var voll = VollerPfad(webPfad, umgebung);
            if (File.Exists(voll))
                File.Delete(voll);
        }
        catch
        {
            // Nicht löschbar (z. B. gesperrt) – kein Grund, die Aktion abzubrechen.
        }
    }

    /// <summary>Löscht mehrere Bilder auf einmal (z. B. beim Löschen eines Stapels).</summary>
    public static void LoescheAlle(IEnumerable<string?> webPfade, IWebHostEnvironment umgebung)
    {
        foreach (var pfad in webPfade)
            Loeschen(pfad, umgebung);
    }

    /// <summary>Baut einen eindeutigen Dateinamen und legt den Zielordner an.</summary>
    private static (string VollerPfad, string WebPfad) NeuerDateiName(string endung, IWebHostEnvironment umgebung)
    {
        var ordner = Path.Combine(WebRoot(umgebung), Unterordner.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(ordner);

        var name = Guid.NewGuid().ToString("N") + endung;
        return (Path.Combine(ordner, name), "/" + Unterordner + "/" + name);
    }

    private static bool ExistiertLokal(string webPfad, IWebHostEnvironment umgebung)
        => File.Exists(VollerPfad(webPfad, umgebung));

    private static string VollerPfad(string webPfad, IWebHostEnvironment umgebung)
    {
        var relativ = webPfad.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(WebRoot(umgebung), relativ);
    }

    private static string WebRoot(IWebHostEnvironment umgebung)
        => string.IsNullOrWhiteSpace(umgebung.WebRootPath)
            ? Path.Combine(umgebung.ContentRootPath, "wwwroot")
            : umgebung.WebRootPath;

    /// <summary>Ermittelt die Dateiendung aus dem MIME-Typ, ersatzweise aus der URL.</summary>
    private static string? EndungAus(string medienTyp, string pfad)
    {
        var ausTyp = medienTyp.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => ".jpg",
            "image/png" => ".png",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            "image/bmp" or "image/x-ms-bmp" => ".bmp",
            _ => null
        };
        if (ausTyp is not null)
            return ausTyp;

        var ausPfad = Path.GetExtension(pfad).ToLowerInvariant();
        return ErlaubteEndungen.Contains(ausPfad) ? ausPfad : null;
    }
}
