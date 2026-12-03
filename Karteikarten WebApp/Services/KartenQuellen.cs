using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Offene Online-Quellen für die KI-Karteikarten (zusätzlich zum Wissen des Modells):
/// <list type="bullet">
/// <item>Wikidata (CC0): Fakten-Listen, die das Modell vor dem Schreiben als Grundlage bekommt.</item>
/// <item>Wiktionary (CC BY-SA): Prüfung der Vokabel-Übersetzungen nach dem Schreiben.</item>
/// <item>Tatoeba (CC BY 2.0 FR): Beispielsätze mit Übersetzung auf der Rückseite.</item>
/// </list>
/// Alle Abfragen haben kurze Zeitgrenzen; fällt eine Quelle aus, entstehen die Karten trotzdem.
/// </summary>
public static partial class KartenQuellen
{
    public const string QuellenHinweis =
        "Quellen: Wikidata (CC0), Wiktionary (CC BY-SA 4.0), Tatoeba (CC BY 2.0 FR) – je nach Auswahl.";

    private static readonly HttpClient Http = ErzeugeClient();

    private static HttpClient ErzeugeClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Karteikarten-App/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    // ------------------------------------------------------------------ Sprachen ---

    /// <summary>Sprachname (deutsch oder englisch) → (Wiki-Code, Tatoeba-Code).</summary>
    private static readonly Dictionary<string, (string Wiki, string Tatoeba)> Sprachen = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deutsch"] = ("de", "deu"), ["german"] = ("de", "deu"),
        ["englisch"] = ("en", "eng"), ["english"] = ("en", "eng"),
        ["französisch"] = ("fr", "fra"), ["franzoesisch"] = ("fr", "fra"), ["french"] = ("fr", "fra"),
        ["spanisch"] = ("es", "spa"), ["spanish"] = ("es", "spa"),
        ["italienisch"] = ("it", "ita"), ["italian"] = ("it", "ita"),
        ["latein"] = ("la", "lat"), ["latin"] = ("la", "lat"),
        ["niederländisch"] = ("nl", "nld"), ["niederlaendisch"] = ("nl", "nld"), ["dutch"] = ("nl", "nld"),
        ["polnisch"] = ("pl", "pol"), ["polish"] = ("pl", "pol"),
        ["russisch"] = ("ru", "rus"), ["russian"] = ("ru", "rus"),
        ["türkisch"] = ("tr", "tur"), ["tuerkisch"] = ("tr", "tur"), ["turkish"] = ("tr", "tur"),
        ["portugiesisch"] = ("pt", "por"), ["portuguese"] = ("pt", "por"),
        ["schwedisch"] = ("sv", "swe"), ["swedish"] = ("sv", "swe"),
        ["japanisch"] = ("ja", "jpn"), ["japanese"] = ("ja", "jpn"),
        ["chinesisch"] = ("zh", "cmn"), ["chinese"] = ("zh", "cmn"),
        ["griechisch"] = ("el", "ell"), ["greek"] = ("el", "ell"),
        ["ukrainisch"] = ("uk", "ukr"), ["ukrainian"] = ("uk", "ukr"),
        ["arabisch"] = ("ar", "ara"), ["arabic"] = ("ar", "ara"),
    };

    public static (string Wiki, string Tatoeba)? Sprache(string? name)
        => Sprachen.TryGetValue((name ?? "").Trim(), out var s) ? s : null;

    /// <summary>Liest die Sprachen aus der ersten Anfrage („Vorderseite (Sprache): …“).</summary>
    public static (string? Vorne, string? Hinten) SprachenAusAnfrage(string? anfrage)
    {
        static string? Wert(string text, string schluessel)
        {
            var m = Regex.Match(text, "^" + Regex.Escape(schluessel) + @"\s*(.+)$", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }
        var text = anfrage ?? "";
        return (Wert(text, "Vorderseite (Sprache):"), Wert(text, "Rückseite (Sprache):"));
    }

    // ----------------------------------------------------------------- Wikidata ---

    /// <summary>Anweisung für den kurzen Planungsschritt: welche Wikidata-Daten passen zum Thema?</summary>
    public const string WikidataPlanAnweisung =
        "Du hilfst, passende Daten in Wikidata zu finden. Antworte NUR mit einem JSON-Objekt, ohne weiteren Text: " +
        "{\"klasse\": \"<deutscher Name einer Wikidata-Klasse oder null>\", \"eigenschaft\": \"<deutscher Name einer Wikidata-Eigenschaft oder null>\"}. " +
        "Nutze das NUR, wenn das Thema Fakten-Paare abfragt: ein Ding und eine bestimmte Eigenschaft davon " +
        "(Land → Hauptstadt, Element → Symbol, Buch → Autor, Erfindung → Erfinder). " +
        "Für Vokabeln, Wortlisten (z. B. Tiere, Obst, Farben), Grammatik oder allgemeines Wissen antworte mit null. " +
        "Schreibe NAMEN in normaler Sprache, niemals Kennungen wie Q123 oder P45. Bist du unsicher, antworte mit null. " +
        "Beispiele: Hauptstädte Europas → {\"klasse\":\"souveräner Staat\",\"eigenschaft\":\"Hauptstadt\"}; " +
        "chemische Elemente mit Symbol → {\"klasse\":\"chemisches Element\",\"eigenschaft\":\"Elementsymbol\"}; " +
        "Tiere auf dem Bauernhof, Tiere im Zoo, Farben, Gefühle → {\"klasse\":null,\"eigenschaft\":null}.";

    public sealed record WikidataPlan(string? Klasse, string? Eigenschaft);

    public static WikidataPlan? PlanLesen(string? text)
    {
        var m = Regex.Match(text ?? "", @"\{[^{}]*\}", RegexOptions.Singleline);
        if (!m.Success)
            return null;
        try
        {
            using var json = JsonDocument.Parse(m.Value);
            string? Feld(string name) => json.RootElement.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String
                ? (e.GetString() ?? "").Trim() is { Length: > 0 and <= 80 } s ? s : null
                : null;
            // Kennungen wie „Q207448“ oder „P146“ sind meist erfunden: nur echte Namen akzeptieren.
            static string? OhneKennung(string? wert) => wert is not null && Regex.IsMatch(wert, @"^[PQ]\d+$") ? null : wert;
            var plan = new WikidataPlan(OhneKennung(Feld("klasse")), OhneKennung(Feld("eigenschaft")));
            // Nur Fakten-Paare: reine Listen (ohne Eigenschaft) lieferten im Test eher unpassende Begriffe.
            return plan.Klasse is null || plan.Eigenschaft is null ? null : plan;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly ConcurrentDictionary<string, string?> WikidataIds = new();

    private static async Task<string?> WikidataIdAsync(string name, bool eigenschaft, CancellationToken abbruch)
    {
        var schluessel = (eigenschaft ? "P:" : "Q:") + name.ToLowerInvariant();
        if (WikidataIds.TryGetValue(schluessel, out var bekannt))
            return bekannt;
        var url = "https://www.wikidata.org/w/api.php?action=wbsearchentities&format=json&limit=1&language=de&uselang=de" +
                  "&type=" + (eigenschaft ? "property" : "item") + "&search=" + Uri.EscapeDataString(name);
        using var json = JsonDocument.Parse(await Http.GetStringAsync(url, abbruch));
        var treffer = json.RootElement.GetProperty("search");
        var id = treffer.GetArrayLength() > 0 ? treffer[0].GetProperty("id").GetString() : null;
        if (id is not null && !Regex.IsMatch(id, eigenschaft ? @"^P\d+$" : @"^Q\d+$"))
            id = null;
        WikidataIds[schluessel] = id;
        return id;
    }

    /// <summary>
    /// Holt zu einer Klasse (und optional einer Eigenschaft) bis zu 300 bekannte Einträge mit Bezeichnungen
    /// in beiden Kartensprachen. Liefert einen Textblock für das Modell oder null.
    /// </summary>
    public static async Task<string?> WikidataFaktenAsync(WikidataPlan plan, string spracheVorne, string spracheHinten,
        int maxEintraege, CancellationToken abbruch)
    {
        var klasse = await WikidataIdAsync(plan.Klasse!, false, abbruch);
        if (klasse is null)
            return null;
        var eigenschaft = plan.Eigenschaft is null ? null : await WikidataIdAsync(plan.Eigenschaft, true, abbruch);
        // Gewünschte Eigenschaft gibt es nicht: lieber keine Daten als eine ungefilterte, unpassende Liste.
        if (plan.Eigenschaft is not null && eigenschaft is null)
            return null;
        var v = Sprache(spracheVorne)?.Wiki ?? "de";
        var h = Sprache(spracheHinten)?.Wiki ?? "en";

        var wert = eigenschaft is null ? "" : $"?item wdt:{eigenschaft} ?w . " +
            $"OPTIONAL {{ ?w rdfs:label ?wV FILTER(LANG(?wV) = \"{v}\") }} " +
            $"OPTIONAL {{ ?w rdfs:label ?wH FILTER(LANG(?wH) = \"{h}\") }} " +
            "BIND(IF(ISLITERAL(?w), STR(?w), \"\") AS ?wL) ";
        var abfrage =
            "SELECT DISTINCT ?iV ?iH " + (eigenschaft is null ? "" : "?wV ?wH ?wL ") + "?sl WHERE { " +
            // Mit Eigenschaft reichen direkte Elemente (schnell); ohne auch Unterklassen (z. B. Instrumente).
            (eigenschaft is null ? $"?item (wdt:P31|wdt:P279) wd:{klasse} . " : $"?item wdt:P31 wd:{klasse} . ") + wert +
            "?item wikibase:sitelinks ?sl . " +
            $"OPTIONAL {{ ?item rdfs:label ?iV FILTER(LANG(?iV) = \"{v}\") }} " +
            $"OPTIONAL {{ ?item rdfs:label ?iH FILTER(LANG(?iH) = \"{h}\") }} " +
            $"}} ORDER BY DESC(?sl) LIMIT {Math.Clamp(maxEintraege, 30, 300)}";

        using var anfrage = new HttpRequestMessage(HttpMethod.Get,
            "https://query.wikidata.org/sparql?format=json&query=" + Uri.EscapeDataString(abfrage));
        anfrage.Headers.Accept.ParseAdd("application/sparql-results+json");
        using var antwort = await Http.SendAsync(anfrage, abbruch);
        if (!antwort.IsSuccessStatusCode)
            return null;
        using var json = JsonDocument.Parse(await antwort.Content.ReadAsStringAsync(abbruch));

        string Text(JsonElement zeile, string name)
            => zeile.TryGetProperty(name, out var e) ? e.GetProperty("value").GetString() ?? "" : "";

        var zeilen = new List<string>();
        var gesehen = new HashSet<string>();
        foreach (var zeile in json.RootElement.GetProperty("results").GetProperty("bindings").EnumerateArray())
        {
            var iV = Text(zeile, "iV");
            var iH = Text(zeile, "iH");
            if (iV.Length == 0 && iH.Length == 0)
                continue;
            var eintrag = iV.Length > 0 ? iV : iH;
            if (eigenschaft is not null)
            {
                var w = Text(zeile, "wL");
                if (w.Length == 0)
                {
                    var wV = Text(zeile, "wV");
                    var wH = Text(zeile, "wH");
                    w = wH.Length > 0 ? wH : wV;   // Wert in der Sprache der Rückseite
                }
                if (w.Length == 0)
                    continue;
                if (w.Length > 10 && DateTime.TryParse(w, out var datum))
                    w = datum.ToString("dd.MM.yyyy");
                eintrag += " → " + w;
            }
            if (gesehen.Add(eintrag))
                zeilen.Add(eintrag);
        }
        if (zeilen.Count == 0)
            return null;

        var kopf = $"Fakten aus Wikidata (Klasse „{plan.Klasse}“" + (eigenschaft is null ? "" : $", Eigenschaft „{plan.Eigenschaft}“") +
                   $"; links in der Sprache der Vorderseite, rechts in der Sprache der Rückseite). " +
                   "Nutze diese geprüften Daten bevorzugt, wähle die zum Thema passenden aus und ergänze aus eigenem Wissen nur, was fehlt. " +
                   "Passen sie nicht zum Thema, ignoriere sie. Halte dich an die gewünschte Anzahl und schreibe die Karten " +
                   "trotzdem NUR im Format „Vorderseite :: Rückseite“ (die Pfeile und Klammern unten sind nur die Darstellung der Daten):";
        return kopf + "\n" + string.Join("\n", zeilen);
    }

    // --------------------------------------------------------------- Wiktionary ---

    public enum Pruefung { Unbekannt, Bestaetigt, Abweichend }

    public sealed record WiktionaryErgebnis(Pruefung Stand, IReadOnlyList<string> Vorschlaege);

    /// <summary>Zwischenspeicher: (wiki, wort, zielsprache) → Übersetzungen (leer = Wort ohne Übersetzungen, null = nicht vorhanden).</summary>
    private static readonly ConcurrentDictionary<string, List<string>?> WiktionaryCache = new();

    private static string CacheSchluessel(string wiki, string wort, string ziel) => $"{wiki}|{ziel}|{wort}";

    /// <summary>Entfernt Artikel, Klammern und „to“, damit „der Hund“ und „Hund“ gleich verglichen werden.</summary>
    public static string Grundform(string text)
    {
        var t = Regex.Replace(text ?? "", @"\(.*?\)|\[.*?\]", " ");
        t = t.Split(new[] { ',', ';', '/' }, 2)[0];
        t = Regex.Replace(t.Trim(), @"^(der|die|das|ein|eine|the|a|an|to|le|la|les|l'|el|los|las|il|lo|gli|i|un|una|une)\s+", "",
            RegexOptions.IgnoreCase);
        return Regex.Replace(t, @"\s+", " ").Trim().TrimEnd('.', '!', '?');
    }

    private static IEnumerable<string> Varianten(string text)
        => (text ?? "").Split(new[] { ',', ';', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Grundform).Where(t => t.Length > 0);

    /// <summary>Welches Wiktionary und welche Richtung? Nur Paare mit Deutsch oder Englisch sind prüfbar.</summary>
    private static (string Wiki, bool Umgekehrt, string Ziel)? Richtung(string vorne, string hinten)
    {
        if (vorne == hinten)
            return null;
        if (vorne is "de" or "en")
            return (vorne, false, hinten);
        if (hinten is "de" or "en")
            return (hinten, true, vorne);
        return null;
    }

    /// <summary>
    /// Prüft Vokabelkarten gegen Wiktionary und füllt den Zwischenspeicher (50 Wörter pro Abfrage).
    /// Danach liefert <see cref="WiktionaryStand"/> die Ergebnisse ohne weitere Netzanfragen.
    /// </summary>
    public static async Task WiktionaryPruefenAsync(IEnumerable<KartenKi.Paar> karten, string? spracheVorne, string? spracheHinten,
        CancellationToken abbruch)
    {
        var v = Sprache(spracheVorne)?.Wiki;
        var h = Sprache(spracheHinten)?.Wiki;
        if (v is null || h is null || Richtung(v, h) is not { } r)
            return;

        var woerter = karten
            .Select(k => Grundform(r.Umgekehrt ? k.Rueckseite : k.Vorderseite))
            .Where(w => w.Length is > 0 and <= 60)
            .Distinct()
            .Where(w => !WiktionaryCache.ContainsKey(CacheSchluessel(r.Wiki, w, r.Ziel)))
            .ToList();

        foreach (var gruppe in woerter.Chunk(50))
        {
            abbruch.ThrowIfCancellationRequested();
            var seiten = await SeitenLadenAsync(r.Wiki, gruppe, abbruch);
            // Englisches Wiktionary lagert große Übersetzungstabellen auf „Wort/translations“ aus.
            var unterseiten = seiten.Where(s => s.Value is not null && s.Value.Contains("see translation subpage", StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Key + "/translations").ToList();
            var zusatz = unterseiten.Count > 0 ? await SeitenLadenAsync(r.Wiki, unterseiten, abbruch) : new();
            foreach (var wort in gruppe)
            {
                seiten.TryGetValue(wort, out var inhalt);
                if (zusatz.TryGetValue(wort + "/translations", out var unter) && unter is not null)
                    inhalt = (inhalt ?? "") + "\n" + unter;
                WiktionaryCache[CacheSchluessel(r.Wiki, wort, r.Ziel)] = inhalt is null ? null : Uebersetzungen(r.Wiki, inhalt, r.Ziel);
            }
        }
    }

    private static async Task<Dictionary<string, string?>> SeitenLadenAsync(string wiki, IEnumerable<string> titel, CancellationToken abbruch)
    {
        var liste = titel.ToList();
        var url = $"https://{wiki}.wiktionary.org/w/api.php?action=query&prop=revisions&rvprop=content&rvslots=main" +
                  "&redirects=1&format=json&formatversion=2&titles=" + Uri.EscapeDataString(string.Join("|", liste));
        using var json = JsonDocument.Parse(await Http.GetStringAsync(url, abbruch));
        var ergebnis = liste.ToDictionary(t => t, _ => (string?)null);
        var query = json.RootElement.GetProperty("query");

        // Weiterleitungen und Normalisierungen (z. B. Großschreibung) auf die angefragten Titel zurückführen.
        var zurueck = new Dictionary<string, string>();
        foreach (var art in new[] { "normalized", "redirects" })
        {
            if (!query.TryGetProperty(art, out var eintraege))
                continue;
            foreach (var e in eintraege.EnumerateArray())
            {
                var von = e.GetProperty("from").GetString()!;
                var nach = e.GetProperty("to").GetString()!;
                zurueck[nach] = zurueck.TryGetValue(von, out var urspruenglich) ? urspruenglich : von;
            }
        }
        foreach (var seite in query.GetProperty("pages").EnumerateArray())
        {
            if (seite.TryGetProperty("missing", out _))
                continue;
            var titelSeite = seite.GetProperty("title").GetString()!;
            var inhalt = seite.GetProperty("revisions")[0].GetProperty("slots").GetProperty("main").GetProperty("content").GetString();
            var schluessel = zurueck.TryGetValue(titelSeite, out var u) ? u : titelSeite;
            if (ergebnis.ContainsKey(schluessel))
                ergebnis[schluessel] = inhalt;
        }
        return ergebnis;
    }

    /// <summary>Liest die Übersetzungen in die Zielsprache aus dem Wikitext (de: {{Ü|en|…}}, en: {{t+|de|…}}).</summary>
    private static List<string> Uebersetzungen(string wiki, string inhalt, string ziel)
    {
        var muster = wiki == "de"
            ? @"\{\{Ü\|" + Regex.Escape(ziel) + @"\|([^}|]+)"
            : @"\{\{tt?\+?\|" + Regex.Escape(ziel) + @"\|([^}|]+)";
        return Regex.Matches(inhalt, muster)
            .Select(m => Regex.Replace(m.Groups[1].Value, @"\[\[|\]\]", "").Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Ergebnis der Prüfung einer Karte aus dem Zwischenspeicher (keine Netzanfrage).</summary>
    public static WiktionaryErgebnis? WiktionaryStand(KartenKi.Paar karte, string? spracheVorne, string? spracheHinten)
    {
        var v = Sprache(spracheVorne)?.Wiki;
        var h = Sprache(spracheHinten)?.Wiki;
        if (v is null || h is null || Richtung(v, h) is not { } r)
            return null;
        var wort = Grundform(r.Umgekehrt ? karte.Rueckseite : karte.Vorderseite);
        if (!WiktionaryCache.TryGetValue(CacheSchluessel(r.Wiki, wort, r.Ziel), out var uebersetzungen))
            return null;
        if (uebersetzungen is null || uebersetzungen.Count == 0)
            return new WiktionaryErgebnis(Pruefung.Unbekannt, Array.Empty<string>());

        var antwort = (r.Umgekehrt ? karte.Vorderseite : karte.Rueckseite);
        // Tatoeba-Beispielsatz gehört nicht zur Übersetzung.
        var beispiel = antwort.IndexOf(" — Beispiel:", StringComparison.Ordinal);
        if (beispiel >= 0)
            antwort = antwort[..beispiel];
        var bekannt = uebersetzungen.Select(Grundform).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var passt = Varianten(antwort).Any(bekannt.Contains);
        return new WiktionaryErgebnis(passt ? Pruefung.Bestaetigt : Pruefung.Abweichend, uebersetzungen.Take(3).ToList());
    }

    // ------------------------------------------------------------------ Tatoeba ---

    private static readonly ConcurrentDictionary<string, string?> TatoebaCache = new();

    /// <summary>Ein kurzer Beispielsatz mit dem Wort und seiner Übersetzung („Satz = Übersetzung“), oder null.</summary>
    public static async Task<string?> TatoebaBeispielAsync(string wort, string rueckseite, string? spracheVorne, string? spracheHinten,
        CancellationToken abbruch)
    {
        var v = Sprache(spracheVorne)?.Tatoeba;
        var h = Sprache(spracheHinten)?.Tatoeba;
        var suchwort = Grundform(wort);
        if (v is null || h is null || v == h || suchwort.Length is 0 or > 40)
            return null;
        var ziel = Grundform(rueckseite).ToLowerInvariant();
        var schluessel = $"{v}|{h}|{suchwort}|{ziel}";
        if (TatoebaCache.TryGetValue(schluessel, out var bekannt))
            return bekannt;

        var url = $"https://api.tatoeba.org/unstable/sentences?lang={v}&trans:lang={h}&sort=relevance&limit=10&q=" +
                  Uri.EscapeDataString("=" + suchwort);
        string? satz = null;
        try
        {
            using var json = JsonDocument.Parse(await Http.GetStringAsync(url, abbruch));
            satz = json.RootElement.GetProperty("data").EnumerateArray()
                .Select(s => (Text: s.GetProperty("text").GetString() ?? "",
                    Ueber: s.GetProperty("translations").EnumerateArray()
                        .Where(t => t.GetProperty("lang").GetString() == h)
                        .Select(t => t.GetProperty("text").GetString() ?? "").FirstOrDefault()))
                .Where(s => s.Ueber is { Length: > 0 } && s.Text.Length <= 90 && s.Ueber.Length <= 90)
                // Bevorzugt Sätze, deren Übersetzung das Wort der Rückseite enthält (Tatoeba enthält auch Fehler).
                .OrderBy(s => ziel.Length > 0 && s.Ueber!.Contains(ziel, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(s => s.Text.Length)
                .Select(s => $"{s.Text} = {s.Ueber}")
                .FirstOrDefault();
        }
        catch (Exception) when (!abbruch.IsCancellationRequested)
        {
            return null;   // Tatoeba nicht erreichbar: Karte bleibt ohne Beispiel (nicht zwischenspeichern).
        }
        TatoebaCache[schluessel] = satz;
        return satz;
    }
}
