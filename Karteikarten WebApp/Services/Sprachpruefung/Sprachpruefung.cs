using System.Text.Json;

namespace Karteikarten_WebApp.Services.Sprachpruefung;

/// <summary>
/// Rechtschreib- und Grammatikprüfung für Karteikarten und Notizen.
///
/// Die Arbeit macht LanguageTool, das als eigener Benutzerdienst auf 127.0.0.1:8097 läuft
/// (deploy/sprachpruefung/). Dieser Dienst ist nur das Bindeglied: Er schickt den Text hin,
/// räumt die Antwort auf und gibt der Seite genau das, was sie anzeigen muss.
///
/// Warum das für eine Lernseite wichtig ist: Ein Tippfehler auf einer Karteikarte wird
/// mitgelernt. Der Browser unterkringelt zwar Wörter in Eingabefeldern, sagt aber nicht,
/// was falsch ist, und Grammatik prüft er gar nicht.
///
/// Was LanguageTool hier NICHT kann: Verwechslungen wie „das/dass“ brauchen die n-Gramm-Daten
/// (mehrere Gigabyte), die bewusst nicht mitgeladen werden. Tippfehler und viele
/// Grammatikregeln findet es auch ohne sie.
/// </summary>
public class Sprachpruefung
{
    private readonly HttpClient _client;
    private readonly string _adresse;
    private readonly int _hoechstZeichen;
    private readonly bool _aktiv;
    private readonly HashSet<string> _uebergehen;
    private readonly ILogger<Sprachpruefung> _protokoll;

    /// <summary>Nach einem Ausfall eine Minute Ruhe, statt jedes Mal in den Zeitablauf zu laufen.</summary>
    private DateTime _ruheBis = DateTime.MinValue;

    /// <summary>
    /// Sprachkürzel der Karte → Kennung bei LanguageTool. „auto“ lässt LanguageTool selbst
    /// raten; bei ganzen Sätzen klappt das gut, bei einzelnen Vokabeln naturgemäß nicht immer –
    /// deshalb sagt die Antwort, als welche Sprache geprüft wurde.
    /// </summary>
    private static readonly Dictionary<string, string> Sprachen = new(StringComparer.OrdinalIgnoreCase)
    {
        ["de"] = "de-DE",
        ["en"] = "en-US",
        ["es"] = "es",
        ["fr"] = "fr"
    };

    public Sprachpruefung(IConfiguration einstellungen, ILogger<Sprachpruefung> protokoll)
    {
        _protokoll = protokoll;
        var abschnitt = einstellungen.GetSection("Sprachpruefung");
        _adresse = (abschnitt["Adresse"] ?? "http://127.0.0.1:8097").TrimEnd('/');
        _aktiv = abschnitt.GetValue("Aktiv", true);
        // 12000 Zeichen sind auch in server.properties als maxTextLength eingetragen; längere
        // Notizen werden gekürzt geprüft, statt eine Fehlermeldung zu bekommen.
        _hoechstZeichen = abschnitt.GetValue("HoechstZeichen", 12000);
        // Diese Regeln stören bei Karteikarten mehr, als sie nützen: Eine Karte ist oft nur
        // „das Haus“ – kein Satz, also weder mit großem Anfangsbuchstaben noch mit Punkt am Ende.
        _uebergehen = (abschnitt["Uebergehen"] ?? "UPPERCASE_SENTENCE_START,PUNCTUATION_PARAGRAPH_END,WHITESPACE_RULE")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _client = new HttpClient { Timeout = TimeSpan.FromSeconds(abschnitt.GetValue("ZeitgrenzeSekunden", 30)) };
    }

    /// <param name="Von">Stelle im geprüften Text (in Zeichen, ab 0).</param>
    /// <param name="Laenge">Länge der beanstandeten Stelle in Zeichen.</param>
    /// <param name="Text">Was dort steht.</param>
    /// <param name="Nachricht">Erklärung von LanguageTool, auf Deutsch bzw. in der Sprache des Textes.</param>
    /// <param name="Art">Kurze Einordnung für die Anzeige: Rechtschreibung, Grammatik, …</param>
    /// <param name="Vorschlaege">Höchstens fünf Verbesserungsvorschläge.</param>
    public record Fund(int Von, int Laenge, string Text, string Nachricht, string Art, string[] Vorschlaege);

    /// <param name="Sprache">Als welche Sprache geprüft wurde (Klartext, z. B. „Deutsch (Deutschland)“).</param>
    /// <param name="Funde">Die Beanstandungen, in der Reihenfolge des Textes.</param>
    public record Ergebnis(string Sprache, IReadOnlyList<Fund> Funde);

