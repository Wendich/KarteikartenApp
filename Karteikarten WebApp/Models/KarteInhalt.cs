using System.Security.Cryptography;
using System.Text;

namespace Karteikarten_WebApp.Models;

/// <summary>
/// Der Inhalt einer Karte (Texte und Bilder). Identische Inhalte werden nur einmal gespeichert
/// und von allen passenden Karten gemeinsam genutzt. Lernstand, Gruppe und Markierung bleiben
/// bei der jeweiligen <see cref="Karte"/>.
/// </summary>
public class KarteInhalt
{
    public int Id { get; set; }

    /// <summary>SHA-256 (Hex) über alle vier Felder – eindeutig indiziert, ersetzt jede Suche über den Text.</summary>
    public string Hash { get; set; } = "";

    public string Vorderseite { get; set; } = "";
    public string Rueckseite { get; set; } = "";
    public string BildVorderseite { get; set; } = "";
    public string BildRueckseite { get; set; } = "";

    public static string HashBilden(string vorne, string hinten, string bildVorne, string bildHinten)
    {
        var text = string.Join('\u0000', vorne, hinten, bildVorne, bildHinten);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }
}
