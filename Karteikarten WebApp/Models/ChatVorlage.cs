using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>Persönliche, wiederverwendbare Rollen- und Prompt-Vorlage.</summary>
public class ChatVorlage
{
    public int Id { get; set; }

    public string UserId { get; set; } = "";

    [MaxLength(60)]
    public string Name { get; set; } = "";

    [MaxLength(4000)]
    public string Prompt { get; set; } = "";

    public DateTime Erstellt { get; set; } = DateTime.Now;
}
