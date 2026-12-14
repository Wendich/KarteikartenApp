namespace Karteikarten_WebApp.Models;

/// <summary>
/// Die Bedeutung eines Inhalts als Zahlenreihe – Grundlage der semantischen Suche (/suche).
///
/// Je Karteikarte und je Notiz steht hier eine Zeile. <see cref="Hash"/> ist die Prüfsumme des
/// Textes, aus dem die Zahlen gerechnet wurden: Ändert jemand die Karte, passt der Hash nicht
/// mehr und der Hintergrunddienst rechnet die Zeile neu (siehe Services/Semantik/).
/// </summary>
public class Einbettung
{
    public int Id { get; set; }

    /// <summary>Besitzer – gesucht wird immer nur im eigenen Bestand.</summary>
    public string UserId { get; set; } = "";

    /// <summary>Was für ein Inhalt: <c>karte</c> oder <c>notiz</c>.</summary>
    public string Art { get; set; } = "";

    /// <summary>Id der Karte bzw. der Notiz.</summary>
    public int FremdId { get; set; }

    /// <summary>Prüfsumme des eingebetteten Textes (erkennt Änderungen).</summary>
    public string Hash { get; set; } = "";

    /// <summary>
    /// Die Zahlenreihe, als Bytes gespeichert (je Zahl vier Bytes, Reihenfolge wie im Speicher).
    /// Bei 384 Zahlen sind das 1536 Bytes je Eintrag.
    /// </summary>
    public byte[] Vektor { get; set; } = [];

    /// <summary>Wie viele Zahlen der Vektor hat (384 beim kleinen e5-Modell).</summary>
    public int Groesse { get; set; }

    /// <summary>Wann die Zeile gerechnet wurde.</summary>
    public DateTime Erstellt { get; set; } = DateTime.Now;

    /// <summary>Die Zahlenreihe als Kommazahlen.</summary>
    public float[] AlsZahlen()
    {
        if (Vektor.Length == 0 || Vektor.Length % 4 != 0)
            return [];
        var zahlen = new float[Vektor.Length / 4];
        Buffer.BlockCopy(Vektor, 0, zahlen, 0, Vektor.Length);
        return zahlen;
    }

    /// <summary>Kommazahlen in die Bytefolge umwandeln.</summary>
    public static byte[] AlsBytes(float[] zahlen)
    {
        var bytes = new byte[zahlen.Length * 4];
        Buffer.BlockCopy(zahlen, 0, bytes, 0, bytes.Length);
        return bytes;
    }
}
