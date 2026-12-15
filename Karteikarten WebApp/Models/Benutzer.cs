using System.ComponentModel.DataAnnotations;

namespace Karteikarten_WebApp.Models;

/// <summary>Ein Benutzerkonto (Login ohne E-Mail-Bestätigung).</summary>
public class Benutzer
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Der Benutzername ist Pflicht.")]
    [Display(Name = "Benutzername")]
    public string Benutzername { get; set; } = "";

    /// <summary>Gehashter Passwortwert (PBKDF2 mit Salt).</summary>
    public string PasswortHash { get; set; } = "";

    /// <summary>Hash des Wiederherstellungscodes (leer = noch keiner erzeugt).</summary>
    public string WiederherstellungsHash { get; set; } = "";

    /// <summary>Öffentlich sichtbarer Name im Community-Chat; entspricht dem Benutzernamen.</summary>
    [Display(Name = "Anzeigename")]
    public string AnzeigeName { get; set; } = "";

    /// <summary>Fehlversuche im laufenden Zaehlfenster (siehe Services/Anmeldesperre.cs).</summary>
    public int Fehlversuche { get; set; }

    /// <summary>Zeitpunkt des letzten Fehlversuchs; aelter als das Fenster = Zaehlung beginnt neu.</summary>
    public DateTime? LetzterFehlversuch { get; set; }

    /// <summary>Gesetzt, solange das Konto nach zu vielen Fehlversuchen gesperrt ist.</summary>
    public DateTime? GesperrtBis { get; set; }

    public DateTime Erstellt { get; set; } = DateTime.Now;
}
