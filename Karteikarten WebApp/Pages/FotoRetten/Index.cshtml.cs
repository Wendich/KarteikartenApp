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

    /// <summary>Anzahl der benutzbaren Schritte – damit die Seite den richtigen Hinweis zeigt.</summary>
    public int AnzahlDa => Vorhanden.Count;

    public void OnGet() => Vorhanden = FotoRettenDienst.VorhandeneSchritte(einstellungen);
}
