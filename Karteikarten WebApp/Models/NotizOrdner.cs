using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>Ein Ordner zum Gruppieren von Notizen (pro Benutzer, eine Ebene).</summary>
public class NotizOrdner
{
    public int Id { get; set; }

    public string UserId { get; set; } = "";

    [Required]
    [StringLength(60)]
    public string Name { get; set; } = "";
}
