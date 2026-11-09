namespace Karteikarten_WebApp.Models;

/// <summary>Frühere Fassung einer Notiz (Versionsverlauf).</summary>
public class NotizVersion
{
    public int Id { get; set; }
    public int NotizId { get; set; }
    public string UserId { get; set; } = "";
    public string Titel { get; set; } = "";
    public string Inhalt { get; set; } = "";
    public string Tags { get; set; } = "";

    /// <summary>Zeitpunkt, an dem diese Fassung gesichert wurde.</summary>
    public DateTime Erstellt { get; set; } = DateTime.Now;
}
