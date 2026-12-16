using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Karteikarten_WebApp.Services.Semantik;

/// <summary>
/// Spricht mit dem Einbettungsdienst (deploy/einbettung/, Benutzerdienst auf 127.0.0.1:8099).
///
/// Der Dienst wandelt Text in eine Zahlenreihe um, die seine Bedeutung beschreibt. Alles
/// Weitere – Vergleichen, Sortieren, Speichern – passiert hier in C#; der Dienst rechnet nur.
///
/// Wie bei der Rechtschreibprüfung gilt: Läuft er nicht, ist das kein Fehler, sondern nur eine
/// fehlende Zusatzfunktion. Die Suchseite schaltet dann auf die wörtliche Suche zurück.
/// </summary>
public sealed class Einbettungsdienst
{
    private readonly HttpClient _http;
    private readonly ILogger<Einbettungsdienst> _protokoll;
    private readonly string _adresse;
    private readonly int _hoechstTexte;

    /// <summary>Wann zuletzt erfolglos angefragt wurde – schützt vor Warten bei jedem Aufruf.</summary>
    private DateTime _letzterFehlschlag = DateTime.MinValue;
    private readonly TimeSpan _ruhe = TimeSpan.FromSeconds(30);

    public Einbettungsdienst(IConfiguration einstellungen, ILogger<Einbettungsdienst> protokoll)
    {
        _protokoll = protokoll;
        var abschnitt = einstellungen.GetSection("Semantik");
        _adresse = (abschnitt["Adresse"] ?? "http://127.0.0.1:8099").TrimEnd('/');
        _hoechstTexte = abschnitt.GetValue("HoechstTexte", 32);
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(abschnitt.GetValue("ZeitgrenzeSekunden", 60))
        };
    }

    /// <summary>Höchstzahl Texte je Anfrage (der Dienst selbst erlaubt 64).</summary>
    public int HoechstTexte => _hoechstTexte;

    private sealed record Antwort(
        [property: JsonPropertyName("vektoren")] float[][]? Vektoren,
        [property: JsonPropertyName("groesse")] int Groesse);

    private sealed record Zustand(
        [property: JsonPropertyName("modell")] string? Modell,
        [property: JsonPropertyName("groesse")] int Groesse);

    /// <summary>Läuft der Dienst gerade? Fragt höchstens alle 30 Sekunden nach.</summary>
    public async Task<bool> ErreichbarAsync(CancellationToken abbruch = default)
    {
        if (DateTime.UtcNow - _letzterFehlschlag < _ruhe)
            return false;
        try
        {
            var zustand = await _http.GetFromJsonAsync<Zustand>(_adresse + "/gesund", abbruch);
            if (zustand is { Groesse: > 0 })
                return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                      or System.Text.Json.JsonException)
        {
            // Dienst aus oder noch am Laden – kein Grund für einen Eintrag bei jedem Versuch.
        }
        _letzterFehlschlag = DateTime.UtcNow;
        return false;
    }

    /// <summary>
    /// Rechnet Texte zu Vektoren. <paramref name="frage"/> unterscheidet die Suchanfrage vom
    /// gespeicherten Inhalt – das Modell braucht diese Unterscheidung (Vorsilben „query:“ bzw.
    /// „passage:“), sonst wird es deutlich schlechter.
    /// <c>null</c> heißt: Dienst nicht erreichbar oder Antwort unbrauchbar.
    /// </summary>
    public async Task<float[][]?> RechnenAsync(IReadOnlyList<string> texte, bool frage,
        CancellationToken abbruch = default)
    {
        if (texte.Count == 0 || texte.Count > 64)
            return null;
        if (DateTime.UtcNow - _letzterFehlschlag < _ruhe)
            return null;

        try
        {
            // Bewusst erst in eine Zeichenkette und dann senden, nicht PostAsJsonAsync:
            // dabei kennt HttpClient die Laenge im Voraus und setzt "Content-Length".
            // PostAsJsonAsync weiss sie nicht und zerstueckelt die Anfrage stattdessen
            // ("Transfer-Encoding: chunked"). Der Dienst liest aber nur "Content-Length"
            // und wies deshalb jede Anfrage mit 413 ab - die Suche bekam nie Vektoren.
            var rumpf = JsonSerializer.Serialize(new { texte, art = frage ? "frage" : "inhalt" });
            using var inhalt = new StringContent(rumpf, Encoding.UTF8, "application/json");
            using var antwort = await _http.PostAsync(_adresse + "/einbetten", inhalt, abbruch);
            if (!antwort.IsSuccessStatusCode)
            {
                _protokoll.LogWarning("Einbettungsdienst antwortete mit {Code}.", (int)antwort.StatusCode);
                _letzterFehlschlag = DateTime.UtcNow;
                return null;
            }

            var daten = await antwort.Content.ReadFromJsonAsync<Antwort>(abbruch);
            if (daten?.Vektoren is null || daten.Vektoren.Length != texte.Count)
            {
                _protokoll.LogWarning("Einbettungsdienst lieferte {Anzahl} statt {Soll} Vektoren.",
                    daten?.Vektoren?.Length ?? -1, texte.Count);
                return null;
            }
            return daten.Vektoren;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                      or System.Text.Json.JsonException)
        {
            _letzterFehlschlag = DateTime.UtcNow;
            return null;
        }
    }

    /// <summary>
    /// Ähnlichkeit zweier Vektoren. Beide kommen auf Länge 1 aus dem Dienst, deshalb ist das
    /// Skalarprodukt bereits die Kosinus-Ähnlichkeit: 1 = dasselbe, 0 = nichts miteinander zu tun.
    /// </summary>
    public static double Aehnlichkeit(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length)
            return 0;
        double summe = 0;
        for (var i = 0; i < a.Length; i++)
            summe += a[i] * (double)b[i];
        return summe;
    }
}
