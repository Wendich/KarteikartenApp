namespace Karteikarten_WebApp.Services.Vereinfachung;

/// <summary>
/// Schreibt einen Text in einfache Sprache um – kurze Sätze, bekannte Wörter, ein Gedanke je
/// Satz. Gedacht für lange Notizen und für Karteikarten, deren Rückseite zu verschachtelt ist.
///
/// Anders als Vorlesen, Rechtschreibprüfung und Übersetzer braucht das hier wirklich ein
/// Sprachmodell: Umschreiben ist keine Umrechnung, sondern Verstehen. Benutzt wird deshalb das
/// ohnehin vorhandene eigene Modell (<see cref="LokaleKi"/>) mit dem Standardmodell aus den
/// Einstellungen – also dasselbe, das auch der KI-Chat verwendet.
///
/// Wichtig für die Erwartung des Benutzers: Ist gerade ein anderes Modell auf der Grafikkarte
/// (z. B. durch die KI-Karteikarten), lädt der Server erst um. Das dauert. Die Seite sagt das
/// dazu und das Band „Wofür wird die Grafikkarte gerade benutzt?“ zeigt es an.
/// </summary>
public sealed class Vereinfachung
{
    private readonly LokaleKi _lokal;
    private readonly Modellmitschrift _mitschrift;
    private readonly ILogger<Vereinfachung> _protokoll;
    private readonly int _hoechstZeichen;
    private readonly int _zeitgrenzeSekunden;
    private readonly SemaphoreSlim _bremse;

    /// <summary>
    /// Die Anweisung an das Modell. Bewusst knapp und als Regelliste: Lange Erklärungen
    /// verleiten kleinere Modelle dazu, den Text zu kommentieren statt ihn umzuschreiben.
    /// </summary>
    private const string Anweisung = """
        Du schreibst Texte in einfache Sprache um.

        Regeln:
        - Kurze Sätze, höchstens 12 Wörter. Ein Gedanke je Satz.
        - Gewöhnliche Wörter. Ein nötiges Fachwort erklärst du in Klammern dahinter.
        - Aktiv statt passiv, keine Schachtelsätze, keine Abkürzungen.
        - Alle Angaben des Textes bleiben erhalten. Du erfindest nichts dazu.
        - Du behältst die Sprache des Textes bei (deutscher Text bleibt deutsch).
        - Gliederungen und Aufzählungen bleiben Gliederungen und Aufzählungen.

        Du antwortest ausschließlich mit dem umgeschriebenen Text. Keine Vorrede, keine
        Erklärung, keine Anführungszeichen um den Text.
        """;

    public Vereinfachung(LokaleKi lokal, Modellmitschrift mitschrift, IConfiguration einstellungen,
        ILogger<Vereinfachung> protokoll)
    {
        _lokal = lokal;
        _mitschrift = mitschrift;
        _protokoll = protokoll;
        var abschnitt = einstellungen.GetSection("Vereinfachung");
        _hoechstZeichen = abschnitt.GetValue("HoechstZeichen", 6000);
        // 90 Sekunden wie beim Übersetzer: Cloudflare bricht nach 100 Sekunden ab.
        _zeitgrenzeSekunden = abschnitt.GetValue("ZeitgrenzeSekunden", 90);
        // Die Grafikkarte hat einen Rechenplatz – mehr als zwei gleichzeitig bringt nichts.
        _bremse = new SemaphoreSlim(Math.Max(1, abschnitt.GetValue("Gleichzeitig", 2)));
    }

    /// <summary>Höchstlänge eines Textes je Aufruf (die Seite richtet sich danach).</summary>
    public int HoechstZeichen => _hoechstZeichen;

    /// <summary>true, wenn der Server überhaupt ein eigenes Modell anbietet.</summary>
    public bool Verfuegbar => _lokal.Eingerichtet && _lokal.StandardModell.Length > 0;

