using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>Eine Gruppierung, in der die Stapel eines Benutzers einsortiert sind (z. B. „Schule“ oder „Deutsch - Englisch“).</summary>
public class Gruppe
{
    public const int NameMaxLaenge = 40;
    public const int MaxProBenutzer = 100;

    public int Id { get; set; }

    [Required]
    [StringLength(NameMaxLaenge)]
    public string Name { get; set; } = "";

    public string UserId { get; set; } = "";

    public DateTime Erstellt { get; set; } = DateTime.Now;

    public List<Stapel> Stapel { get; set; } = new();

    public List<Notiz> Notizen { get; set; } = new();
}
