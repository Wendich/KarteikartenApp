using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Marathon: rechnet stundenlang im Automatikmodus eine Aktie nach der anderen, auf beiden CPUs zugleich
/// (viele kleine Rechnungen zugleich, je ein eigenes Programm auf vier Kernen, siehe BoersenTief.MarathonPlaetze).
///
/// <para>Er läuft auf dem Server, nicht im Browser: Die Seite darf zu sein, und nach einem Neustart macht er von
/// selbst weiter. Jedes Ergebnis steht sofort in einer Datei (eine Zeile je Rechnung), nicht im Browser-Verlauf.</para>
///
/// <para>Schlägt das Training das Halten nicht, folgen feinere Raster (BoersenTief.MarathonAsync). Sie stehen getrennt in der
/// Auswertung: Wer nach jedem Minus neu rechnet und nur das Plus zählt, misst Glück.</para>
///
/// <para>Kauf- und Tiefentraining gehen dieselbe gemischte Liste in derselben Reihenfolge durch, damit sich beide
/// vergleichen lassen. Oberfläche: wwwroot/boerse/spiel/marathon.js.</para>
/// </summary>
public sealed class BoersenMarathon(BoersenSpiel spiel, BoersenMeister meister, IConfiguration konfiguration, ILogger<BoersenMarathon> logger) : BackgroundService
{
    public sealed record Zeile(long Ts, string Symbol, string Name, bool Tief, string TaktName, double Jahre, double Pruef, double Halten,
        double Lern, int Handel, double Gebuehr, double PWert, double Sekunden, int Seed, string? Fehler,
        // normal, fein (feineres Raster) oder lang. Bis zum 27.12.2026 auch wieder und kontrolle (normales Raster, anderer Seed); fein hatte da noch den Seed von „normal“
        // „wieder“ ist die Mehrfachprüfung: gleiche Einstellungen, anderer Seed, bei jeder Aktie
        // „lang“ rechnet dieselbe Aktie mit demselben Seed noch einmal, nur mit viel mehr Runden
        string Versuch = "normal", double Weite = 1, double Erster = 0,
        // Nur bei „KI in allen Kombinationen“: was die KI allein gemacht hätte, ihre Erwartung vor dem Prüfteil und die Fassung ihres Meisters
        double? KiErtrag = null, double? KiLage = null, string? KiFassung = null,
        // Beginn des Marathons, aus dem die Zeile stammt. 0 = von vor dem 27.12.2026, da lief immer nur einer
        long Lauf = 0,
        // Abstand zu „genauso viel Geld im Markt, aber einfach gehalten“; fehlt bis zum Abend des 27.12.2026
        double? Fair = null,
        // Abstand zum Halten in jedem einzelnen Monat des Prüfteils, der neueste zuerst; fehlt bis zum 28.12.2026
        double[]? Monate = null,
        // Die letzten zwei Monate, die beim Aussuchen nicht zählen; fehlt in Läufen von vor dem 28.12.2026 und bei kurzen Prüfteilen
        BoersenZweitpruefung? Zwei = null);

    /// <summary>Ein fertiger Versuch einer Aktie, die noch weitere vor sich hat.</summary>
    public sealed record Halb(string Versuch, double Weite, int Seed, double Unterschied);

    /// <summary>Der laufende oder letzte Marathon. Steht als stand.json auf der Platte.</summary>
    private sealed class Lauf
    {
        public string Nutzer { get; set; } = "";
        public string Liste { get; set; } = "";
        public string ListenName { get; set; } = "";
        public long Beginn { get; set; }
        public long Ende { get; set; }
        public int Kauf { get; set; }
        public int Tief { get; set; }
        /// <summary>Kauf und Tief zählen kleine Rechnungen mit vier Kernen. Fehlt es, sind es noch die großen von früher.</summary>
        public bool Klein { get; set; }
        public double Grundstock { get; set; }
        public int Seed { get; set; }
        public int NrKauf { get; set; } = -1;
        public int NrTief { get; set; } = -1;
        public bool Aktiv { get; set; }
        // Die Vorgaben gelten auch für einen Marathon, der vor diesen Feldern begonnen hat.
        public string Takt { get; set; } = "wechsel";
        /// <summary>0 = passend zum Takt.</summary>
        public double Jahre { get; set; }
        public string Laenge { get; set; } = "beides";
        public double Quote { get; set; } = 5;
        /// <summary>Jede zweite Instanz rechnet Duelle „Meister gegen Herausforderer“ (BoersenMeister).</summary>
        public bool Duelle { get; set; }
        /// <summary>Jede Aktie mit allen Kombinationen der KI-Schalter (BoersenKi) statt mit drei Rastern.</summary>
        public bool KiMix { get; set; }
        /// <summary>Mit zweiter Prüfung (BoersenZweitpruefung). Früher begonnene Läufe rechnen ohne weiter, sonst stünden zwei Messweisen nebeneinander.</summary>
        public bool Zweit { get; set; }
        /// <summary>Angehalten mit dem Knopf „Pause“; Rest = Sekunden, die dann noch übrig waren.</summary>
        public bool Pausiert { get; set; }
        public long Rest { get; set; }
        /// <summary>Fertige Versuche der Aktien, die noch nicht ganz durch sind („tief|Nummer“). Nach Pause oder Neustart geht es dahinter weiter.</summary>
        public Dictionary<string, List<Halb>> Halbe { get; set; } = [];
        /// <summary>Beim Anhalten oder Neustart abgebrochene Aktien (Nummer in der Liste). Sie kommen als Erste wieder dran.</summary>
        public List<int> OffenKauf { get; set; } = [];
        public List<int> OffenTief { get; set; } = [];
    }
    private sealed record Laufend(string Symbol, string Name, bool Tief, string TaktName, string Balken, long Seit, long Lauf);

    /// <summary>Die wählbaren Takte und der Zeitraum, der zu ihnen passt. „wechsel“ nimmt 12 Stunden und 1 Tag abwechselnd.</summary>
    private static readonly (string Takt, double Jahre)[] Takte  =
        [.. Enumerable.Range(1, 12).Select(n => ($"{n}h", 1.5)), .. Enumerable.Range(1, 10).Select(n => ($"{n}d", n <= 4 ? 5.0 : 10)), ("1wk", 10)];
    /// <summary>
    /// So viele Jahre braucht ein Takt mindestens, damit genug Kerzen zum Lernen und Prüfen da sind. Dieselbe Regel steht als bhTakt.ab in marathon.js.
    /// Über 12 Stunden geht es nicht: Stundenkurse reichen rund 2 Jahre zurück, und davon braucht der Lerner 181 Takte Vorlauf.
    /// </summary>
    internal static double MindestJahre(string takt) => takt == "1wk" ? 3 : takt.EndsWith('d') && int.Parse(takt[..^1]) is var n ? Math.Clamp(n * 0.5, 0.5, 3) : 0.5;
    private static (string Takt, double Jahre)[] Arten(Lauf l) => Arten(l.Takt, l.Jahre);
    internal static (string Takt, double Jahre)[] Arten(string takt, double jahre) => [.. Takte.Where(x => takt == "wechsel" ? x.Takt is "12h" or "1d" : x.Takt == takt)
        // Stundenkurse reichen nur rund zwei Jahre zurück.
        .Select(x => (x.Takt, jahre <= 0 ? x.Jahre : x.Takt.EndsWith('h') ? Math.Min(jahre, 1.9) : jahre))];
    private const int ZeilenHoechstens = 20_000;

