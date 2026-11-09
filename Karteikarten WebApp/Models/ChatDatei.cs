namespace Karteikarten_WebApp.Models;

/// <summary>
/// Eine vom AI-Chat erzeugte Datei (z. B. eine CSV-Vokabelliste mit 700 Einträgen).
///
/// Lange Listen werden nicht in einer einzigen KI-Antwort erzeugt (die Modelle
/// brechen dabei nach ca. 100 Zeilen ab), sondern in mehreren Runden à ca. 100
/// Einträgen. Der Zwischenstand liegt in dieser Tabelle, bis <see cref="Fertig"/> gesetzt ist.
/// </summary>
public class ChatDatei
{
    public int Id { get; set; }

    public int ChatId { get; set; }

    /// <summary>Besitzer (Benutzername).</summary>
    public string UserId { get; set; } = "";

    /// <summary>Die Nutzernachricht, die den Datei-Auftrag enthält.</summary>
    public int NachrichtId { get; set; }

    /// <summary>Dateiname inkl. Endung, z. B. „spanisch-vokabeln.csv“.</summary>
    public string Name { get; set; } = "datei.csv";

    /// <summary>"karten" (CSV Vorderseite;Rückseite), "csv" (freie Spalten) oder "txt" (eine Zeile je Eintrag).</summary>
    public string Format { get; set; } = "karten";

    /// <summary>Gewünschte Anzahl an Einträgen.</summary>
    public int ZielAnzahl { get; set; }

    /// <summary>Bisher erzeugte (eindeutige) Einträge.</summary>
    public int Anzahl { get; set; }

    /// <summary>Kopfzeile (nur CSV).</summary>
    public string Kopf { get; set; } = "";

    /// <summary>Datenzeilen, getrennt durch \n (bereits fertig formatiert).</summary>
    public string Inhalt { get; set; } = "";

    /// <summary>Wie viele Runden bereits gelaufen sind (Sicherheitsgrenze).</summary>
    public int Runden { get; set; }

    /// <summary>Runden in Folge ohne neue Einträge bzw. mit Fehler.</summary>
    public int Fehlversuche { get; set; }

    /// <summary>Letzte Fehlermeldung (falls eine Runde fehlgeschlagen ist).</summary>
    public string LetzterFehler { get; set; } = "";

    public bool Fertig { get; set; }

    public DateTime Erstellt { get; set; } = DateTime.Now;
}
