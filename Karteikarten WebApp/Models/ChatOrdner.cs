using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>Ein Ordner zum Sortieren von Chats.</summary>
public class ChatOrdner
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Der Name ist Pflicht.")]
    [Display(Name = "Name")]
    public string Name { get; set; } = "";

    public string UserId { get; set; } = "local";
}
