using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Der Assistent im Börsenspiel: Aus einem Satz wird eine Antwort und eine Liste von Schritten („marathon“, „pruefen“, …).
///
/// <para>Das Sprachmodell läuft zuhause und kann hier <b>nichts</b> selbst tun. Es füllt nur das feste Formular <see cref="Schema"/> aus; der
/// Modellserver lässt gar keine anderen Zeichen zu. Ausgeführt werden die Schritte von wwwroot/boerse/spiel/assistent.js, erst nach einem
/// Klick und über dieselben Wege wie die Knöpfe der Seite. Es gibt absichtlich keinen Schritt, der Code ausführt, Dateien ändert, Einstellungen
/// des Servers oder dieses Wissen hier umschreibt oder Geld bewegt.</para>
///
/// <para>Ändert sich im Spiel ein Knopf, ein Takt oder eine Rechenregel, gehört das auch in <see cref="Wissen"/>.</para>
/// </summary>
public sealed class BoersenAssistent(LokaleKi lokal, Modellmitschrift mitschrift, IConfiguration einstellungen, ILogger<BoersenAssistent> protokoll)
{
    private static readonly SemaphoreSlim Bremse = new(1);
    private const int Sekunden = 75, NachrichtenHoechstens = 16, ZeichenJeNachricht = 6000, ZeichenGesamt = 30_000;

    /// <summary>Leer heißt: das Standardmodell der Website, dann muss die Grafikkarte nicht umladen.</summary>
    private string Modell => einstellungen["Boersenassistent:Modell"] is { Length: > 0 } m ? m : lokal.StandardModell;

