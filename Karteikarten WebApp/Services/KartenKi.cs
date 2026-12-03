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
    /// <summary>
    /// Modell für die KI-Karteikarten (Kennung wie in deploy/server/modellwechsel.py): Gemma 4 26B-A4B
    /// liegt ganz auf der Grafikkarte und schreibt deutlich schneller als Qwen.
    /// </summary>
    public const string Modell = "unsloth/gemma-4-26B-A4B-it-GGUF:UD-Q3_K_XL";

    public const int MaxKarten = 300;
    public const int MaxZeichenSeite = 500;
    public const int MaxZeichenNachricht = 4000;

    /// <summary>Höchstlänge einer KI-Antwort im Verlauf (reicht für MaxKarten Karten mit langen Seiten).</summary>
    public const int MaxZeichenAntwort = MaxKarten * 300;

    /// <summary>
    /// Token-Grenze für eine Antwort mit so vielen Karten. Gemessen braucht eine Karte etwa 11 Tokens;
    /// 30 pro Karte lässt Platz für lange Karten. Ohne diese Grenze schreibt Qwen bei großen
    /// Aufträgen oft weit über die gewünschte Liste hinaus (gemessen: 15.000 statt 3.500 Tokens).
    /// </summary>
    public static int TokenGrenze(int karten) => Math.Clamp(karten, 1, MaxKarten) * 30 + 256;
    public const int MaxNachrichten = 20;

    /// <summary>
    /// Die vier festen Zeilen der ersten Anfrage. Die Beispiele erscheinen nur grau im Feld
    /// (Platzhalter); bleibt ein Feld leer, gilt der Standardwert (Themengebiet ist Pflicht).
    /// </summary>
    public const int StandardAnzahl = 20;
    public const string StandardVorderseite = "Deutsch";
    public const string StandardRueckseite = "Englisch";
    public const string BeispielThema = "Tiere im Zoo";
    public const int MaxZeichenFeld = 200;

    /// <summary>Werte der Vorlage-Felder (Formular → Anfrage an die KI).</summary>
    public sealed class Felder
    {
        public int? Anzahl { get; set; }
        public string? Vorderseite { get; set; }
        public string? Rueckseite { get; set; }
        public string? Thema { get; set; }
        public string? Wuensche { get; set; }
        public bool QuelleWikidata { get; set; } = true;
        public bool QuelleWiktionary { get; set; } = true;
        public bool QuelleTatoeba { get; set; }

        /// <summary>Gewählte Quellen als kurze Liste für versteckte Formularfelder („wikidata,wiktionary“).</summary>
        public string QuellenText() => string.Join(",", new[]
        {
            QuelleWikidata ? "wikidata" : null, QuelleWiktionary ? "wiktionary" : null, QuelleTatoeba ? "tatoeba" : null
        }.Where(q => q is not null));
    }

    /// <summary>Ist eine Quelle in der Liste aus <see cref="Felder.QuellenText"/> gewählt?</summary>
    public static bool HatQuelle(string? quellen, string name)
        => (quellen ?? "").Split(',', StringSplitOptions.TrimEntries).Contains(name);

    /// <summary>
    /// Baut aus den Feldern die erste Nachricht an die KI („Anzahl Karteikarten: 20“ usw.).
    /// Liefert null, wenn kein Themengebiet angegeben ist.
    /// </summary>
    public static string? AnfrageAusFeldern(Felder felder)
    {
        static string Zeile(string? wert, string standard)
        {
            var text = (wert ?? "").ReplaceLineEndings(" ").Trim();
            if (text.Length > MaxZeichenFeld)
                text = text[..MaxZeichenFeld];
            return text.Length == 0 ? standard : text;
        }

        var thema = Zeile(felder.Thema, "");
        if (thema.Length == 0)
            return null;

        var anzahl = Math.Clamp(felder.Anzahl ?? StandardAnzahl, 1, MaxKarten);
        var anfrage =
            $"Anzahl Karteikarten: {anzahl}\n" +
            $"Vorderseite (Sprache): {Zeile(felder.Vorderseite, StandardVorderseite)}\n" +
            $"Rückseite (Sprache): {Zeile(felder.Rueckseite, StandardRueckseite)}\n" +
            $"Themengebiet: {thema}";

        var wuensche = (felder.Wuensche ?? "").Trim();
        if (wuensche.Length > 0)
            anfrage += "\nWeitere Wünsche: " + (wuensche.Length > 1000 ? wuensche[..1000] : wuensche);
        return anfrage;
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
        "Schreibe ALLE gewünschten Karten in einer einzigen Antwort, teile nicht in Blöcke auf und frage nicht nach. " +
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
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxNachrichten * (MaxZeichenAntwort + 200) * 2)
            return new List<Nachricht>();
        try
        {
            var liste = JsonSerializer.Deserialize<List<Nachricht>>(json, JsonOptionen) ?? new List<Nachricht>();
            return liste
                .Where(n => n is not null && (n.Rolle == "user" || n.Rolle == "assistant")
                    && !string.IsNullOrWhiteSpace(n.Inhalt))
                .Select(n => n with
                {
                    Inhalt = n.Inhalt.Length > MaxZeichenAntwort ? n.Inhalt[..MaxZeichenAntwort] : n.Inhalt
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

    // Umlaute nicht als \\u00fc maskieren: hält den Verlauf im Formular klein (Razor maskiert das Attribut ohnehin).
    private static readonly JsonSerializerOptions JsonOptionen = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // „- “, „* “, „• “, „12. “, „12) “ am Zeilenanfang.
    [GeneratedRegex(@"^(?:[-*•]\s+|\d{1,3}[.)]\s+)")]
    private static partial Regex Aufzaehlung();
}