    /// <summary>Darf dieses Konto die Funktion benutzen? (Gleiche Freigabe wie der KI-Chat.)</summary>
    public bool DarfNutzen(string? benutzer) => Verfuegbar && _lokal.DarfNutzen(benutzer);

    /// <summary>
    /// Schreibt den Text um. <c>null</c> heißt: nicht eingerichtet, zu lang, leer, oder der
    /// Lauf ist schiefgegangen – die Seite macht daraus einen Hinweis, keinen Absturz.
    /// </summary>
    public async Task<string?> UmschreibenAsync(string? text, string? benutzer, CancellationToken abbruch)
    {
        if (!DarfNutzen(benutzer))
            return null;

        var sauber = (text ?? "").Trim();
        if (sauber.Length == 0 || sauber.Length > _hoechstZeichen)
            return null;

        await _bremse.WaitAsync(abbruch);
        var stoppuhr = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
            frist.CancelAfter(TimeSpan.FromSeconds(_zeitgrenzeSekunden));

            // Reichlich Platz für die Antwort: Einfache Sprache braucht mehr Sätze als das
            // Original, also eher mehr Tokens als der Eingabetext.
            var tokens = Math.Clamp(sauber.Length, 256, 16000);

            var antwort = await AiClient.SendeAsync(
                LokaleKi.Kennung,
                _lokal.BaseUrl,
                _lokal.ApiKey,
                _lokal.StandardModell,
                [("user", sauber)],
                Anweisung,
                new AiParameter { DenkAufwand = "aus", Temperatur = 0.3, MaxTokens = tokens });

            var ergebnis = Aufraeumen(antwort.Text);
            _mitschrift.Festhalten(benutzer, Modellmitschrift.DienstEinfacheSprache, LokaleKi.Kennung,
                _lokal.StandardModell, antwort.TokensEin, antwort.TokensAus,
                stoppuhr.ElapsedMilliseconds, ergebnis.Length > 0, "leere Antwort");
            return ergebnis.Length == 0 ? null : ergebnis;
        }
        catch (OperationCanceledException)
        {
            _mitschrift.Festhalten(benutzer, Modellmitschrift.DienstEinfacheSprache, LokaleKi.Kennung,
                _lokal.StandardModell, dauerMs: stoppuhr.ElapsedMilliseconds, erfolg: false,
                hinweis: "abgebrochen oder Zeitgrenze");
            throw;
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Das Vereinfachen ist schiefgegangen.");
            _mitschrift.Festhalten(benutzer, Modellmitschrift.DienstEinfacheSprache, LokaleKi.Kennung,
                _lokal.StandardModell, dauerMs: stoppuhr.ElapsedMilliseconds, erfolg: false,
                hinweis: ex.GetType().Name);
            return null;
        }
        finally
        {
            _bremse.Release();
        }
    }

    /// <summary>
    /// Nimmt die üblichen Zutaten wieder heraus, die Modelle trotz Anweisung voranstellen:
    /// einen Codeblock um die Antwort oder eine Zeile wie „Hier ist der Text:“.
    /// </summary>
    private static string Aufraeumen(string? antwort)
    {
        var text = (antwort ?? "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var ersterUmbruch = text.IndexOf('\n');
            if (ersterUmbruch > 0)
                text = text[(ersterUmbruch + 1)..];
            if (text.EndsWith("```", StringComparison.Ordinal))
                text = text[..^3];
            text = text.Trim();
        }

        var zeilen = text.ReplaceLineEndings("\n").Split('\n');
        if (zeilen.Length > 1)
        {
            var erste = zeilen[0].Trim();
            // Eine kurze Zeile, die mit Doppelpunkt endet, ist keine einfache Sprache,
            // sondern eine Ansage ans Publikum.
            if (erste.EndsWith(':') && erste.Length < 60)
                text = string.Join("\n", zeilen.Skip(1)).TrimStart();
        }

        return text.Trim();
    }
}