    /// <summary>true, solange der Dienst nicht gerade als ausgefallen gilt.</summary>
    public bool Aktiv => _aktiv && DateTime.UtcNow >= _ruheBis;

    /// <summary>
    /// Prüft den Text. <c>null</c> heißt: nichts zu prüfen oder der Dienst antwortet nicht –
    /// die Seite sagt dann, dass die Prüfung gerade nicht geht, und ändert sonst nichts.
    /// </summary>
    /// <param name="text">Der Text, genau wie er im Feld steht (die Stellen beziehen sich darauf).</param>
    /// <param name="sprache">Sprachkürzel der Kartenseite (de, en, es, fr) oder „auto“.</param>
    public async Task<Ergebnis?> PruefenAsync(string? text, string? sprache, CancellationToken abbruch)
    {
        if (!Aktiv || string.IsNullOrWhiteSpace(text))
            return null;

        var zuPruefen = text.Length > _hoechstZeichen ? text[.._hoechstZeichen] : text;
        var kennung = Sprachen.TryGetValue((sprache ?? "").Trim(), out var k) ? k : "auto";

        try
        {
            var antwort = await _client.PostAsync($"{_adresse}/v2/check",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["language"] = kennung,
                    ["text"] = zuPruefen
                }), abbruch);

            if (!antwort.IsSuccessStatusCode)
            {
                _protokoll.LogWarning("LanguageTool antwortete mit {Code}.", (int)antwort.StatusCode);
                return null;
            }

            using var strom = await antwort.Content.ReadAsStreamAsync(abbruch);
            using var baum = await JsonDocument.ParseAsync(strom, cancellationToken: abbruch);
            return Auswerten(baum.RootElement, zuPruefen);
        }
        catch (OperationCanceledException) when (!abbruch.IsCancellationRequested)
        {
            // Zeitgrenze von HttpClient: der Dienst lädt vielleicht gerade die Regeln einer Sprache.
            _protokoll.LogWarning("LanguageTool hat nicht rechtzeitig geantwortet.");
            return null;
        }
        catch (HttpRequestException ex)
        {
            // Dienst gar nicht da (nicht eingerichtet, abgestürzt, neu gestartet).
            _ruheBis = DateTime.UtcNow.AddMinutes(1);
            _protokoll.LogWarning(ex, "LanguageTool ist nicht erreichbar ({Adresse}).", _adresse);
            return null;
        }
    }

    private Ergebnis Auswerten(JsonElement wurzel, string geprueft)
    {
        var sprache = wurzel.TryGetProperty("language", out var spr) && spr.TryGetProperty("name", out var name)
            ? name.GetString() ?? "" : "";

        var funde = new List<Fund>();
        if (wurzel.TryGetProperty("matches", out var treffer) && treffer.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in treffer.EnumerateArray())
            {
                var regel = t.TryGetProperty("rule", out var r) ? r : default;
                var regelId = regel.ValueKind == JsonValueKind.Object && regel.TryGetProperty("id", out var id)
                    ? id.GetString() ?? "" : "";
                if (_uebergehen.Contains(regelId))
                    continue;

                var von = t.TryGetProperty("offset", out var o) ? o.GetInt32() : 0;
                var laenge = t.TryGetProperty("length", out var l) ? l.GetInt32() : 0;
                if (von < 0 || laenge <= 0 || von + laenge > geprueft.Length)
                    continue;

                var vorschlaege = new List<string>();
                if (t.TryGetProperty("replacements", out var ersatz) && ersatz.ValueKind == JsonValueKind.Array)
                    foreach (var e in ersatz.EnumerateArray().Take(5))
                        if (e.TryGetProperty("value", out var wert) && wert.GetString() is { Length: > 0 } s)
                            vorschlaege.Add(s);

                funde.Add(new Fund(
                    von, laenge,
                    geprueft.Substring(von, laenge),
                    (t.TryGetProperty("message", out var m) ? m.GetString() : null) ?? "",
                    ArtBenennen(regel),
                    vorschlaege.ToArray()));
            }
        }
        return new Ergebnis(sprache, funde);
    }

    /// <summary>Einordnung von LanguageTool (englisch) in ein deutsches Wort für die Anzeige.</summary>
    private static string ArtBenennen(JsonElement regel)
    {
        var art = regel.ValueKind == JsonValueKind.Object && regel.TryGetProperty("issueType", out var i)
            ? i.GetString() ?? "" : "";
        return art switch
        {
            "misspelling" => "Rechtschreibung",
            "grammar" => "Grammatik",
            "typographical" => "Zeichensetzung",
            "whitespace" => "Abstände",
            "style" or "register" => "Stil",
            "duplication" => "Doppelt",
            "inconsistency" => "Uneinheitlich",
            _ => "Hinweis"
        };
    }
}
