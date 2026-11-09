using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>
/// Ein hinterlegter API-Zugang (Anbieter + Key + Modell) eines Benutzers.
/// Ein Benutzer kann mehrere Profile gleichzeitig speichern.
/// </summary>
public class ApiProfil
{
    public int Id { get; set; }

    public string UserId { get; set; } = "local";

    [Display(Name = "Name")]
    public string Name { get; set; } = "";

    /// <summary>Anbieter: "openai", "anthropic" oder "lokal" (eigener Server).</summary>
    [Display(Name = "Anbieter")]
    public string Anbieter { get; set; } = "anthropic";

    [Display(Name = "API-Schlüssel")]
    public string ApiKey { get; set; } = "";

    [Display(Name = "Modell")]
    public string Model { get; set; } = "claude-sonnet-5-5";

    [Display(Name = "Basis-URL")]
    public string BaseUrl { get; set; } = "https://api.anthropic.com/v1";

    [Range(0, 100000)]
    [Display(Name = "Eingabe-Preis pro 1 Mio. Tokens")]
    public double PreisEingabeProMillion { get; set; }

    [Range(0, 100000)]
    [Display(Name = "Ausgabe-Preis pro 1 Mio. Tokens")]
    public double PreisAusgabeProMillion { get; set; }
}
