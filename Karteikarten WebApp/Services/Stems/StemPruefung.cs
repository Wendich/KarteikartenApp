using System.Diagnostics;

namespace Karteikarten_WebApp.Services.Stems;

/// <summary>
/// Prüft hochgeladene Dateien, bevor sie an die Trennung gehen. Geprüft wird der Inhalt,
/// nicht die Endung: erst die Kopfbytes (Magic Bytes), dann mit ffprobe, ob wirklich eine
/// Tonspur drin ist und wie lang sie ist. Eine umbenannte Programmdatei fällt hier durch.
/// </summary>
public static class StemPruefung
{
    /// <summary>Erlaubte Endungen (nur zur Vorauswahl im Dateidialog und als erste Hürde).</summary>
    public static readonly string[] Endungen = [".wav", ".mp3", ".flac", ".m4a", ".mp4", ".ogg", ".opus", ".aac", ".wma", ".aiff", ".aif"];

    /// <summary>Was der Dateidialog im Browser anbietet.</summary>
    public const string Dateidialog = "audio/*,video/mp4," + ".wav,.mp3,.flac,.m4a,.mp4,.ogg,.opus,.aac,.wma,.aiff,.aif";

    public sealed record Ergebnis(bool Gut, string Fehler = "", double Sekunden = 0);

    /// <summary>Sagt, ob die Kopfbytes zu einer bekannten Ton- oder Videohülle passen.</summary>
    public static bool KopfPasst(ReadOnlySpan<byte> kopf)
    {
        if (kopf.Length < 12) return false;
        static bool Ist(ReadOnlySpan<byte> b, int ab, string text)
        {
            if (b.Length < ab + text.Length) return false;
            for (var i = 0; i < text.Length; i++)
                if (b[ab + i] != (byte)text[i]) return false;
            return true;
        }

        if (Ist(kopf, 0, "RIFF") && Ist(kopf, 8, "WAVE")) return true;   // WAV
        if (Ist(kopf, 0, "fLaC")) return true;                           // FLAC
        if (Ist(kopf, 0, "OggS")) return true;                           // Ogg/Opus
        if (Ist(kopf, 4, "ftyp")) return true;                           // MP4/M4A
        if (Ist(kopf, 0, "FORM") && (Ist(kopf, 8, "AIFF") || Ist(kopf, 8, "AIFC"))) return true;
        if (Ist(kopf, 0, "ID3")) return true;                            // MP3 mit Kennsatz
        if (kopf[0] == 0xFF && (kopf[1] & 0xE0) == 0xE0) return true;    // MP3/AAC-Rahmen
        if (kopf[0] == 0x30 && kopf[1] == 0x26 && kopf[2] == 0xB2 && kopf[3] == 0x75) return true; // ASF/WMA
        return false;
    }

    /// <summary>
    /// Fragt ffprobe, ob die Datei eine Tonspur enthält, und wie lang sie ist.
    /// Der Dateipfad ist immer ein selbst erzeugter Name – nie etwas, das der Nutzer bestimmt.
    /// </summary>
    public static async Task<Ergebnis> MitFfprobeAsync(string pfad, double hoechstdauer, CancellationToken abbruch)
    {
        var start = new ProcessStartInfo("/usr/bin/ffprobe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var wert in new[]
                 {
                     "-v", "error",
                     "-select_streams", "a:0",
                     "-show_entries", "stream=codec_type:format=duration",
                     "-of", "default=noprint_wrappers=1:nokey=0",
                     pfad
                 })
            start.ArgumentList.Add(wert);

        if (!File.Exists("/usr/bin/ffprobe"))
            return new Ergebnis(false, "Auf dem Server fehlt ffprobe. Bitte dem Betreiber Bescheid geben.");

        using var vorgang = Process.Start(start);
        if (vorgang is null)
            return new Ergebnis(false, "Die Datei konnte nicht geprüft werden.");

        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromSeconds(30));
        var ausgabe = await vorgang.StandardOutput.ReadToEndAsync(frist.Token);
        try
        {
            await vorgang.WaitForExitAsync(frist.Token);
        }
        catch (OperationCanceledException)
        {
            try { vorgang.Kill(true); } catch { /* schon beendet */ }
            return new Ergebnis(false, "Die Prüfung der Datei hat zu lange gedauert.");
        }

        if (vorgang.ExitCode != 0 || !ausgabe.Contains("codec_type=audio", StringComparison.Ordinal))
            return new Ergebnis(false, "In dieser Datei steckt keine Tonspur, die der Server lesen kann.");

        var dauer = 0.0;
        foreach (var zeile in ausgabe.Split('\n'))
        {
            if (!zeile.StartsWith("duration=", StringComparison.Ordinal)) continue;
            if (double.TryParse(zeile[9..].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var wert))
                dauer = wert;
        }
        if (dauer <= 0)
            return new Ergebnis(false, "Die Länge der Datei ließ sich nicht bestimmen.");
        if (dauer > hoechstdauer)
            return new Ergebnis(false,
                $"Das Stück ist {TimeSpan.FromSeconds(dauer):mm\\:ss} lang – erlaubt sind " +
                $"{TimeSpan.FromSeconds(hoechstdauer):mm\\:ss}.");

        return new Ergebnis(true, "", dauer);
    }
}