    private readonly string _ordner = konfiguration["Boerse:MarathonOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "marathon");
    private readonly Lock _schloss = new();
    private readonly SemaphoreSlim _start = new(0, 1);
    private readonly ConcurrentDictionary<string, List<Zeile>> _zeilen = new();
    private readonly ConcurrentDictionary<string, Laufend> _laufend = new();
    private Lauf? _lauf;
    /// <summary>Ein dazugenommener Marathon desselben Spielers. Rechnen beide, teilen sie sich die Plätze (Dran).</summary>
    private Lauf? _zweiter;
    private readonly Dictionary<Lauf, CancellationTokenSource> _stopps = [];
    private DateTimeOffset _warteBis;
    /// <summary>Aktie und Takt, deren Kurse schon auf der Platte liegen: Die rechnet er weiter, solange der Kursdienst bremst.</summary>
    private readonly ConcurrentDictionary<(string Symbol, string Takt), (string Name, double Jahre, string Liste)> _da = new();
    private double _last;

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string KursOrdner => Path.Combine(_ordner, "kurse");
    private string StandDatei => Path.Combine(_ordner, "stand.json");
    private string ZweiteDatei => Path.Combine(_ordner, "stand2.json");
    private string ZeilenDatei(string nutzer) => Path.Combine(_ordner,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)))[..16].ToLowerInvariant() + ".jsonl");

    /// <summary>Die gefundenen Regeln je Zeile, für „Als Fonds anlegen“. Eigene Datei, damit die Zeilen klein bleiben.</summary>
    private string FondsDatei(string nutzer) => Path.ChangeExtension(ZeilenDatei(nutzer), ".fonds");
    private static string Kennung(Zeile z) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{z.Ts}|{z.Symbol}|{(z.Tief ? 1 : 0)}|{z.Versuch}|{z.Weite}|{z.Seed}");

    // ───────────────────────────── Für die Seite ─────────────────────────────

    /// <summary>Die Zeile, die die Seite meint, und der Lauf, aus dem sie stammt.</summary>
    private (Zeile Z, Lauf? Lauf) Finden(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            var z = Zeilen(nutzer).LastOrDefault(x => x.Fehler is null && x.Ts == (long)Z(d, "ts", 0) && x.Symbol == T(d, "symbol", "") && x.Tief == Z(d, "tief", 0) > 0
                && x.Versuch == T(d, "versuch", "") && Math.Abs(x.Weite - Z(d, "weite", 1)) < 1e-6 && x.Seed == (int)Z(d, "seed", 0))
                ?? throw new BoersenFehler("Dieses Ergebnis gibt es nicht mehr");
            return (z, Meiner(nutzer, z.Lauf));
        }
    }

    /// <summary>Rechnet ein Ergebnis mit demselben Seed und demselben Ende noch einmal.</summary>
    private async Task<JsonNode> NachrechnenAsync(string nutzer, Zeile z, Lauf? lauf, string wofuer, CancellationToken ende)
    {
        var takt = Takte.First(x => BoersenTakt.Lesen(x.Takt).Name == z.TaktName).Takt;
        double lang = z.Tief ? 3000 : 800;
        // Der Marathon rechnet mit Kursen bis Mitternacht (BoersenTief.ArbeiterAsync), nicht bis zur Uhrzeit des Ergebnisses.
        var start = z.Ts - (long)z.Sekunden;
        var frage = Frage(z.Symbol, takt, z.Jahre, lauf?.Quote ?? 5, lauf?.Grundstock ?? 0, z.Seed);
        (frage["rasterWeite"], frage["runden"], frage["bisTs"]) = (z.Weite, z.Versuch == "lang" || lauf?.Laenge == "lang" ? lang : 40, start - start % 86400);
        if (z.Zwei is not null) frage["zweit"] = true;
        if (z.Versuch.Split('-') is ["ki", var wissen, var bremse]) frage["ki"] = new JsonObject { ["wissen"] = wissen == "1", ["bremse"] = bremse };
        var r = await BoersenTief.ImProgramm(await spiel.EinstellungenAsync(nutzer), frage, KursOrdner, z.Tief, -1, $"marathon|{wofuer}|{nutzer}", ende, "nachrechnen");
        // Kommt etwas anderes heraus, lief der alte Marathon mit anderen Einstellungen. Dann stünden fremde Zahlen da.
        if (Math.Abs((double)r["pruef"]! - z.Pruef) > 0.5)
            throw new BoersenFehler("Dieses ältere Ergebnis lässt sich nicht genau nachrechnen, seine Einstellungen wurden damals nicht gespeichert. Bei neuen Ergebnissen geht es.");
        return r;
    }

    private const int BilderHoechstens = 3000;
    private int _bilder;
    private string BildOrdner(string nutzer) => Path.ChangeExtension(ZeilenDatei(nutzer), null) + "-bilder";
    private string BildDatei(string nutzer, Zeile z) => Path.Combine(BildOrdner(nutzer), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Kennung(z))))[..24].ToLowerInvariant() + ".json.gz");

    /// <summary>Hebt Kurse und Handel eines Ergebnisses gepackt auf (rund 10 KB). Nachrechnen dauerte bei langen Läufen viele Minuten. Nur die neuesten bleiben.</summary>
    private void BildSichern(string nutzer, Zeile z, JsonNode? bild)
    {
        if (bild is null) return;
        try
        {
            Directory.CreateDirectory(BildOrdner(nutzer));
            using (var strom = new System.IO.Compression.GZipStream(File.Create(BildDatei(nutzer, z)), System.IO.Compression.CompressionLevel.Optimal))
                strom.Write(Encoding.UTF8.GetBytes(bild.ToJsonString()));
            if (Interlocked.Increment(ref _bilder) % 100 == 1)
                foreach (var alt in new DirectoryInfo(BildOrdner(nutzer)).GetFiles().OrderByDescending(x => x.LastWriteTimeUtc).Skip(BilderHoechstens)) alt.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Marathon: Diagramm nicht gespeichert"); }
    }

    /// <summary>Kurse und Handel eines Ergebnisses für das Diagramm. Ältere Ergebnisse haben keines, die werden nachgerechnet.</summary>
    public async Task<object> DiagrammAsync(string nutzer, JsonObject d, CancellationToken ende)
    {
        var (z, lauf) = Finden(nutzer, d);
        if (File.Exists(BildDatei(nutzer, z)))
            try
            {
                await using var strom = new System.IO.Compression.GZipStream(File.OpenRead(BildDatei(nutzer, z)), System.IO.Compression.CompressionMode.Decompress);
                return new { diagramm = await JsonNode.ParseAsync(strom, cancellationToken: ende), grundstock = lauf?.Grundstock > 0, pruef = z.Pruef, z.Name, z.Symbol };
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException) { /* unlesbar: dann eben nachrechnen */ }
        var r = await NachrechnenAsync(nutzer, z, lauf, "bild", ende);
        BildSichern(nutzer, z, r["diagramm"]);
        return new { diagramm = r["diagramm"], grundstock = r["grundstock"], pruef = (double)r["pruef"]!, z.Name, z.Symbol };
    }

    /// <summary>Legt ein Ergebnis als Fonds an. Fehlen seine Regeln (Zeilen von vor dem 27.12.2026), wird es mit demselben Seed nachgerechnet.</summary>
    public async Task<object> AlsFondsAsync(string nutzer, JsonObject d, CancellationToken ende)
    {
        var (z, lauf) = Finden(nutzer, d);
        var nurRegeln = Z(d, "nurRegeln", 0) > 0;   // für einen Fonds aus mehreren Ergebnissen, siehe BoersenSpiel.FondsZusammenAsync
        var ersetzt = false;
        // Agenten haben die KI nicht. Dann zählt der erste Versuch derselben Aktie ohne sie.
        if (nurRegeln && z.Versuch.StartsWith("ki-"))
            lock (_schloss)
                if (Zeilen(nutzer).LastOrDefault(x => x.Fehler is null && x.Versuch == "normal" && x.Symbol == z.Symbol && x.Tief == z.Tief && x.TaktName == z.TaktName && x.Jahre == z.Jahre && x.Lauf == z.Lauf && x.Ts <= z.Ts) is { } ohne) (z, ersetzt) = (ohne, true);
        if (z.Versuch.StartsWith("ki-")) throw new BoersenFehler("Mit KI gerechnete Ergebnisse gibt es nicht als Fonds. Agenten haben die Schätzungen der KI nicht.");
        JsonObject? fonds = null;
        if (File.Exists(FondsDatei(nutzer)))
            foreach (var x in File.ReadLines(FondsDatei(nutzer)))
                if (x.StartsWith(Kennung(z) + "\t")) try { fonds = JsonNode.Parse(x[(x.IndexOf('\t') + 1)..]) as JsonObject; } catch (JsonException) { /* halbe Zeile */ }
        fonds ??= (JsonObject)(await NachrechnenAsync(nutzer, z, lauf, "fonds", ende))["fonds"]!.DeepClone();
        fonds["notiz"] = $"Aus dem Marathon, {(z.Tief ? "Tiefentraining" : "Kauftraining")}, Seed {z.Seed}. Gab es mehrere Versuche, war es der beste davon, da kann Glück dabei sein. {z.Zwei?.Text}".TrimEnd();
        if (nurRegeln) return new { fonds, ersetzt, pruef = z.Pruef, halten = z.Halten, bestaetigt = z.Zwei?.Ok };
        return await spiel.FondsAsync(nutzer, fonds);
    }

    internal static JsonObject Frage(string symbol, string takt, double jahre, double quote, double grundstock, int seed) => new()
    {
        ["symbol"] = symbol, ["takt"] = takt, ["takte"] = false, ["jahre"] = jahre, ["start"] = 10000.0, ["einsatz"] = 10000.0, ["stufen"] = 4.0,
        ["rasterWeite"] = 1.0, ["verkaufSuchen"] = true, ["kursStufen"] = "auto", ["quoteVon"] = 0.0, ["quoteBis"] = quote,
        ["seed"] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture), ["grundstock"] = grundstock,
    };

    public object Starten(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            var dazu = Z(d, "dazu", 0) > 0 && _lauf?.Nutzer == nutzer;
            if (dazu && _zweiter is { Aktiv: true }) throw new BoersenFehler("Es laufen schon zwei Marathons. Brich erst einen ab.");
            if (!dazu && _lauf is { Aktiv: true }) throw new BoersenFehler(_lauf.Nutzer != nutzer ? "Gerade läuft schon ein Marathon eines anderen Spielers"
                : _lauf.Pausiert ? "Der Marathon ist pausiert. Setze ihn fort oder brich ihn ab." : "Der Marathon läuft schon");
            var neu = new Lauf { Nutzer = nutzer, Beginn = Math.Max(Jetzt, Math.Max(_lauf?.Beginn ?? 0, _zweiter?.Beginn ?? 0) + 1), Seed = Random.Shared.Next(1, 1_000_000), Aktiv = true, Kauf = 8, Tief = 12, Klein = true, Grundstock = 50, Zweit = true };
            Einstellen(neu, d);
            neu.Ende = Jetzt + (long)(Math.Clamp(Z(d, "stunden", 5), 0.25, 24) * 3600);
            if (_lauf is { Aktiv: true }) _zweiter = neu; else (_lauf, _zweiter) = (neu, null);
            Sichern();
        }
        Wecken();
        return new { ok = true };
    }

    private static double Z(JsonObject d, string feld, double sonst) => d[feld] is JsonValue w && w.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : sonst;
    private static string T(JsonObject d, string feld, string sonst) => d[feld] is JsonValue w && w.TryGetValue<string>(out var x) ? x : sonst;

    /// <summary>Unter 10 sind es noch große Rechnungen von früher, etwa „2 + 2“ aus dem Gedächtnis eines Browsers: Daraus werden gleich viele Kerne in kleinen.</summary>
    private static (int Kauf, int Tief) Kleine(int kauf, int tief) => kauf + tief is 0 or >= 10 ? (kauf, tief)
        : (Math.Min(20, kauf * (tief == 0 ? 10 : 4)), Math.Min(20, tief * (kauf == 0 ? 10 : 6))) is var (k, t) && k + t <= 20 ? (k, t) : (8, 12);

    /// <summary>Trägt die Auswahl der Seite ein. Was fehlt, bleibt, wie es ist.</summary>
    private void Einstellen(Lauf l, JsonObject d)
    {
        var liste = T(d, "liste", l.Liste.Length > 0 ? l.Liste : "alle");
        var (name, werte) = spiel.IndexLesen(liste);
        if (werte.Count == 0) throw new BoersenFehler($"{name} enthält keine Wertpapiere");
        var (kauf, tief) = ((int)Math.Clamp(Z(d, "kauf", l.Kauf), 0, 20), (int)Math.Clamp(Z(d, "tief", l.Tief), 0, 20));
        (kauf, tief) = Kleine(kauf, tief);
        if (kauf + tief > 20) throw new BoersenFehler("Höchstens 20 Rechnungen gleichzeitig");
        if (kauf + tief == 0) throw new BoersenFehler("Wähle Kauftraining, Tiefentraining oder beides");
        var takt = T(d, "takt", l.Takt);
        if (takt != "wechsel" && !Takte.Any(x => x.Takt == takt)) throw new BoersenFehler("Diesen Takt gibt es im Marathon nicht");
        var laenge = T(d, "laenge", l.Laenge);
        if (laenge is not ("kurz" or "beides" or "lang")) throw new BoersenFehler("Rechenlänge: kurz, beides oder lang");
        var vorher = (l.Liste, l.Takt, l.Laenge, l.Jahre, l.Quote, l.Grundstock);
        // Eine andere Liste beginnt von vorn; die alten Nummern gehören zu anderen Aktien.
        if (liste != l.Liste) { (l.NrKauf, l.NrTief) = (-1, -1); l.OffenKauf.Clear(); l.OffenTief.Clear(); }
        (l.Liste, l.ListenName, l.Kauf, l.Tief, l.Takt, l.Laenge) = (liste, name, kauf, tief, takt, laenge);
        l.Jahre = Z(d, "jahre", l.Jahre) is > 0 and var j ? Math.Clamp(j, 0.5, 10) : 0;
        if (l.Jahre > 0 && Takte.FirstOrDefault(x => x.Takt == takt).Takt is { } eigener && l.Jahre < MindestJahre(eigener) - 0.01)
            throw new BoersenFehler($"Im Takt „{BoersenTakt.Lesen(eigener).Name}“ muss die Zeitspanne mindestens {MindestJahre(eigener).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} Jahre lang sein");
        l.Grundstock = Math.Clamp(Z(d, "grundstock", l.Grundstock), 0, 90);
        l.Quote = Math.Clamp(Z(d, "quote", l.Quote), 0, 100);
        // Halbe Aktien passen nur zu denselben Einstellungen.
        if (vorher != (l.Liste, l.Takt, l.Laenge, l.Jahre, l.Quote, l.Grundstock)) l.Halbe.Clear();
        var mix = Z(d, "kiMix", l.KiMix ? 1 : 0) > 0;
        // Mit KI gilt eine kürzere Liste, die alten Nummern passen dann nicht mehr.
        if (mix != l.KiMix) { (l.NrKauf, l.NrTief) = (-1, -1); l.OffenKauf.Clear(); l.OffenTief.Clear(); l.Halbe.Clear(); }
        l.KiMix = mix;
        if (mix && Kennt(werte).Count == 0) throw new BoersenFehler("Aus dieser Liste kennt die KI kein Wertpapier. " + KiTraining.Kennt);
        l.Duelle = Z(d, "duelle", l.Duelle ? 1 : 0) > 0;
        if (l.Duelle && werte.Count < BoersenMeister.Mindestens) throw new BoersenFehler($"„Meister gegen Herausforderer“ braucht eine Liste mit mindestens {BoersenMeister.Mindestens} Aktien");
        if (l.Duelle && kauf + tief < 2) throw new BoersenFehler("„Meister gegen Herausforderer“ braucht mindestens zwei Instanzen");
    }

    /// <summary>Nur die Aktien, für die Schätzungen der KI da sind.</summary>
    private static List<(string Symbol, string Name)> Kennt(List<(string Symbol, string Name)> werte) => [.. werte.Where(x => KiTraining.Schaetzung(x.Symbol) is not null)];

    private void Wecken() { if (_start.CurrentCount == 0) try { _start.Release(); } catch (SemaphoreFullException) { /* schon geweckt */ } }

    /// <summary>Hält sofort an. Die Restzeit bleibt stehen, angefangene Aktien kommen beim Fortsetzen zuerst dran.</summary>
    public object Pausieren(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, (long)Z(d, "lauf", 0)) is not { Aktiv: true, Pausiert: false } l) return new { ok = true };
            (l.Pausiert, l.Rest) = (true, Math.Max(60, l.Ende - Jetzt));
            Sichern();
            _stopps.GetValueOrDefault(l)?.Cancel();
        }
        return new { ok = true };
    }

    /// <summary>Macht weiter, auf Wunsch mit geänderten Einstellungen.</summary>
    public object Fortsetzen(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, (long)Z(d, "lauf", 0)) is not { Aktiv: true, Pausiert: true } l) throw new BoersenFehler("Es ist kein Marathon pausiert");
            Einstellen(l, d);
            (l.Pausiert, l.Ende) = (false, Jetzt + l.Rest);
            Sichern();
        }
        Wecken();
        return new { ok = true };
    }

    public object Stoppen(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, (long)Z(d, "lauf", 0)) is not { Aktiv: true } l) return new { ok = true };
            (l.Aktiv, l.Pausiert, l.Ende) = (false, false, Jetzt);
            Aufruecken();
            Sichern();
            _stopps.GetValueOrDefault(l)?.Cancel();
        }
        return new { ok = true };
    }

    public object Leeren(string nutzer)
    {
        lock (_schloss)
        {
            if (new[] { _lauf, _zweiter }.Any(x => x is { Aktiv: true } && x.Nutzer == nutzer)) throw new BoersenFehler("Der Marathon ist noch nicht zu Ende. Brich ihn erst ab.");
            Zeilen(nutzer).Clear();
            File.Delete(ZeilenDatei(nutzer));
            File.Delete(FondsDatei(nutzer));
            if (Directory.Exists(BildOrdner(nutzer))) Directory.Delete(BildOrdner(nutzer), recursive: true);
        }
        return new { ok = true };
    }

    /// <summary>Alle Ergebnisse, für die Datei zum Herunterladen.</summary>
    public object Alle(string nutzer) { lock (_schloss) return new { zeilen = Zeilen(nutzer).ToArray() }; }

    internal IEnumerable<CockpitZeile> Cockpit()
    {
        lock (_schloss)
            return [.. new[] { _lauf, _zweiter }.OfType<Lauf>().Where(l => l.Aktiv).Select(l => new CockpitZeile("🏃", "Marathon", l.Nutzer, l.Pausiert ? $"{l.ListenName}, angehalten" : $"{l.ListenName}, {_laufend.Values.Count(x => x.Lauf == l.Beginn)} Aktien gleichzeitig",
                l.Pausiert || l.Ende <= l.Beginn ? -1 : Math.Clamp(100.0 * (Jetzt - l.Beginn) / (l.Ende - l.Beginn), 0, 100), l.Beginn, l.Pausiert ? "pause" : "laeuft"))];
    }

    public object Stand(string nutzer, string? ordnung, string? bereich, long beginn = 0)
    {
        Zeile[] alle; Lauf? lauf, meiner; Lauf[] beide;
        lock (_schloss) (alle, lauf, meiner, beide) = ([.. Zeilen(nutzer)], _lauf, Meiner(nutzer, beginn), [.. new[] { _lauf, _zweiter }.OfType<Lauf>().Where(x => x.Nutzer == nutzer)]);
        var gesamt = alle.Length;
        if (bereich == "lauf" && meiner is not null) alle = [.. alle.Where(x => Gehoert(x, meiner))];
        var ganz = alle.Where(x => x.Fehler is null).ToArray();
        var gut = ganz.Where(x => x.Versuch == "normal").ToArray();
        var aktuell = meiner is null ? [] : gut.Where(x => Gehoert(x, meiner)).ToArray();
        // Tempo der letzten Viertelstunde; am Anfang der Zeit seit dem Start
        var spanne = meiner is null ? 0 : Math.Min(900, Math.Max(1, Jetzt - meiner.Beginn));
        var tempo = meiner is { Aktiv: true, Pausiert: false } ? aktuell.Count(x => x.Ts >= Jetzt - spanne) * 3600.0 / spanne : 0;
        object Gruppe(string name, IEnumerable<Zeile> x)
        {
            var z = x.ToArray();
            var diff = z.Select(y => y.Pruef - y.Halten).Order().ToArray();
            return new
            {
                name, zahl = z.Length,
                training = z.Length > 0 ? z.Average(y => y.Pruef) : 0, halten = z.Length > 0 ? z.Average(y => y.Halten) : 0,
                mitte = diff.Length == 0 ? 0 : (diff[(diff.Length - 1) / 2] + diff[diff.Length / 2]) / 2,
                besser = z.Length > 0 ? 100.0 * diff.Count(y => y > 0) / z.Length : 0,
                fair = z.Average(y => y.Fair), fairZahl = z.Count(y => y.Fair is not null),   // leere zählen nicht mit; ohne ein einziges bleibt es leer
            };
        }
        // Eine Aktie, ein Eintrag: Nach einem Minus kommen bis zu fünf Versuche derselben Aktie auf einmal. Einzeln aufgelistet
        // sah das aus, als gäbe es abwechselnd gute und schlechte Phasen.
        var bloecke = new List<List<Zeile>>();
        var letzter = new Dictionary<(string, bool, string, double, long), List<Zeile>>();
        foreach (var x in alle)
        {
            var wer = (x.Symbol, x.Tief, x.TaktName, x.Jahre, x.Lauf);
            if (x.Versuch != "normal" && letzter.TryGetValue(wer, out var block)) block.Add(x);
            else bloecke.Add(letzter[wer] = [x]);
        }
        // Im Verlauf steht der beste Versuch vorn (Wunsch des Nutzers). Die Auswertung bleibt beim ersten: Der beste ist im Prüfteil
        // ausgesucht und wäre als Durchschnitt geschönt.
        static double Abstand(Zeile x) => x.Pruef - x.Halten;
        // Auf der Seite (immer mit „ordnung“) steht jede Aktie nur einmal, über Kauf, Tief, Takte und Durchgänge hinweg (Wunsch des Nutzers). Der
        // Assistent fragt ohne „ordnung“: Er zählt daran ab, was schon fertig ist, und braucht jeden Durchgang einzeln.
        var gruppen = string.IsNullOrEmpty(ordnung) ? bloecke : [.. bloecke.SelectMany(x => x).GroupBy(x => x.Symbol).Select(x => x.ToList()).OrderBy(x => x.Max(y => y.Ts))];
        // Ein Fehler hat die Zahlen 0 und 0 und schlüge sonst jedes Minus.
        var mitBestem = gruppen.Select(x => (Beste: x.Where(y => y.Fehler is null).MaxBy(Abstand) ?? x[^1], Alle: x));
        static double? Monatlich(Zeile x) => x.Monate is { Length: > 0 } m ? m.Average() : null;
        var zeigen = (ordnung == "zweit" ? mitBestem.Where(x => x.Beste.Fehler is null).OrderByDescending(x => x.Beste.Zwei is { } b ? b.Ok ? 2 : 1 : 0).ThenByDescending(x => Abstand(x.Beste)) : ordnung == "monat" ? mitBestem.Where(x => x.Beste.Fehler is null).OrderByDescending(x => Monatlich(x.Beste) ?? double.MinValue).ThenByDescending(x => Abstand(x.Beste)) : ordnung == "fair" ? mitBestem.Where(x => x.Beste.Fehler is null).OrderByDescending(x => x.Beste.Fair ?? double.MinValue).ThenByDescending(x => Abstand(x.Beste)) : ordnung == "unterschied" ? mitBestem.Where(x => x.Beste.Fehler is null).OrderByDescending(x => Abstand(x.Beste)) : mitBestem.Reverse()).Take(100)
            .Select(x => new { erste = x.Beste, versuche = x.Alle.Count, weitere = x.Alle.Where(y => !ReferenceEquals(y, x.Beste) && (y.Fehler is null || x.Alle.Count < 5)).OrderByDescending(y => string.IsNullOrEmpty(ordnung) ? 0 : Abstand(y)).Take(40) });
        object? Lang(string name, IEnumerable<Zeile> x)
        {
            var z = x.ToArray();
            if (z.Length == 0) return null;
            var plus = z.Select(y => y.Pruef - y.Halten - y.Erster).Order().ToArray();
            return new
            {
                name, zahl = z.Length, kurz = z.Average(y => y.Erster), lang = z.Average(y => y.Pruef - y.Halten),
                mitte = (plus[(plus.Length - 1) / 2] + plus[plus.Length / 2]) / 2,
                besser = 100.0 * plus.Count(y => y > 0.05) / z.Length, schlechter = 100.0 * plus.Count(y => y < -0.05) / z.Length,
            };
        }
        // Seit dem 27.12.2026 bekommt jede Aktie alle Versuche. Ältere feine Läufe gab es nur nach einem Minus, die wären hier geschönt.
        static bool Neu(List<Zeile> block, Zeile y) => y.Versuch == "fein" && y.Seed != block[0].Seed;
        // Jede Art gegen den ersten Versuch derselben Aktie. „wieder“ ist die Kontrolle: Was ein anderer Seed schafft, ist kein Verdienst des Rasters.
        object? Gegen(string name, double weite, Func<List<Zeile>, Zeile, bool> passt)
        {
            var paare = bloecke.Where(x => x[0].Fehler is null && x[0].Versuch == "normal").Select(x => (Erster: x[0], Art: x.FirstOrDefault(y => y.Fehler is null && passt(x, y)))).Where(x => x.Art is not null).ToArray();
            if (paare.Length < 2) return null;
            var plus = BoersenMeister.Messen([.. paare.Select(x => Abstand(x.Art!) - Abstand(x.Erster))]);
            return new { name, weite, zahl = paare.Length, unterschied = paare.Average(x => Abstand(x.Art!)), normal = paare.Average(x => Abstand(x.Erster)), plus = plus.Mittel, fehler = plus.Fehler };
        }
        var raster = new[]
        {
            Gegen("Normales Raster, anderer Seed", 1, (_, y) => y.Versuch == "wieder"),
            Gegen("Feines Raster", 0.6, (x, y) => Neu(x, y) && y.Weite == 0.6),
            Gegen("Sehr feines Raster, bis 27.12.2026", 0.35, (x, y) => Neu(x, y) && y.Weite == 0.35),
        }.Where(x => x is not null).ToArray();
        // Mehrfachprüfung: Was bringt es, den besten Versuch zu nehmen? Nach dem Lernteil gewählt ist ehrlich, nach dem Prüfteil nur im Nachhinein möglich.
        var mehrfach = bloecke.Select(x => x.Where(y => y.Fehler is null && (y.Versuch is "normal" or "wieder" || Neu(x, y))).ToArray()).Where(x => x.Length > 1).ToArray();
        // Was vom besten Versuch übrig bleibt: je Aktie eine Stimme
        var mitZwei = ganz.Where(x => x.Zwei is not null).GroupBy(x => x.Symbol).Select(x => (Beste: x.MaxBy(Abstand)!, Alle: x.Average(y => y.Zwei!.Abstand))).ToArray();
        var langZeilen = ganz.Where(x => x.Versuch == "lang").ToArray();
        return new
        {
            jetzt = Jetzt, mindestens = BoersenMeister.Mindestens,
            fremd = lauf is { Aktiv: true } && lauf.Nutzer != nutzer,
            // Beide Marathons dieses Spielers, der erste zuerst. „lauf“ ist der, den die Seite gerade zeigt.
            beide = beide.Select(x => new { x.Aktiv, x.Beginn, x.Ende, x.ListenName, x.Kauf, x.Tief, x.Grundstock, x.Pausiert, x.Liste, x.Takt, x.Jahre, x.Laenge, x.Quote, x.Duelle, x.KiMix }).ToArray(),
            lauf = meiner is null ? null : new { meiner.Aktiv, meiner.Beginn, meiner.Ende, meiner.ListenName, meiner.Kauf, meiner.Tief, meiner.Grundstock,
                meiner.Pausiert, meiner.Rest, meiner.Liste, meiner.Takt, meiner.Jahre, meiner.Laenge, meiner.Quote, meiner.Duelle, meiner.KiMix,
                arten = Arten(meiner).Select(x => new { takt = BoersenTakt.Lesen(x.Takt).Name, x.Jahre }) },
            tempo, last = _last, fertig = aktuell.Length, laeufe = meiner is null ? 0 : ganz.Count(x => Gehoert(x, meiner)),
            warten = Math.Max(0, (_warteBis - DateTimeOffset.UtcNow).TotalSeconds),
            laufend = meiner is null ? [] : _laufend.Values.Where(x => x.Lauf == meiner.Beginn).OrderBy(x => x.Tief).ThenBy(x => x.Balken)
                .Select(x => new { x.Symbol, x.Name, x.Tief, x.TaktName, x.Seit, stand = BoersenFortschritt.Lesen(x.Balken) }).ToArray<object>(),
            gesamt, zahl = gruppen.Count, fehler = alle.Length - ganz.Length,
            lang = new[] { Lang("Kauftraining", langZeilen.Where(x => !x.Tief)), Lang("Tiefentraining", langZeilen.Where(x => x.Tief)) }.Where(x => x is not null),
            mehrfach = mehrfach.Length == 0 ? null : new
            {
                zahl = mehrfach.Length, versuche = mehrfach.Average(x => x.Length), erster = mehrfach.Average(x => Abstand(x[0])),
                lernteil = mehrfach.Average(x => Abstand(x.MaxBy(y => y.Lern)!)), bester = mehrfach.Average(x => x.Max(Abstand)),
                schnitt = mehrfach.Average(x => x.Average(Abstand)),
            },
            zweit = mitZwei.Length == 0 ? null : new
            {
                zahl = mitZwei.Length, bestaetigt = mitZwei.Count(x => x.Beste.Zwei!.Ok), vorher = mitZwei.Average(x => Abstand(x.Beste)),
                nachher = mitZwei.Average(x => x.Beste.Zwei!.Abstand), fair = mitZwei.Average(x => x.Beste.Zwei!.Fair), alle = mitZwei.Average(x => x.Alle),
            },
            // Für die Vergleichszeile „alle Kurse zusammen nur gehalten“ (BoersenTendenz)
            kurse = gut.GroupBy(x => x.Symbol).Select(x => x.Last()).Select(x => BoersenTendenz.Kurz(x.Symbol, x.Ts - x.Jahre * 365 * 86400, x.Ts)).ToArray(),
            raster,
            ki = KiTafel(bloecke),
            gruppen = new[]
            {
                Gruppe("Alle", gut), Gruppe("Kauftraining", gut.Where(x => !x.Tief)), Gruppe("Tiefentraining", gut.Where(x => x.Tief)),
                Gruppe("Kurs gestiegen", gut.Where(x => x.Halten >= 0)), Gruppe("Kurs gefallen", gut.Where(x => x.Halten < 0)),
            }.Concat(gut.GroupBy(x => (x.TaktName, x.Jahre)).OrderBy(x => x.Key.TaktName, StringComparer.Ordinal).ThenBy(x => x.Key.Jahre)
                .Select(x => Gruppe($"{x.Key.TaktName}, {x.Key.Jahre.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} Jahre", x))),
            zeilen = zeigen,
        };
    }

    /// <summary>
    /// Alle Kombinationen der KI-Schalter nebeneinander, an denselben Aktien: Wissen × Bremse × Aktienauswahl, für beide Trainings getrennt, dazu die KI allein.
    /// Die Auswahl „nur ruhige“ nimmt Aktien, bei denen die KI am letzten Tag <b>vor</b> dem Prüfteil weniger Unruhe erwartete als üblich.
    /// </summary>
    private static object? KiTafel(List<List<Zeile>> bloecke)
    {
        var namen = new[] { false, true }.SelectMany(w => BoersenKi.Bremsen.Select(b => (Wissen: w, Bremse: b, Name: BoersenKi.Name(w, b)))).ToArray();
        // Nur Aktien mit allen acht Kombinationen und nur die neueste Fassung der KI, sonst vergliche man zwei verschiedene
        var alle = bloecke.Where(x => x[^1].KiFassung is not null).ToArray();
        if (alle.Length == 0) return null;
        var fassung = alle[^1][0].KiFassung;
        // Ohne Ertrag der KI begann der Prüfteil vor 2024: Diese Kurse kannte sie schon, der Vergleich wäre geschönt
        var neue = alle.Where(x => x[0].KiFassung == fassung).ToArray();
        var fertig = neue.Where(x => x[0].KiErtrag is not null).Select(x => (Erste: x[0], Je: x.Where(y => y.Fehler is null && y.KiFassung == fassung).GroupBy(y => y.Versuch).ToDictionary(y => y.Key, y => y.First())))
            .Where(x => namen.All(n => x.Je.ContainsKey(n.Name))).ToArray();
        static double Kappen(double x) => Math.Clamp(x, -50, 50);
        static double Abstand(Zeile x) => x.Pruef - x.Halten;
        var gruppen = new List<object>();
        foreach (var tief in new[] { false, true })
            foreach (var ruhig in new[] { false, true })
            {
                var z = fertig.Where(x => x.Erste.Tief == tief && (!ruhig || x.Erste.KiLage < 1)).ToArray();
                if (z.Length == 0) continue;
                // Eine Aktie kann mehrmals drankommen (anderer Takt oder Seed): Sie zählt im Fehler nur einmal
                (double Mittel, double Fehler) Gegen(Func<Dictionary<string, Zeile>, double> was) => BoersenMeister.Messen([.. z.GroupBy(x => x.Erste.Symbol).Select(g => g.Average(x => Kappen(was(x.Je)) - Kappen(Abstand(x.Je["normal"]))))]);
                object Zeigen(string art, bool wissen, string bremse, Func<Dictionary<string, Zeile>, double> was)
                {
                    var (mittel, fehler) = Gegen(was);
                    return new { art, wissen, bremse, abstand = z.Average(x => was(x.Je)), besser = 100.0 * z.Count(x => was(x.Je) > 0) / z.Length, plus = mittel, fehler };
                }
                var zeilen = namen.Select(n => Zeigen(n.Name == "normal" ? "ohne" : "mit", n.Wissen, n.Bremse, je => Abstand(je[n.Name]))).ToList();
                zeilen.Add(Zeigen("allein", false, "", je => je["normal"].KiErtrag!.Value - je["normal"].Halten));
                gruppen.Add(new { tief, ruhig, zahl = z.Length, aktien = z.Select(x => x.Erste.Symbol).Distinct().Count(), halten = z.Average(x => x.Je["normal"].Halten), zeilen });
            }
        return new { fassung, zahl = fertig.Length, offen = neue.Count(x => x[0].KiErtrag is not null) - fertig.Length, alt = neue.Count(x => x[0].KiErtrag is null), gruppen };
    }

    // ───────────────────────────── Die Arbeit ─────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        try
        {
            if (File.Exists(StandDatei)) _lauf = JsonSerializer.Deserialize<Lauf>(await File.ReadAllTextAsync(StandDatei, ende));
            if (File.Exists(ZweiteDatei)) _zweiter = JsonSerializer.Deserialize<Lauf>(await File.ReadAllTextAsync(ZweiteDatei, ende));
        }
        catch (Exception ex) when (ex is JsonException or IOException) { logger.LogWarning(ex, "Marathon: gespeicherter Stand unlesbar"); }
        _ = LastMessenAsync(ende);
        try { if (Directory.Exists(KursOrdner)) foreach (var x in Directory.EnumerateFiles(KursOrdner)) if (File.GetLastWriteTimeUtc(x) < DateTime.UtcNow.AddDays(-2)) File.Delete(x); }
        catch (IOException) { /* beim nächsten Start */ }
        // Ein Lauf von früher zählt noch bis zu 2 große Rechnungen je CPU: auf die kleinen umstellen.
        if (_lauf is { } alt) { (alt.Kauf, alt.Tief) = Kleine(alt.Kauf, alt.Tief); alt.Klein = true; }
        // Nach einem Neustart erst die Seite hochkommen lassen, dann weiterrechnen.
        if (Rechnet(_lauf) || Rechnet(_zweiter)) { await Task.Delay(8000, ende); Wecken(); }
        var arbeiten = new List<Task>();
        try
        {
            while (!ende.IsCancellationRequested)
            {
                await _start.WaitAsync(ende);
                arbeiten.RemoveAll(x => x.IsCompleted);
                lock (_schloss)
                    foreach (var l in new[] { _lauf, _zweiter })
                        if (Rechnet(l) && !_stopps.ContainsKey(l!))
                        {
                            var stopp = _stopps[l!] = CancellationTokenSource.CreateLinkedTokenSource(ende);
                            arbeiten.Add(Task.Run(() => LaufenAsync(l!, stopp), CancellationToken.None));
                        }
            }
        }
        // Beim Herunterfahren merkt sich jede Spur noch ihre angefangene Aktie.
        finally { await Task.WhenAll(arbeiten); }
    }

    private async Task LaufenAsync(Lauf lauf, CancellationTokenSource stopp)
    {
        try
        {
            var (_, werte) = spiel.IndexLesen(lauf.Liste);
            if (lauf.KiMix) werte = Kennt(werte);
            if (werte.Count == 0) throw new BoersenFehler("Die Schätzungen der KI fehlen");
            var wuerfel = new Random(lauf.Seed);
            for (var i = werte.Count - 1; i > 0; i--) { var j = wuerfel.Next(i + 1); (werte[i], werte[j]) = (werte[j], werte[i]); }
            // Kauf füllt die Plätze von vorn (CPU 1), Tief von hinten (CPU 2, dort bleibt der Speicher). So treffen sie sich nie.
            // Rechnet ein zweiter Marathon mit, weicht BoersenTief.PlatzNehmen auf den freiesten Platz daneben aus.
            await Task.WhenAll(Enumerable.Range(0, lauf.Kauf).Select(n => SpurAsync(lauf, werte, false, n, n, stopp.Token))
                .Concat(Enumerable.Range(0, lauf.Tief).Select(n => SpurAsync(lauf, werte, true, n, BoersenTief.MarathonPlaetze.Length - 1 - n, stopp.Token))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Marathon abgebrochen"); }
        catch (OperationCanceledException) { /* Pause, Abbruch oder Neustart */ }
        lock (_schloss)
        {
            _stopps.Remove(lauf);
            // Beim Herunterfahren und bei „Pause“ bleibt er „aktiv“ stehen und macht später weiter; „Abbrechen“ hat das schon eingetragen.
            if (!stopp.IsCancellationRequested)
            {
                if (lauf.Aktiv) BoersenNachrichten.Senden(lauf.Nutzer, $"Marathon ist fertig: {lauf.ListenName}", "Die Ergebnisse stehen im Reiter Marathon.", "ok", "marathon");
                lauf.Aktiv = false;
            }
            Aufruecken();
            Sichern();
            if (Rechnet(lauf)) Wecken();   // schon wieder fortgesetzt, während die Pause noch lief
        }
    }

    private static bool Rechnet(Lauf? l) => l is { Aktiv: true, Pausiert: false };
    /// <summary>Endet der erste von zwei Marathons, rückt der zweite nach. Der beendete bleibt dahinter sichtbar. Nur unter _schloss.</summary>
    private void Aufruecken() { if (_lauf is not { Aktiv: true } && _zweiter is { Aktiv: true }) (_lauf, _zweiter) = (_zweiter, _lauf); }
    /// <summary>Der gemeinte Marathon dieses Spielers (nach Beginn), sonst sein erster. Nur unter _schloss.</summary>
    private Lauf? Meiner(string nutzer, long beginn)
    {
        var meine = new[] { _lauf, _zweiter }.Where(x => x?.Nutzer == nutzer).ToArray();
        return meine.FirstOrDefault(x => x!.Beginn == beginn) ?? meine.FirstOrDefault();
    }
    private static bool Gehoert(Zeile x, Lauf l) => x.Lauf == 0 ? x.Ts >= l.Beginn : x.Lauf == l.Beginn;

    /// <summary>Darf diese Spur gerade rechnen? Zu zweit teilen sich die Marathons die Plätze, Kauf und Tief behalten dabei ihr Verhältnis.</summary>
    private bool Dran(Lauf lauf, bool tief, int nummer)
    {
        lock (_schloss)
        {
            var anderer = ReferenceEquals(lauf, _lauf) ? _zweiter : _lauf;
            var (alle, frei) = (lauf.Kauf + lauf.Tief, BoersenMeister.Anteil(lauf.Kauf + lauf.Tief, Rechnet(anderer) ? anderer!.Kauf + anderer.Tief : 0));
            var kauf = lauf.Tief == 0 ? frei : lauf.Kauf == 0 ? 0 : Math.Clamp((int)Math.Round((double)lauf.Kauf * frei / alle), 1, Math.Max(1, frei - 1));
            return nummer < (tief ? frei - kauf : kauf);
        }
    }

    /// <summary>Eine Spur: rechnet eine Aktie nach der anderen, bis die Zeit um ist.</summary>
    private async Task SpurAsync(Lauf lauf, List<(string Symbol, string Name)> werte, bool tief, int nummer, int platz, CancellationToken ende)
    {
        var balken = $"marathon|{lauf.Beginn}|{(tief ? "tief" : "kauf")}|{nummer}";
        try
        {
            await Task.Delay(nummer * 1000 + (tief ? 500 : 0), ende);   // nicht alle im selben Augenblick beim Kursdienst
            while (Jetzt < lauf.Ende)
            {
                // Rechnet ein zweiter mit, setzt die Hälfte der Spuren aus, jeweils nach ihrer angefangenen Aktie.
                if (!Dran(lauf, tief, nummer)) { await Task.Delay(2000, ende); continue; }
                if (lauf.Duelle && nummer % 2 == 1)
                {
                    await meister.DuelleAsync(lauf.Nutzer, lauf.Liste, lauf.Takt, lauf.Jahre > 0 ? lauf.Jahre.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", platz, lauf.Ende, ende, () => Dran(lauf, tief, nummer));
                    await Task.Delay(1000, ende);
                    continue;
                }
                int nr;
                var offen = tief ? lauf.OffenTief : lauf.OffenKauf;
                lock (_schloss)
                {
                    if (offen.Count > 0) { nr = offen[0]; offen.RemoveAt(0); }
                    else nr = tief ? ++lauf.NrTief : ++lauf.NrKauf;
                    Sichern();
                }
                var (symbol, name) = werte[nr % werte.Count];
                // Beim nächsten Durchgang durch die Liste bekommt jede Aktie den anderen Takt, danach einen neuen Seed.
                var runde = nr / werte.Count;
                var arten = Arten(lauf);
                var (takt, jahre) = arten[(nr + runde) % arten.Length];
                // Die Suchgebiete wechseln von Aktie zu Aktie, sonst hinge am Vergleich der Raster immer dasselbe Gebiet.
                var seed = 1 + nr % 8 + 8 * (runde / arten.Length);
                try { await RechnenAsync(lauf, symbol, name, tief, takt, jahre, seed, platz, balken, $"{(tief ? "tief" : "kauf")}|{nr}", ende); }
                catch (OperationCanceledException) { lock (_schloss) { offen.Add(nr); Sichern(); } throw; }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task RechnenAsync(Lauf lauf, string symbol, string name, bool tief, string takt, double jahre, int seed, int platz, string balken, string halb, CancellationToken ende)
    {
        List<Halb> fertig;
        lock (_schloss) if (!lauf.Halbe.TryGetValue(halb, out fertig!)) lauf.Halbe[halb] = fertig = [];
        var eigene = true;
        var taktName = BoersenTakt.Lesen(takt).Name;
        var d = Frage(symbol, takt, jahre, lauf.Quote, lauf.Grundstock, seed);
        d["laenge"] = lauf.Laenge;
        if (lauf.KiMix) d["kiMix"] = true;
        if (lauf.Zweit) d["zweit"] = true;
        var fassung = lauf.KiMix ? KiTraining.SchaetzungVon(symbol)?["nr"]?.ToString() : null;
        for (var versuch = 0; ; versuch++)
        {
            if (_warteBis > DateTimeOffset.UtcNow)
            {
                // Solange der Kursdienst bremst: Aktien, deren Kurse schon da sind, mit neuem Seed.
                var arten = Arten(lauf);
                var bekannt = _da.Where(x => x.Value.Liste == lauf.Liste && arten.Contains((x.Key.Takt, x.Value.Jahre))).ToArray();
                if (bekannt.Length == 0) { await Task.Delay(1000, ende); continue; }
                var b = bekannt[Random.Shared.Next(bekannt.Length)];
                (symbol, name, takt, jahre, seed) = (b.Key.Symbol, b.Value.Name, b.Key.Takt, b.Value.Jahre, Random.Shared.Next(100, 900));
                taktName = BoersenTakt.Lesen(takt).Name;
                eigene = false;   // eine andere Aktie als die mit der Nummer: nichts davon merken
                (d["symbol"], d["takt"], d["jahre"], d["seed"]) = (symbol, takt, jahre, seed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            var beginn = DateTimeOffset.UtcNow;
            _laufend[balken] = new Laufend(symbol, name, tief, taktName, balken, Jetzt, lauf.Beginn);
            try
            {
                if (eigene) lock (_schloss) d["fertig"] = JsonSerializer.SerializeToNode(fertig, JsonSerializerOptions.Web); else d.Remove("fertig");
                double? erster = eigene && fertig.Count > 0 ? fertig[0].Unterschied : null;
                await BoersenTief.ImProgramm(await spiel.EinstellungenAsync(lauf.Nutzer), d, KursOrdner, tief, platz, balken, ende, teil: r =>
                {
                    var z = r["zeile"].Deserialize<BoersenSpiel.ReihenZeile>(JsonSerializerOptions.Web)!;
                    erster ??= z.Unterschied;
                    var neu = new Zeile(Jetzt, symbol, name, tief, taktName, jahre, z.Pruef, z.Halten, z.Lern, z.Handel, z.GebuehrAnteil, z.PWert, z.Sekunden,
                        (int)r["seed"]!, null, (string)r["versuch"]!, (double)r["weite"]!, erster.Value,
                        (double?)r["kiErtrag"], (double?)r["kiLage"], fassung, lauf.Beginn, z.Fair, r["monate"]?.Deserialize<double[]>(), r["zwei"]?.Deserialize<BoersenZweitpruefung>(JsonSerializerOptions.Web));
                    Merken(lauf.Nutzer, neu, r["fonds"]);
                    BildSichern(lauf.Nutzer, neu, r["diagramm"]);
                    if (eigene) lock (_schloss) { fertig.Add(new(neu.Versuch, neu.Weite, neu.Seed, z.Unterschied)); Sichern(); }
                });
                lock (_schloss) { lauf.Halbe.Remove(halb); Sichern(); }
                _da[(symbol, takt)] = (name, jahre, lauf.Liste);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Bremst der Kursdienst, warten alle Spuren kurz: Weiterfragen verlängerte nur die Sperre.
                if (ex.Message.Contains("Kursdienst bremst") && versuch < 5) { _warteBis = DateTimeOffset.UtcNow.AddSeconds(60); continue; }
                Merken(lauf.Nutzer, new Zeile(Jetzt, symbol, name, tief, taktName, jahre, 0, 0, 0, 0, 0, -1, (DateTimeOffset.UtcNow - beginn).TotalSeconds, seed,
                    ex is BoersenFehler ? ex.Message : "Die Rechnung ist fehlgeschlagen", Lauf: lauf.Beginn));
                lock (_schloss) { lauf.Halbe.Remove(halb); Sichern(); }
                if (ex is not BoersenFehler) logger.LogWarning(ex, "Marathon: {Symbol} fehlgeschlagen", symbol);
                await Task.Delay(1000, ende);
                return;
            }
            finally { _laufend.TryRemove(balken, out _); }
        }
    }

    // ───────────────────────────── Speichern ─────────────────────────────

    private List<Zeile> Zeilen(string nutzer) => _zeilen.GetOrAdd(nutzer, n =>
    {
        var aus = new List<Zeile>();
        if (File.Exists(ZeilenDatei(n)))
            foreach (var z in File.ReadLines(ZeilenDatei(n)))
                try { if (JsonSerializer.Deserialize<Zeile>(z) is { } x) aus.Add(x); }
                catch (JsonException) { /* halbe letzte Zeile nach einem Absturz */ }
        return aus.Count > ZeilenHoechstens ? aus[^ZeilenHoechstens..] : aus;
    });

    private void Merken(string nutzer, Zeile z, JsonNode? fonds = null)
    {
        lock (_schloss)
        {
            var alle = Zeilen(nutzer);
            alle.Add(z);
            if (alle.Count > ZeilenHoechstens) alle.RemoveRange(0, alle.Count - ZeilenHoechstens);
            try { Directory.CreateDirectory(_ordner); File.AppendAllText(ZeilenDatei(nutzer), JsonSerializer.Serialize(z) + "\n");
                if (fonds is not null) File.AppendAllText(FondsDatei(nutzer), Kennung(z) + "\t" + fonds.ToJsonString() + "\n"); }
            catch (IOException ex) { logger.LogWarning(ex, "Marathon: Ergebnis nicht gespeichert"); }
        }
    }

    private void Sichern()
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            File.WriteAllText(StandDatei + ".neu", JsonSerializer.Serialize(_lauf));
            File.Move(StandDatei + ".neu", StandDatei, overwrite: true);
            if (_zweiter is null) { File.Delete(ZweiteDatei); return; }
            File.WriteAllText(ZweiteDatei + ".neu", JsonSerializer.Serialize(_zweiter));
            File.Move(ZweiteDatei + ".neu", ZweiteDatei, overwrite: true);
        }
        catch (IOException ex) { logger.LogWarning(ex, "Marathon: Stand nicht gespeichert"); }
    }

    /// <summary>Wie stark der ganze Server gerade rechnet, in Prozent aller Kerne.</summary>
    private async Task LastMessenAsync(CancellationToken ende)
    {
        try
        {
            (double Frei, double Alles) vorher = default;
            while (File.Exists("/proc/stat"))
            {
                var t = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(double.Parse).ToArray();
                var neu = (Frei: t[3] + t[4], Alles: t.Sum());
                if (neu.Alles > vorher.Alles) _last = 100 * (1 - (neu.Frei - vorher.Frei) / (neu.Alles - vorher.Alles));
                vorher = neu;
                await Task.Delay(3000, ende);
            }
        }
        catch (OperationCanceledException) { }
    }
}
