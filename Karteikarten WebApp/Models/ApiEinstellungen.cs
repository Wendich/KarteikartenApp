using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>API-Einstellungen eines Benutzers für den AI-Chat (eigener API-Key).</summary>
public class ApiEinstellungen
{
    public int Id { get; set; }

    public string UserId { get; set; } = "local";

    /// <summary>Anbieter: "openai" oder "anthropic".</summary>
    [Display(Name = "Anbieter")]
    public string Anbieter { get; set; } = "openai";

    [Display(Name = "API-Schlüssel")]
    public string ApiKey { get; set; } = "";

    [Display(Name = "Modell")]
    public string Model { get; set; } = "gpt-4o-mini";

    [Display(Name = "Basis-URL")]
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";

    /// <summary>Zuletzt gewähltes Profil (für die Schlüssel-/Modellauswahl im Chat).</summary>
    public int? AktivesProfilId { get; set; }

    /// <summary>Zuletzt gewähltes Modell (wird pro Benutzer gespeichert).</summary>
    public string? AktivesModell { get; set; }

    /// <summary>API-Schlüssel für die Websuche (Internet-Recherche), z. B. Tavily.</summary>
    [Display(Name = "Websuche-API-Schlüssel")]
    public string WebSucheApiKey { get; set; } = "";

    /// <summary>Anbieter der Websuche (derzeit "tavily").</summary>
    [Display(Name = "Websuche-Anbieter")]
    public string WebSucheAnbieter { get; set; } = "tavily";

    /// <summary>Such-Tiefe: "basic" (schnell) oder "advanced" (gründlicher).</summary>
    [Display(Name = "Such-Tiefe")]
    public string WebSucheTiefe { get; set; } = "basic";

    /// <summary>Thema: "general" oder "news".</summary>
    [Display(Name = "Thema")]
    public string WebSucheThema { get; set; } = "general";

    /// <summary>Intensität in Prozent (50–250, Schritte à 50). Steuert die Trefferanzahl.</summary>
    [Display(Name = "Such-Intensität")]
    public int WebSucheProzent { get; set; } = 100;

    /// <summary>Bilder in die Suche einbeziehen (Bildersuche).</summary>
    [Display(Name = "Bilder einbeziehen")]
    public bool WebSucheBilder { get; set; }

    /// <summary>Zeitraum (leer, "day", "week", "month", "year") – nur für Nachrichten relevant.</summary>
    [Display(Name = "Zeitraum")]
    public string WebSucheZeitraum { get; set; } = "";

    /// <summary>Websuche standardmäßig aktiv – der Schalter im Chat bleibt eingeschaltet.</summary>
    [Display(Name = "Websuche standardmäßig aktiv")]
    public bool WebSucheStandard { get; set; }

    // ===== Chat-Parameter (zuletzt im Chat gewählt, pro Benutzer gespeichert) =====

    /// <summary>Denkaufwand / Thinking Effort: aus, minimal, niedrig, mittel, hoch, maximal.</summary>
    [Display(Name = "Denkaufwand")]
    public string DenkAufwand { get; set; } = "aus";

    /// <summary>Temperatur (0–2). null = Standard des Anbieters.</summary>
    [Display(Name = "Temperatur")]
    public double? Temperatur { get; set; }

    /// <summary>Top-P (0–1). null = Standard des Anbieters.</summary>
    [Display(Name = "Top-P")]
    public double? TopP { get; set; }

    /// <summary>Maximale Länge der sichtbaren Antwort in Tokens.</summary>
    [Display(Name = "Max. Antwortlänge")]
    public int MaxTokens { get; set; } = 4096;

    /// <summary>Ausführlichkeit (nur GPT-5): "", low, medium, high.</summary>
    [Display(Name = "Ausführlichkeit")]
    public string Ausfuehrlichkeit { get; set; } = "";

    /// <summary>Wie viele der letzten Nachrichten mitgeschickt werden (0 = alle).</summary>
    [Display(Name = "Verlauf")]
    public int VerlaufLimit { get; set; }
}
