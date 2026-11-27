namespace Karteikarten_WebApp.Models;

/// <summary>
/// Zugangsschlüssel der PC-Brücke eines Kontos. Gespeichert wird nur der SHA-256-Hash;
/// pro Konto gibt es höchstens einen gültigen Schlüssel.
/// </summary>
public sealed class PcBrueckeSchluessel
{
    public int BenutzerId { get; set; }
    public string Hash { get; set; } = "";
    public DateTime Erstellt { get; set; }
}
