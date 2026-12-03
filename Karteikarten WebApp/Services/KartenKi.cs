using System.Text.Json;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Karteikarten-Erstellung per Chat mit dem eigenen Sprachmodell (nur Qwen).
/// Die KI antwortet mit einer Karte pro Zeile im Format „Vorderseite :: Rückseite“;
/// diese Klasse liest die Zeilen aus und hält den Chatverlauf klein und gültig.
/// </summary>
public static partial class KartenKi
{
    /// <summary>Einziges Modell für diese Funktion (Kennung wie in deploy/server/modellwechsel.py).</summary>
    public const string Modell = "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K";

    public const int MaxKarten = 100;
    public const int MaxZeichenSeite = 500;
    public const int MaxZeichenNachricht = 4000;
    public const int MaxNachrichten = 20;

    /// <summary>Vorbefüllter Text im Eingabefeld, direkt zum Überschreiben.</summary>
    public const string Vorlage =
        "Anzahl Karteikarten: 20\n" +
        "Vorderseite (Sprache): Deutsch\n" +
        "Rückseite (Sprache): Englisch\n" +
        "Themengebiet: Tiere im Zoo";

    /// <summary>Vorlage für einen bestehenden Stapel: Themengebiet = Name des Stapels.</summary>
    public static string VorlageFuerStapel(string stapelName)
    {
        var thema = (stapelName ?? "").ReplaceLineEndings(" ").Trim();
        return thema.Length == 0
            ? Vorlage
            : Vorlage[..(Vorlage.LastIndexOf("Themengebiet:", StringComparison.Ordinal))] + "Themengebiet: " + thema;
    }

    public static readonly string Anweisung =
        "Du erstellst Karteikarten zum Lernen. Der Nutzer nennt Anzahl, Sprache der Vorderseite, " +
        "Sprache der Rückseite und ein Themengebiet; später kann er Änderungen wünschen.\n" +
        "Antworte IMMER mit der vollständigen, aktuellen Kartenliste und sonst nichts: " +
        "genau eine Karte pro Zeile im Format „Vorderseite :: Rückseite“, ohne Nummerierung, " +
        "ohne Überschriften, ohne Einleitung und ohne Schlusssatz.\n" +
        "Die Vorderseite steht in der Sprache der Vorderseite, die Rückseite in der Sprache der Rückseite. " +
        "Sind beide Sprachen gleich, ist die Vorderseite eine Frage oder ein Begriff und die Rückseite die kurze Antwort. " +
        "Keine doppelten Karten. Jede Seite höchstens " + MaxZeichenSeite / 2 + " Zeichen. " +
        "Höchstens " + MaxKarten + " Karten, auch wenn mehr gewünscht werden. " +
        "Fachlich korrekt bleiben; im Zweifel weniger, aber richtige Karten.";

    public sealed record Nachricht(string Rolle, string Inhalt);

    public sealed record Paar(string Vorderseite, string Rueckseite);

    /// <summary>
    /// Liest Karten aus der KI-Antwort. Nimmt nur Zeilen mit „::“, entfernt Aufzählungszeichen,
    /// Nummern und Markdown-Fettdruck, überspringt leere und doppelte Paare und kürzt zu lange Seiten.
    /// </summary>
    public static List<Paar> PaareLesen(string? text)
    {
        var ergebnis = new List<Paar>();
        var gesehen = new HashSet<(string, string)>();
        foreach (var roh in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var zeile = Aufzaehlung().Replace(roh.Trim(), "").Replace("**", "").Replace("`", "").Trim();
            var teile = zeile.Split("::", 2);
            if (teile.Length != 2)
                continue;
            var vorne = Kuerzen(teile[0].Trim().Trim('|').Trim());
            var hinten = Kuerzen(teile[1].Trim().Trim('|').Trim());
            if (vorne.Length == 0 || hinten.Length == 0)
                continue;
            if (!gesehen.Add((KartenImport.Normalisieren(vorne), KartenImport.Normalisieren(hinten))))
                continue;
            ergebnis.Add(new Paar(vorne, hinten));
            if (ergebnis.Count == MaxKarten)
                break;
        }
        return ergebnis;
    }

    /// <summary>
    /// Liest den Chatverlauf aus dem versteckten Formularfeld. Ungültiges wird verworfen:
    /// nur die Rollen user/assistant, keine leeren Nachrichten, gekürzt auf die letzten Nachrichten.
    /// </summary>
    public static List<Nachricht> VerlaufLesen(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxNachrichten * (MaxZeichenNachricht + 200) * 2)
            return new List<Nachricht>();
        try
        {
            var liste = JsonSerializer.Deserialize<List<Nachricht>>(json, JsonOptionen) ?? new List<Nachricht>();
            return liste
                .Where(n => n is not null && (n.Rolle == "user" || n.Rolle == "assistant")
                    && !string.IsNullOrWhiteSpace(n.Inhalt))
                .Select(n => n with
                {
                    Inhalt = n.Inhalt.Length > MaxZeichenNachricht * 4 ? n.Inhalt[..(MaxZeichenNachricht * 4)] : n.Inhalt
                })
                .TakeLast(MaxNachrichten)
                .ToList();
        }
        catch (JsonException)
        {
            return new List<Nachricht>();
        }
    }

    public static string VerlaufSchreiben(IEnumerable<Nachricht> verlauf)
        => JsonSerializer.Serialize(verlauf.TakeLast(MaxNachrichten), JsonOptionen);

    /// <summary>Die Karten der letzten KI-Antwort im Verlauf (leer, wenn es keine gibt).</summary>
    public static List<Paar> AktuelleKarten(IEnumerable<Nachricht> verlauf)
        => PaareLesen(verlauf.LastOrDefault(n => n.Rolle == "assistant")?.Inhalt);

    private static string Kuerzen(string text)
        => text.Length > MaxZeichenSeite ? text[..MaxZeichenSeite] : text;

    private static readonly JsonSerializerOptions JsonOptionen = new(JsonSerializerDefaults.Web);

    // „- “, „* “, „• “, „12. “, „12) “ am Zeilenanfang.
    [GeneratedRegex(@"^(?:[-*•]\s+|\d{1,3}[.)]\s+)")]
    private static partial Regex Aufzaehlung();
}
