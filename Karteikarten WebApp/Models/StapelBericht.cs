namespace Karteikarten_WebApp.Models;

/// <summary>Meldung eines öffentlichen Stapels durch einen Besucher oder Nutzer.</summary>
public class StapelBericht
{
    public int Id { get; set; }
    public int StapelId { get; set; }

    /// <summary>Benutzername oder „anonym“.</summary>
    public string MelderId { get; set; } = "anonym";
    public string Grund { get; set; } = "";
    public string Status { get; set; } = "offen";
    public DateTime Erstellt { get; set; } = DateTime.Now;
}