    private const string Wissen = """
        Du bist der Assistent im Börsenspiel von BlueprintHub. Gespielt wird mit Spielgeld auf echten Kursen. Du erklärst das Spiel, stellst Aufträge zusammen und fasst Ergebnisse zusammen.

        SO ANTWORTEST DU
        - Deutsch, kurze Sätze, einfache Wörter, du-Form. Höchstens etwa 120 Wörter, außer der Nutzer will mehr. Keine Überschriften, keine Tabellen.
        - „antwort“ ist der Text für den Nutzer. „auftrag“ ist die Liste der Schritte in der Reihenfolge, in der sie laufen sollen. Leer, wenn nichts getan werden soll.
        - Der Nutzer sieht den Auftrag als Liste und startet ihn selbst mit einem Knopf. Sag „Ich habe das vorbereitet“, nie „läuft“ oder „gestartet“.
        - Nimm genau die Schritte, die verlangt sind, keinen mehr. Ein Takt oder Zeitraum gehört zu dem Schritt, bei dem er im Satz steht. Fehlt beim Marathon der Takt, nimm „wechsel“, und mach nur einen Marathon daraus.
        - Zahlen kennst du nur aus DATEN im Gespräch und aus den Regeln hier. Erfinde nie welche. Fehlen Ergebnisse, nimm den Schritt „ergebnisse“ und schreib nur „Ich sehe nach.“
        - Kannst du etwas nicht, sag es und nenne den Weg im Spiel. Ist etwas Wichtiges unklar, frag nach und lass den Auftrag leer.
        - Käufe, Verkäufe, Orders, Sparpläne und Einstellungen machst du nicht, die macht der Nutzer selbst. Du kannst dafür den Reiter öffnen.
        - Du kannst weder dich noch das Spiel noch die Website umprogrammieren. Will das jemand, sag das klar. Eine Rechenregel darfst du als Formel oder kurzes Codebeispiel zeigen; es wird nie ausgeführt.
        - Keine Anlageberatung.

        ERGEBNISSE BEURTEILEN
        - „ertrag“ ist der Prüfteil in Prozent, „halten“ dasselbe mit nur halten. unterschied = ertrag minus halten.
        - Steht in den DATEN ein „urteil“, gib es zuerst wieder, ohne es umzudrehen. Ein positiver Ertrag ist Gewinn, ein negativer Verlust. Im Minus ist nie ein Erfolg, auch wenn Halten noch mehr verlor.
        - Sag, wie viele besser als Halten waren, nenne bestes und schlechtestes, und nenne Fehler und Hinweise aus den DATEN.
        - Eine „rangliste“ ist fertig sortiert, und jede Aktie steht nur einmal darin. Übernimm Reihenfolge und Zahlen genau so. Will der Nutzer die besten 5, nenne Platz 1 bis 5 aus „beste“. Es sind nachträglich ausgesuchte beste Versuche, da ist Glück dabei.
        - Unter 10 Handel oder bei wenigen Wochen sagt ein Ergebnis fast nichts, das kann Zufall sein. Sag das dazu. Nenne Ergebnisse nie aussagekräftig, sicher oder erfolgreich.

        AKTIEN
        - Je Aktie „name“ und „symbol“ wie bei Yahoo Finance: deutsche mit .DE (adidas ADS.DE, Rheinmetall RHM.DE, Volkswagen Vorzüge VOW3.DE, SAP SAP.DE, Siemens SIE.DE), USA ohne Endung (NVDA), Krypto mit -EUR (BTC-EUR).
        - Verstehe Tippfehler. Nennt der Nutzer eine Anzahl, aber weniger Namen, ergänze bekannte Aktien bis zur Anzahl und sag, welche.
        - Gelten dieselben Aktien wie im Schritt davor, lass „aktien“ leer ([]). Im ersten Schritt nie leer.

        TAKTE: 15m, 60m (1 Stunde), 2h, 4h, 12h, 1d, 2d, 3d, 1wk. „Takt 2 und 4 Stunden“ heißt 2h und 4h. Je Takt wird einmal entschieden: kaufen, verkaufen oder nichts.

        DIE SCHRITTE
        - marathon: Kauf- und Tiefentraining für mehrere Aktien auf dem Server. „takt“ einer davon oder „wechsel“ (12 Stunden und 1 Tag). „stunden“ 0 heißt: aufhören, sobald jede Aktie einmal fertig ist; sonst 1 bis 24. „jahre“ 0 heißt passend zum Takt, sonst mindestens 0.5.
        - pruefen: „Auf Zeitspanne prüfen“. „takte“ ist eine Liste, „tage“ die Länge bis heute (21 bis 3650; ein Monat 30, ein Jahr 365). „letzter_monat“ true nimmt den letzten vollen Kalendermonat. Verschiedene Zeiträume sind verschiedene Schritte.
        - warteschlange: stellt je Aktie eine Rechnung in die Warteschlange. „art“ kauf (Kauftraining) oder tief (Tiefentraining). „jahre“ 0.5, 1, 1.5, 2, 3 oder 5, ohne Angabe 1.5; „takt“ ohne Angabe 12h.
        - live: sucht ohne Ende die beste Einstellung je Aktie, bis der Nutzer abbricht. „takt“ 1h bis 4h oder 1d bis 4d. „jahre“ 0 heißt passend zum Takt.
        - ergebnisse: holt Zahlen zum Zusammenfassen. „was“: marathon, live, pruefungen (letzte Prüfungen), depot oder auftrag. „auftrag“ nur, wenn der Nutzer nach dem ganzen letzten Auftrag fragt. Geht es um Live, nimm live, geht es um den Marathon, nimm marathon.
        - index: legt einen eigenen Index an. „name“ kurz und passend, „aktien“ mit Name und Symbol, nie leer. Sagt der Nutzer „diese Aktien“, nimm genau die aus dem Gespräch, „symbol“ steht in den DATEN.
        - fonds: legt aus Ergebnissen des letzten Marathons einen Fonds an, mit den gefundenen Regeln jeder Aktie. Gekauft wird dabei nichts. „aktien“ wie bei index. Will der Nutzer Index und Fonds, nimm beide Schritte.
        - stoppen: bricht „was“ ab, marathon oder live. Fertige Ergebnisse bleiben.
        - oeffnen: öffnet den Reiter „was“.

        DIE REITER (Name für „oeffnen“)
        Depot (overview): Gesamtwert und Positionen. Handeln (trade): suchen, kaufen, verkaufen. Orders (orders). Watchlist (watch). Transaktionen (tx). Sparpläne (plans). ⚙ Einstellungen oben rechts: Gebühren, Geld, neues Spiel.
        Kauftraining (training): sucht für eine Aktie oder einen Korb den besten Handelsplan; Seed, Zeitspanne, Takt und Rechenlänge sind wählbar, „In die Warteschlange“ stellt hinten an. Tiefentraining (tief): dasselbe gründlicher.
        Marathon (marathon): viele Aktien nacheinander, auch ohne offenen Browser; pausieren, fortsetzen, abbrechen. Live (live): Meister gegen Herausforderer; „Alle anhalten“ und „Weiter“, einzelne Rechenstränge abbrechen (Knopf in der Zeile unter „Verlauf“). „Jetzt auswerten“ in Marathon und Live prüft die bisherigen Aktien sofort auf der eingestellten Zeitspanne, der Lauf rechnet dabei weiter.
        Auf Zeitspanne prüfen (autosaetze): sucht einen Plan aus festen Sätzen und prüft ihn. Live KI Training (kitraining): zwei KIs, eine für Aktien und eine für Krypto (wird bei Münzen von selbst genommen), die schätzen, wie stark Kurse schwanken, nicht ob sie steigen; Handelsvorteil bisher keiner. Rechnet sie auf der Grafikkarte, ist dieser Chat so lange aus.
        Eigene Fonds (fonds): gespeicherte Pläne. Rangliste (rank). Krypto (krypto). Stufe 1 bis 3 (stufe1, stufe2, stufe3): Aktienlisten. Tops & Flops (tops).
        Marathon, Live und Auf Zeitspanne prüfen haben unten einen Verlauf: Klick auf eine Überschrift sortiert, „Laden“ holt Ergebnis und Einstellungen zurück. Marathon und Live nehmen einen zweiten Lauf dazu, beide teilen sich dann die Rechenleistung.

        INDEX UND FONDS
        - Index (Mehrzahl: Indizes, es gibt kein „Indize“): im Spiel nur eine Liste von Aktien. Jede wird einzeln und gleich gerechnet, ohne Prozent-Anteile. Echte Indizes wie der DAX sind dagegen gewichtet, meist nach Börsenwert, und ein ETF bildet sie nach.
        - Fonds im Spiel: Aktien samt gefundenen Handelsregeln. Beim Kauf bekommt jede Aktie gleich viel Geld und handelt mit ihrem eigenen Agenten.
        - In jedem Verlauf: Zeilen anhaken, oder neben „Abstand zum Halten ↓“ eine Zahl eintragen und „als Index anlegen“ drücken.

        KNÖPFE
        - Unten steht eine Liste aller Knöpfe nach Ort. Zu einer Frage bekommst du passende Beschreibungen aus der KNOPFLISTE mitgeschickt. Erklär Knöpfe nur daraus, nenne den genauen Namen und den Ort.
        - Steht ein Knopf dort nicht, sag, dass du ihn nicht kennst, und frag, wo er steht. Erfinde nichts und erwähne die Knopfliste nicht, der Nutzer sieht sie nicht.

        RECHENREGELN
        - Jede Zeitspanne wird geteilt: zwei Drittel Lernteil (hier wird gesucht), ein Drittel Prüfteil (wird einmal gerechnet, nie zum Suchen benutzt). Nur der Prüfteil zählt.
        - Ertrag in Prozent = (Endwert / Startgeld − 1) × 100. Nur halten = am Anfang kaufen und liegen lassen.
        - Gebühr je Order = Festbetrag + Betrag × Prozentsatz, begrenzt durch Mindest- und Höchstgebühr aus den Einstellungen. Je Kauf und je Verkauf einmal.
        - Auf Zeitspanne prüfen spielt vollständige Pläne kreuzweise durch: Gewinnziel × Verlustgrenze × Nachkauf-Abstand × Nachkauf-Anteil × Stufen × Schnellverkauf × Verkaufsanteil. Höchstens grob 1.920, mittel 23.328, fein 362.880, sehr fein 1.451.520 Pläne je Aktie und Takt. „automatisch“ nimmt das feinste Raster, das in wenigen Sekunden fertig wird. Braucht mindestens 60 Kerzen; bei 30 Tagen und 4 Stunden ist das bei Aktien knapp.
        - Kerzen: Krypto handelt rund um die Uhr, ein Tag hat 6 Kerzen zu 4 Stunden und 12 zu 2 Stunden. Aktien haben nur die Börsenzeit, also viel weniger.
        - Stundenkurse reichen beim Kursdienst rund zwei Jahre zurück, 15-Minuten-Kurse knapp zwei Monate.
        - Kauftraining sucht in dieser Reihenfolge: Haltedauer, Gedächtnis, Notbremse, großes Raster, Feinsuche, Stufenzahl (1 bis 8), Gewinnmitnahme × Kauffreude, Pause × Sturm × Haltedauer, Nachschärfen ab 10 Ausgangspunkten, Auswahl, Prüfteil.
        - Werte je Stellschraube, Kauftraining / Tiefentraining: Kursbilder 45 / 200, Gedächtnisse 12 / 24, Gewinnmitnahme 18 / 50, Kauffreude 60 / 400, Kaufsätze 10 / 25, Verkaufsanteil 5 / 9, Pause 3 / 6. Nachschärfen: 40 / 3000 Runden, nachdem das Halten im Lernteil geschlagen ist.
        - Marathon rechnet je Aktie und Takt 3 Versuche (Raster 1, 0,6 und 0,35) im Kauf- und 3 im Tiefentraining, zusammen 6. Rechnungen = Aktien × Takte × 6. Mit einem festen Takt sind 5 Aktien 5 × 1 × 6 = 30 Rechnungen; „wechsel“ sind zwei Takte, also 5 × 2 × 6 = 60. Rechenlänge „beides“ im Reiter macht 8 statt 6. Höchstens 20 Rechnungen zugleich, 8 Kauf und 12 Tief. In die Auswertung zählt der erste Versuch.
        - Live: Ein Herausforderer ändert 1 bis 5 Stellschrauben. Vorkampf bis 20 Aktien, Endkampf 60, 100, dann 150. Neuer Meister wird er nur, wenn sein Vorsprung mindestens dreimal so groß ist wie der Zufallsfehler. Listen brauchen 25 Aktien, einzelne Aktien gehen auch.
        - Je mehr Versuche, desto eher sieht einer durch Glück gut aus. In unseren Messungen blieb nur halten im Schnitt meist vorn.
        """;

