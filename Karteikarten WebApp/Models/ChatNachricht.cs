namespace Karteikarten_WebApp.Models;

/// <summary>Eine einzelne Nachricht innerhalb eines Chats.</summary>
public class ChatNachricht
{
    public int Id { get; set; }

    public int ChatId { get; set; }

    /// <summary>Rolle: "user" oder "assistant".</summary>
    public string Rolle { get; set; } = "user";

    public string Inhalt { get; set; } = "";

    public DateTime Erstellt { get; set; } = DateTime.Now;

    /// <summary>Gesetzt, wenn für diese Nachricht eine Internet-Websuche durchgeführt werden soll.</summary>
    public bool WebSuche { get; set; }

    /// <summary>Bild-URLs aus der Bildersuche (eine URL pro Zeile), die zur Antwort angezeigt werden.</summary>
    public string Bilder { get; set; } = "";

    /// <summary>Gesetzt, wenn für diese Antwort eine Websuche durchgeführt wurde.</summary>
    public bool WebSucheVerwendet { get; set; }

    /// <summary>Anzahl der bei der Websuche gefundenen Quellen.</summary>
    public int Quellen { get; set; }

    /// <summary>HTTP(S)-Quellen der Websuche, zeilenweise gespeichert.</summary>
    public string QuellenUrls { get; set; } = "";

    /// <summary>Denkprozess (Extended Thinking) der KI – nur bei Antworten mit aktivem Denkaufwand.</summary>
    public string Denkprozess { get; set; } = "";

    /// <summary>Verwendetes Modell (nur bei Antworten).</summary>
    public string Modell { get; set; } = "";

    /// <summary>Verwendeter Denkaufwand (aus, minimal, niedrig, mittel, hoch, maximal).</summary>
    public string DenkAufwand { get; set; } = "";

    /// <summary>Eingabe-Tokens laut Anbieter (0 = unbekannt).</summary>
    public int TokensEin { get; set; }

    /// <summary>Ausgabe-Tokens laut Anbieter (0 = unbekannt).</summary>
    public int TokensAus { get; set; }

    /// <summary>Antwortzeit in Millisekunden.</summary>
    public int DauerMs { get; set; }

    /// <summary>Preis-Snapshot pro Million Eingabe-/Ausgabe-Tokens zum Zeitpunkt der Anfrage.</summary>
    public double PreisEingabeProMillion { get; set; }
    public double PreisAusgabeProMillion { get; set; }

    public double KostenSchaetzung =>
        TokensEin / 1_000_000d * PreisEingabeProMillion
        + TokensAus / 1_000_000d * PreisAusgabeProMillion;

    // ===== Dateien =====

    /// <summary>Nutzernachricht: gewünschte Anzahl an Einträgen für eine Datei (0 = normale Nachricht).</summary>
    public int DateiAnzahl { get; set; }

    /// <summary>Nutzernachricht: Dateiformat (karten, csv, txt).</summary>
    public string DateiFormat { get; set; } = "";

    /// <summary>Antwort: Verweis auf die erzeugte <see cref="ChatDatei"/>.</summary>
    public int? DateiId { get; set; }

    /// <summary>Nutzernachricht: Name einer angehängten Textdatei.</summary>
    public string AnhangName { get; set; } = "";

    /// <summary>Nutzernachricht: Inhalt der angehängten Textdatei (wird der KI mitgeschickt).</summary>
    public string AnhangInhalt { get; set; } = "";

    public Chat? Chat { get; set; }
}
