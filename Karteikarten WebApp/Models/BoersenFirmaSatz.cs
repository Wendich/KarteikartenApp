namespace Karteikarten_WebApp.Models;

/// <summary>
/// Der Firmentext eines Wertpapiers – ein Satz je Symbol, geteilt von allen Spielern.
///
/// Er gehört bewusst nicht in den Spielstand: SAP ist für jeden Spieler dieselbe Firma, und die
/// Grafikkarte hat nur einen Rechenplatz. Wer den Text auffrischt, arbeitet für alle mit.
/// Inhalt ist JSON (Services/Boerse/BoersenFirma.cs → FirmaDaten): Stichpunkte zur Lage und die
/// absteigende Zeitleiste. Das handgeschriebene Profil steht nicht hier, sondern als Datei bei der
/// Anwendung – es soll von keinem Modell überschrieben werden können.
/// </summary>
public sealed class BoersenFirmaSatz
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string Daten { get; set; } = "{}";
    public DateTime Geaendert { get; set; }
}
