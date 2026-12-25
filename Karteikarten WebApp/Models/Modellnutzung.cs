namespace Karteikarten_WebApp.Models;

/// <summary>
/// Eine Zeile der Modell-Mitschrift: Wer hat wann welches Sprachmodell benutzt?
///
/// Festgehalten wird nur, <b>dass</b> jemand das Modell benutzt hat – nie, was er
/// geschrieben oder was das Modell geantwortet hat. Es stehen also keine
/// Gesprächsinhalte in dieser Tabelle, nur Konto, Zeitpunkt, Dienst, Modell und
/// ein paar Kennzahlen. Geschrieben wird über <c>Services/Modellmitschrift.cs</c>,
/// angesehen wird sie unter <c>/statistik/modellnutzung</c> (nur Konto ADM).
///
/// Die Mitschrift räumt sich selbst auf: Zeilen, die älter als
/// <c>Modellmitschrift:TageAufheben</c> Tage sind, werden gelöscht.
/// </summary>
public class Modellnutzung
{
    public int Id { get; set; }

    /// <summary>Kontoname, z. B. <c>ADM</c>. Groß-/Kleinschreibung wie beim Anmelden.</summary>
    public string Benutzer { get; set; } = "";

    /// <summary>Wann die Anfrage ans Modell fertig war (Serverzeit).</summary>
    public DateTime Zeitpunkt { get; set; } = DateTime.Now;

    /// <summary>
    /// Welche Funktion der Website das Modell gerufen hat – siehe die Konstanten in
    /// <c>Services/Modellmitschrift.cs</c>, z. B. „Chat“ oder „Einfache Sprache“.
    /// </summary>
    public string Dienst { get; set; } = "";

    /// <summary>
    /// Woher das Modell kommt: <c>lokal</c> (eigener Rechner), sonst <c>anthropic</c>,
    /// <c>openai</c> und so weiter. Siehe <see cref="Services.LokaleKi.Kennung"/>.
    /// </summary>
    public string Anbieter { get; set; } = "";

    /// <summary>Name des Modells, so wie er an die Schnittstelle geschickt wurde.</summary>
    public string Modell { get; set; } = "";

    /// <summary>Tokens der Anfrage. 0, wenn die Schnittstelle keine Zahl mitliefert.</summary>
    public int TokensEin { get; set; }

    /// <summary>Tokens der Antwort. 0, wenn die Schnittstelle keine Zahl mitliefert.</summary>
    public int TokensAus { get; set; }

    /// <summary>Wie lange die Anfrage gedauert hat, in Millisekunden.</summary>
    public int DauerMs { get; set; }

    /// <summary>false, wenn die Anfrage abgebrochen ist oder einen Fehler gab.</summary>
    public bool Erfolg { get; set; } = true;

    /// <summary>
    /// Kurzer Vermerk bei Misserfolg, z. B. „Zeitgrenze“ – höchstens 200 Zeichen und
    /// ohne Gesprächsinhalt. Bei Erfolg leer.
    /// </summary>
    public string Hinweis { get; set; } = "";
}