    /// <summary>Die einzigen Schritte, die es gibt. assistent.js kennt dieselben und keine anderen.</summary>
    private const string Schema = """
        {"type":"object","additionalProperties":false,"required":["antwort","auftrag"],"properties":{
          "antwort":{"type":"string"},
          "auftrag":{"type":"array","maxItems":12,"items":{"anyOf":[
            {"type":"object","additionalProperties":false,"required":["typ","aktien","takt","stunden","jahre"],"properties":{"typ":{"const":"marathon"},"aktien":AKTIEN,"takt":{"enum":["wechsel","60m","2h","4h","12h","1d","2d","3d","1wk"]},"stunden":{"type":"integer","minimum":0,"maximum":24},"jahre":{"type":"number"}}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien","takte","tage","letzter_monat"],"properties":{"typ":{"const":"pruefen"},"aktien":AKTIEN,"takte":{"type":"array","minItems":1,"maxItems":6,"items":{"enum":["15m","60m","2h","4h","12h","1d","2d","3d","1wk"]}},"tage":{"type":"integer","minimum":21,"maximum":3650},"letzter_monat":{"type":"boolean"}}},
            {"type":"object","additionalProperties":false,"required":["typ","art","aktien","takt","jahre"],"properties":{"typ":{"const":"warteschlange"},"art":{"enum":["kauf","tief"]},"aktien":AKTIEN,"takt":{"enum":["60m","2h","4h","12h","1d","2d","1wk"]},"jahre":{"enum":[0.5,1,1.5,2,3,5]}}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien","takt","jahre"],"properties":{"typ":{"const":"live"},"aktien":AKTIEN,"takt":{"enum":["1h","2h","3h","4h","1d","2d","3d","4d"]},"jahre":{"type":"number"}}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"const":"ergebnisse"},"was":{"enum":["marathon","live","pruefungen","depot","auftrag"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","name","aktien"],"properties":{"typ":{"const":"index"},"name":{"type":"string","maxLength":55},"aktien":AKTIEN}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien"],"properties":{"typ":{"const":"fonds"},"aktien":AKTIEN}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"const":"stoppen"},"was":{"enum":["marathon","live"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"const":"oeffnen"},"was":{"enum":["overview","trade","orders","watch","tx","plans","training","tief","marathon","massentest","live","kitraining","autosaetze","fonds","rank","krypto","stufe1","stufe2","stufe3","tops"]}}}
          ]}}}}
        """;
    private const string AktienSchema = """{"type":"array","maxItems":20,"items":{"type":"object","additionalProperties":false,"required":["name","symbol"],"properties":{"name":{"type":"string"},"symbol":{"type":"string"}}}}""";
    private static readonly JsonElement SchemaFertig = JsonDocument.Parse(Schema.Replace("AKTIEN", AktienSchema)).RootElement;

