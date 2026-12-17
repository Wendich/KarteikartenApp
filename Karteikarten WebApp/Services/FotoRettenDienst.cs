using System.Text.Json;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// „Foto retten“ (Reiter 🖼️): automatische Bildrestaurierung – Kratzer entfernen, vergrößern,
/// einfärben, Gesichter schärfen.
///
/// Der entscheidende Unterschied zu allen fremden Diensten: Es wird NICHTS hochgeladen.
/// Die Modelle (ONNX) und die Laufzeit (onnxruntime-web) liegen auf unserem Server, gerechnet
/// wird im Browser des Besuchers. Darum gibt es hier auch keine Warteschlange, keine
/// Kernbegrenzung und keine Grenze für gleichzeitige Nutzer – der Server liefert nur Dateien.
///
/// Die Dateien liegen außerhalb des Projekts (nicht in Git, zusammen einige hundert MB) und
/// werden mit deploy/fotoretten/einrichten.sh geholt. Fehlen sie, zeigt die Seite einen
/// Hinweis statt einer Fehlermeldung – genau wie bei openDAW.
/// </summary>
public static class FotoRettenDienst
{
    /// <summary>Die Seite selbst.</summary>
    public const string Pfad = "/fotoretten";

    /// <summary>Darunter liegen Laufzeit und Modelle (statische Dateien).</summary>
    public const string DateiPfad = "/fotoretten/dateien";

    /// <summary>Ordner mit „laufzeit/“, „modelle/“ und „modelle.json“. Einstellbar über FotoRetten:Ordner.</summary>
    public static string Ordner(IConfiguration einstellungen)
        => einstellungen["FotoRetten:Ordner"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "fotoretten");

    /// <summary>onnxruntime-web: ort.min.js und die zugehörigen .wasm-Dateien.</summary>
    public static string LaufzeitOrdner(IConfiguration einstellungen) => Path.Combine(Ordner(einstellungen), "laufzeit");

    /// <summary>Die .onnx-Dateien.</summary>
    public static string ModellOrdner(IConfiguration einstellungen) => Path.Combine(Ordner(einstellungen), "modelle");

    /// <summary>Beschreibt, welche Modelle da sind und wie sie zu füttern sind (schreibt das Einrichtskript).</summary>
    public static string ModellListe(IConfiguration einstellungen) => Path.Combine(Ordner(einstellungen), "modelle.json");

    /// <summary>
    /// true, wenn die Laufzeit auf diesem Server liegt. Ohne sie gibt es keine KI-Schritte.
    ///
    /// Achtung: Die handfesten Werkzeuge (drehen, zuschneiden, Tonwerte, Weißabgleich,
    /// schärfen) brauchen sie NICHT – die rechnet der Browser selbst und sie sind immer da.
    /// </summary>
    public static bool Verfuegbar(IConfiguration einstellungen)
        => File.Exists(Path.Combine(LaufzeitOrdner(einstellungen), "ort.min.js"));

    /// <summary>
    /// true, wenn opencv.js eingerichtet ist (13 MB). Davon hängen „gerade rücken“,
    /// „lokaler Kontrast“ und „Staub entfernen“ ab – reine Rechnung, kein Modell.
    /// </summary>
    public static bool OpenCvDa(IConfiguration einstellungen)
        => File.Exists(Path.Combine(Ordner(einstellungen), "opencv", "opencv.js"));

    /// <summary>
    /// true, wenn Upscaler.js mit TensorFlow und dem ESRGAN-slim-Modell daliegt (2,4 MB):
    /// die zurückhaltende Vergrößerung neben Real-ESRGAN.
    /// </summary>
    /// <summary>
    /// true, wenn SlimSAM und transformers.js daliegen (14 MB): „Gegenstand antippen und
    /// entfernen“. Braucht zusätzlich das Füllmodell aus dem Kratzer-Schritt.
    /// </summary>
    public static bool SamDa(IConfiguration einstellungen)
        => File.Exists(Path.Combine(Ordner(einstellungen), "transformers", "transformers.min.js"))
           && File.Exists(Path.Combine(Ordner(einstellungen), "transformers", "Xenova",
               "slimsam-77-uniform", "onnx", "vision_encoder_quantized.onnx"));

    /// <summary>
    /// true, wenn wasm-vips daliegt (5 MB): öffnet TIFF, HEIC und AVIF, die der Browser
    /// selbst nicht kann. Wird erst geladen, wenn wirklich so eine Datei kommt.
    /// </summary>
    public static bool VipsDa(IConfiguration einstellungen)
        => File.Exists(Path.Combine(Ordner(einstellungen), "vips", "vips.js"));

    public static bool UpscalerDa(IConfiguration einstellungen)
        => File.Exists(Path.Combine(Ordner(einstellungen), "upscaler", "upscaler.min.js"))
           && File.Exists(Path.Combine(Ordner(einstellungen), "upscaler", "x4", "model.json"));

    /// <summary>
    /// Ein Arbeitsschritt auf der Seite. „Schluessel“ ist der feste Name, an dem Seite und
    /// JavaScript den Schritt erkennen; alles andere steht zur Anzeige da.
    /// </summary>
    public sealed record Schritt(
        string Schluessel,
        string Knopf,
        string Beschreibung,
        string Modell,
        string Lizenz,
        string Quelle);

