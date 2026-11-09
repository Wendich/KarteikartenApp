namespace Karteikarten_WebApp.Models;

/// <summary>Wie viele Karten ein Benutzer an einem Tag eingestuft (gelernt) hat.</summary>
public class Lernprotokoll
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";

    /// <summary>Kalendertag (ohne Uhrzeit).</summary>
    public DateTime Datum { get; set; }

    public int Anzahl { get; set; }
}
