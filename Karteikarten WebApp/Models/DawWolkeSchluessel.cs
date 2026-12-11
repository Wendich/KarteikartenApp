namespace Karteikarten_WebApp.Models;

/// <summary>
/// Zugangstoken der openDAW-Sicherung eines Kontos. Gespeichert wird nur der SHA-256-Hash;
/// pro Konto gibt es höchstens einen gültigen Token (wie beim Schlüssel der PC-Brücke).
/// </summary>
public sealed class DawWolkeSchluessel
{
    public int BenutzerId { get; set; }
    public string Hash { get; set; } = "";
    public DateTime Erstellt { get; set; }
}