    /// <summary>
    /// Die fuenf Schritte, die die Seite anbietet, in der Reihenfolge, in der sie sinnvoll sind.
    ///
    /// Alle Lizenzen sind bewusst freizügig (MIT, BSD, Apache). Zwei bekannte Modelle fehlen
    /// hier mit Absicht: GFPGAN (hängt an der NVIDIA-Lizenz, nur nicht kommerziell) und
    /// CodeFormer (S-Lab-Lizenz, ausdrücklich nur nicht kommerziell). RestoreFormer++ macht
    /// dasselbe unter Apache-2.0.
    /// </summary>
    public static readonly IReadOnlyList<Schritt> Schritte =
    [
        new("kratzer", "🩹 Kratzer entfernen",
            "Findet Risse und Kratzer und füllt sie mit passender Umgebung auf.",
            // Zwei Modelle hintereinander: erst erkennen, dann fuellen. Beide MIT.
            "Microsoft-Kratzererkennung + MI-GAN", "MIT",
            "https://github.com/Picsart-AI-Research/MI-GAN"),
        new("rauschen", "✨ Rauschen mindern",
            "Nimmt Körnung und Scanner-Rauschen heraus, ohne die Kanten weichzuzeichnen.",
            "SCUNet", "Apache-2.0", "https://github.com/cszn/SCUNet"),
        new("vergroessern", "🔍 Vergrößern",
            "Rechnet das Bild auf die vierfache Kantenlänge hoch – für Druck oder Ausschnitte.",
            "Real-ESRGAN", "BSD-3-Clause", "https://github.com/xinntao/Real-ESRGAN"),
        new("gesichter", "🙂 Gesichter schärfen",
            "Stellt verwaschene Gesichter wieder her. Achtung: erfindet dabei Einzelheiten.",
            "RestoreFormer++", "Apache-2.0", "https://github.com/wzhouxiff/RestoreFormerPlusPlus"),
        new("einfaerben", "🎨 Einfärben",
            "Gibt einem Schwarzweißbild Farbe. Die Farben sind geraten, nicht überliefert.",
            "DDColor", "Apache-2.0", "https://github.com/piddnad/DDColor")
    ];

    /// <summary>
    /// Welche Schritte auf diesem Server wirklich benutzbar sind: Das Einrichtskript legt
    /// modelle.json an und trägt dort je Schritt die Datei ein. Fehlt die Datei, fehlt der Knopf.
    /// </summary>
    public static IReadOnlySet<string> VorhandeneSchritte(IConfiguration einstellungen)
    {
        var liste = ModellListe(einstellungen);
        if (!File.Exists(liste)) return new HashSet<string>();
        try
        {
            using var strom = File.OpenRead(liste);
            using var dokument = JsonDocument.Parse(strom);
            if (!dokument.RootElement.TryGetProperty("schritte", out var schritte)
                || schritte.ValueKind != JsonValueKind.Object)
                return new HashSet<string>();

            var ordner = ModellOrdner(einstellungen);
            var da = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var eintrag in schritte.EnumerateObject())
            {
                // Ein Schritt zählt nur, wenn jede genannte Datei auch wirklich daliegt.
                if (!eintrag.Value.TryGetProperty("dateien", out var dateien)
                    || dateien.ValueKind != JsonValueKind.Array) continue;
                var alleDa = true;
                foreach (var datei in dateien.EnumerateArray())
                {
                    var name = datei.GetString();
                    // Kein Pfadwechsel nach oben: es werden nur Dateien direkt im Modellordner geladen.
                    if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\')
                        || !File.Exists(Path.Combine(ordner, name)))
                    {
                        alleDa = false;
                        break;
                    }
                }
                if (alleDa) da.Add(eintrag.Name);
            }
            return da;
        }
        catch (Exception)
        {
            // Kaputte oder halb geschriebene Datei: lieber keine Knöpfe als eine Fehlerseite.
            return new HashSet<string>();
        }
    }

    /// <summary>
    /// Wie viele Megabyte ein Schritt beim ersten Klick herunterlädt – je Schritt die Summe
    /// seiner Modelldateien.
    ///
    /// Das gehört auf den Knopf: Die Kratzererkennung allein ist 72 MB. Wer das vorher nicht
    /// weiß, hält den ersten Klick für einen Absturz.
    /// </summary>
    public static IReadOnlyDictionary<string, int> GroessenMb(IConfiguration einstellungen)
    {
        var ergebnis = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var liste = ModellListe(einstellungen);
        if (!File.Exists(liste)) return ergebnis;
        try
        {
            using var strom = File.OpenRead(liste);
            using var dokument = JsonDocument.Parse(strom);
            if (!dokument.RootElement.TryGetProperty("schritte", out var schritte)
                || schritte.ValueKind != JsonValueKind.Object) return ergebnis;

            var ordner = ModellOrdner(einstellungen);
            foreach (var eintrag in schritte.EnumerateObject())
            {
                if (!eintrag.Value.TryGetProperty("dateien", out var dateien)
                    || dateien.ValueKind != JsonValueKind.Array) continue;
                long summe = 0;
                foreach (var datei in dateien.EnumerateArray())
                {
                    var name = datei.GetString();
                    if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\')) continue;
                    var pfad = new FileInfo(Path.Combine(ordner, name));
                    if (pfad.Exists) summe += pfad.Length;
                }
                if (summe > 0) ergebnis[eintrag.Name] = (int)(summe / 1048576);
            }
        }
        catch (Exception)
        {
            // Größenangaben sind Beiwerk – ohne sie geht die Seite trotzdem.
        }
        return ergebnis;
    }
}
