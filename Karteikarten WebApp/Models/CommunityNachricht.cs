namespace Karteikarten_WebApp.Models;

/// <summary>
/// Eine Nachricht im großen gemeinsamen Community-Chat aller Nutzer.
/// Der Absender wird über UserId (Benutzername) mit dem Konto verknüpft –
/// der sichtbare Anzeigename wird beim Anzeigen live aus dem Konto geholt,
/// damit Namensänderungen überall greifen.
/// </summary>
public class CommunityNachricht
{
    public int Id { get; set; }

    /// <summary>Benutzername des Absenders (Verweis aufs Konto).</summary>
    public string UserId { get; set; } = "";

    /// <summary>Nachrichtentext (max. 1000 Zeichen).</summary>
    public string Inhalt { get; set; } = "";

    public DateTime Erstellt { get; set; } = DateTime.Now;

    /// <summary>Kanal der Nachricht (alte Nachrichten liegen im allgemeinen Kanal).</summary>
    public int KanalId { get; set; }

    /// <summary>Optionales Elternobjekt (Antwort auf eine Nachricht im selben Kanal).</summary>
    public int? AntwortAufId { get; set; }

    /// <summary>Von der Moderation verborgen (nur für Moderatoren sichtbar).</summary>
    public bool Verborgen { get; set; }

    public string? VerborgenVon { get; set; }

    public DateTime? VerborgenAm { get; set; }
}

/// <summary>Themenraum / Kanal des Community-Chats.</summary>
public class CommunityKanal
{
    public const string AllgemeinSlug = "allgemein";

    public int Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string Beschreibung { get; set; } = "";
    public string ErstelltVon { get; set; } = "";
    public DateTime Erstellt { get; set; } = DateTime.Now;
}

/// <summary>Eine Reaktion (Emoji) eines Nutzers auf eine Nachricht – je Nutzer und Emoji nur einmal.</summary>
public class CommunityReaktion
{
    public int Id { get; set; }
    public int NachrichtId { get; set; }
    public string UserId { get; set; } = "";
    public string Emoji { get; set; } = "";
    public DateTime Erstellt { get; set; } = DateTime.Now;
}

/// <summary>Gespeicherte @Erwähnung eines Nutzers in einer Nachricht.</summary>
public class CommunityErwaehnung
{
    public int Id { get; set; }
    public int NachrichtId { get; set; }

    /// <summary>Benutzername des Erwähnten (intern, wird nie ausgegeben).</summary>
    public string ErwaehntUserId { get; set; } = "";

    /// <summary>Als Text getippte Form (öffentlicher Anzeigename ohne Leerzeichen).</summary>
    public string Token { get; set; } = "";
    public bool Gelesen { get; set; }
}

/// <summary>Blockierung: Der Blockierer sieht keine Nachrichten des Blockierten.</summary>
public class CommunityBlockierung
{
    public int Id { get; set; }
    public string BlockiererId { get; set; } = "";
    public string BlockierterId { get; set; } = "";
    public DateTime Erstellt { get; set; } = DateTime.Now;
}

/// <summary>Meldung einer Nachricht durch einen Nutzer.</summary>
public class CommunityBericht
{
    public const string Offen = "offen";
    public const string Erledigt = "erledigt";

    public int Id { get; set; }
    public int NachrichtId { get; set; }
    public string MelderId { get; set; } = "";
    public string Grund { get; set; } = "";
    public string Status { get; set; } = Offen;
    public DateTime Erstellt { get; set; } = DateTime.Now;
    public string? BearbeitetVon { get; set; }
    public DateTime? BearbeitetAm { get; set; }
}

/// <summary>Regeln für Moderation und Erwähnungen.</summary>
public static class CommunityRegeln
{
    public const string ModeratorenSchluessel = "Community:Moderators";
    public static readonly string[] ErlaubteReaktionen = { "👍", "❤️", "😂", "🎉", "🤔" };

    /// <summary>Moderator nur laut Konfiguration (exakter Benutzername, ohne Eintrag niemand).</summary>
    public static bool IstModerator(Microsoft.Extensions.Configuration.IConfiguration konfiguration, string? benutzername)
    {
        if (string.IsNullOrEmpty(benutzername))
            return false;
        var liste = konfiguration[ModeratorenSchluessel] ?? "";
        return liste.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(benutzername, StringComparer.Ordinal);
    }

    /// <summary>Token, mit dem ein Anzeigename erwähnt wird (Leerzeichen werden zu „_“).</summary>
    public static string MentionToken(string anzeigeName) =>
        string.Join("_", anzeigeName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