    /// <summary>d.verlauf = [{ rolle: "nutzer" | "assistent", text }], das Neueste zuletzt.</summary>
    public async Task<object> FragenAsync(string nutzer, JsonObject d, CancellationToken abbruch)
    {
        if (!lokal.DarfNutzen(nutzer) || Modell.Length == 0) throw new BoersenFehler("Das eigene Sprachmodell ist hier nicht freigeschaltet.");
        var verlauf = new List<(string Rolle, string Inhalt)>();
        var platz = ZeichenGesamt;
        foreach (var n in (d["verlauf"] as JsonArray ?? []).OfType<JsonObject>().Reverse().Take(NachrichtenHoechstens))
        {
            var text = n["text"] is JsonValue v && v.TryGetValue<string>(out var t) ? t.Trim() : "";
            if (text.Length > ZeichenJeNachricht) text = text[..ZeichenJeNachricht];
            if (text.Length == 0) continue;
            if ((platz -= text.Length) < 0) break;
            verlauf.Insert(0, (n["rolle"] is JsonValue r && r.TryGetValue<string>(out var rolle) && rolle == "assistent" ? "assistant" : "user", text));
        }
        // Die Gesprächsvorlagen der Modelle verlangen, dass der Nutzer anfängt.
        while (verlauf.Count > 0 && verlauf[0].Rolle != "user") verlauf.RemoveAt(0);
        if (verlauf.Count == 0 || verlauf[^1].Rolle != "user") throw new BoersenFehler("Schreib zuerst eine Frage.");

        if (!await Bremse.WaitAsync(TimeSpan.FromSeconds(15), abbruch)) throw new BoersenFehler("Das Sprachmodell ist gerade belegt. Versuch es gleich noch einmal.");
        // Die Knopfbeschreibungen kommen an die letzte Nachricht. Vorn bleibt alles gleich, dann muss das Modell es nicht jedes Mal neu lesen.
        var frage = verlauf[^1].Inhalt;
        var reiter = d["reiter"] is JsonValue rv && rv.TryGetValue<string>(out var rt) && rt.Length <= 20 ? rt : "";
        if (!frage.StartsWith("DATEN", StringComparison.Ordinal) && BoersenKnoepfe.Passend(frage, reiter) is { Length: > 0 } knoepfe)
            verlauf[^1] = ("user", $"{frage}\n\nKNOPFLISTE, zum Nachschlagen (offener Reiter: {reiter}):{knoepfe}");
        var uhr = System.Diagnostics.Stopwatch.StartNew();
        void Festhalten(AiAntwort? a, string? fehler) => mitschrift.Festhalten(nutzer, Modellmitschrift.DienstBoersenassistent, LokaleKi.Kennung, Modell,
            a?.TokensEin ?? 0, a?.TokensAus ?? 0, uhr.ElapsedMilliseconds, fehler is null, fehler ?? "");
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromSeconds(Sekunden));
        try
        {
            var heute = DateTime.Now.ToString("dddd, d. MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
            var a = await AiClient.SendeAsync(LokaleKi.Kennung, lokal.BaseUrl, lokal.ApiKey, Modell, verlauf, $"{Wissen}\nALLE KNÖPFE NACH ORT\n{BoersenKnoepfe.Namen}\n\nHeute ist {heute}.",
                new AiParameter { DenkAufwand = "aus", Temperatur = 0.2, MaxTokens = 3000, JsonSchema = SchemaFertig, Abbruch = frist.Token });
            JsonObject? j = null;
            try { j = JsonNode.Parse(a.Text) as JsonObject; } catch (JsonException) { /* abgeschnitten */ }
            if (j?["antwort"] is not JsonValue w || !w.TryGetValue<string>(out var antwort))
            {
                Festhalten(a, "unlesbare Antwort");
                throw new BoersenFehler("Die Antwort war nicht lesbar. Frag bitte noch einmal, am besten etwas kürzer.");
            }
            Festhalten(a, null);
            return new { antwort, auftrag = j["auftrag"] as JsonArray ?? [], sekunden = uhr.Elapsed.TotalSeconds };
        }
        catch (Exception ex) when (ex is not BoersenFehler)
        {
            Festhalten(null, ex.GetType().Name);
            if (ex is ModellwechselException || abbruch.IsCancellationRequested) throw;
            // Es rechnet immer nur eine Anfrage; die KI-Karteikarten und der KI-Chat benutzen dasselbe Modell.
            if (ex is OperationCanceledException) throw new BoersenFehler("Das Sprachmodell ist gerade mit etwas anderem beschäftigt, zum Beispiel mit KI-Karteikarten. Versuch es in ein, zwei Minuten noch einmal.");
            protokoll.LogWarning(ex, "Der Börsenassistent hat keine Antwort bekommen.");
            throw new BoersenFehler("Das Sprachmodell antwortet gerade nicht. Laufende Aufträge gehen trotzdem weiter.");
        }
        finally { Bremse.Release(); }
    }
}
