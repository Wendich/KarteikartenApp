using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>Eine Chat-Unterhaltung mit dem AI-Assistenten.</summary>
public class Chat
{
    public int Id { get; set; }

    [Display(Name = "Titel")]
    public string Titel { get; set; } = "Neuer Chat";

    /// <summary>Optionaler Ordner für die linke Leiste.</summary>
    public int? OrdnerId { get; set; }

    public string UserId { get; set; } = "local";

    public DateTime Erstellt { get; set; } = DateTime.Now;

    /// <summary>Eigene Anweisung (System-Prompt) nur für diesen Chat. Leer = keine.</summary>
    [Display(Name = "System-Prompt")]
    public string SystemPrompt { get; set; } = "";

    public bool Favorit { get; set; }

    public List<ChatNachricht> Nachrichten { get; set; } = new();

    public ChatOrdner? Ordner { get; set; }
}
