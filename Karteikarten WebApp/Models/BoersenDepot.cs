namespace Karteikarten_WebApp.Models;

/// <summary>Spielstand des Börsenspiels eines Nutzers (JSON, siehe Services/Boerse/BoersenStand.cs).</summary>
public sealed class BoersenDepot
{
    public string UserId { get; set; } = "";
    public string Daten { get; set; } = "{}";
    public DateTime Geaendert { get; set; }
}
