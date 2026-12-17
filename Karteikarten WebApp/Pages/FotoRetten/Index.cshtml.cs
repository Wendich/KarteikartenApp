using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;

namespace Karteikarten_WebApp.Pages.FotoRetten;

/// <summary>
/// „🖼️ Foto retten“: automatische Bildrestaurierung, vollständig im Browser des Besuchers.
///
/// Ohne Anmeldung, auch für Gäste – es gibt nichts zu speichern und nichts hochzuladen.
/// Die Seite liefert nur das Gerüst; gerechnet wird in wwwroot/js/fotoretten.js mit den
/// Modellen aus FotoRettenDienst. Siehe dort, warum das so gebaut ist.
/// </summary>
public class IndexModel(IConfiguration einstellungen) : PageModel
{
    /// <summary>true, wenn die Laufzeit (onnxruntime-web) auf diesem Server liegt.</summary>
    public bool Verfuegbar => FotoRettenDienst.Verfuegbar(einstellungen);

    /// <summary>Welche Schritte wirklich benutzbar sind – der Rest wird grau angezeigt.</summary>
    public IReadOnlySet<string> Vorhanden { get; private set; } = new HashSet<string>();

    /// <summary>Alle Schritte in ihrer sinnvollen Reihenfolge (auch die fehlenden).</summary>
    public IReadOnlyList<FotoRettenDienst.Schritt> Schritte => FotoRettenDienst.Schritte;

    /// <summary>Anzahl der benutzbaren KI-Schritte – damit die Seite den richtigen Hinweis zeigt.</summary>
    public int AnzahlDa => Vorhanden.Count;

    /// <summary>true, wenn opencv.js daliegt: gerade rücken, lokaler Kontrast, Staub.</summary>
    public bool OpenCvDa => FotoRettenDienst.OpenCvDa(einstellungen);

    /// <summary>true, wenn Upscaler.js daliegt: die zurückhaltende Vergrößerung.</summary>
    public bool UpscalerDa => FotoRettenDienst.UpscalerDa(einstellungen);

    /// <summary>true, wenn SlimSAM daliegt: Gegenstand antippen und entfernen.</summary>
    public bool SamDa => FotoRettenDienst.SamDa(einstellungen)
                         && Vorhanden.Contains("kratzer");

    /// <summary>true, wenn wasm-vips daliegt: TIFF und HEIC öffnen.</summary>
    public bool VipsDa => FotoRettenDienst.VipsDa(einstellungen);

    /// <summary>Wie viele Megabyte je Schritt beim ersten Klick geladen werden.</summary>
    public IReadOnlyDictionary<string, int> GroessenMb { get; private set; }
        = new Dictionary<string, int>();

    public void OnGet()
    {
        Vorhanden = FotoRettenDienst.VorhandeneSchritte(einstellungen);
        GroessenMb = FotoRettenDienst.GroessenMb(einstellungen);
    }
}
