using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Reiter „Tagestraining“ (tagestraining.js, Wunsch vom 01.01.2027: „genauere Berechnungen wie der Kauftrainer, nur besser und aktueller“). Der Nutzer legt Aktien fest, der Server rechnet
/// jeden Tag nach.
///
/// <para><b>Mitlaufend lernen:</b> Das Kauftraining lernt aus zwei Dritteln des Zeitraums und prüft einmal am Rest. Hier wird für jeden der letzten zwölf Monate neu gelernt, immer nur aus den
/// fünf Jahren davor, und dann in diesem Monat gehandelt. Der Bestand geht von Monat zu Monat weiter (<see cref="TagesBestand"/>). Das gibt zwölf Prüfungen statt einer.</para>
///
/// <para><b>Drei Lerner:</b> Dieselbe Aktie bringt je nach Seed sehr verschiedene Ergebnisse. Deshalb rechnen drei mit je einem Drittel des Geldes, gezeigt wird ihr Schnitt.</para>
///
/// <para><b>Heute:</b> Zum Schluss lernt jeder der drei aus allen Kursen bis zum vorletzten Schluss und entscheidet am letzten. Das ist eine Anzeige, gehandelt wird nichts.</para>
///
/// <para>Fertige Monate werden gespeichert und nie neu gerechnet; am Tag fallen nur der laufende Monat und „heute“ an. Gerechnet wird in eigenen Programmen auf den Plätzen von Massentest und Live.</para>
/// </summary>
public sealed class BoersenTagestraining(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenTagestraining> logger) : BackgroundService
{
    public const int Hoechstens = 6;
    internal const int Monate = 12;
    private static readonly int[] Seeds = [1, 2, 3];
    private const int Zugleich = 6, TagSek = 86400;

    public sealed class Monat
    {
        public long Ab { get; set; }
        public long Bis { get; set; }
        /// <summary>null: Für diesen Monat gab es zu wenige Kurse zum Lernen.</summary>
        public TagesSchritt? Schritt { get; set; }
    }
    /// <summary>Was die drei an einem Tag getan hätten.</summary>
    public sealed record Signal(long Ts, double Kurs, string Was, string[] Stimmen, string[] Gruende);
    public sealed class Wert
    {
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        public List<Monat> Monate { get; set; } = [];
        public Monat? Laufend { get; set; }
        /// <summary>Zum Vergleich: am Anfang der zwölf Monate einmal gelernt und die Einstellung behalten, wie beim Kauftraining.</summary>
        public Monat? Einmal { get; set; }
        public List<Signal> Signale { get; set; } = [];
        /// <summary>Bis zu diesem Tag (Mitternacht Weltzeit) ist alles gerechnet.</summary>
        public long Stand { get; set; }
        public string? Fehler { get; set; }
        public long WarteBis { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public int Schritt { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public int Schritte { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public string Gerade { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public long Seit { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public CancellationTokenSource? Stopp { get; set; }
    }
    public sealed class Konto
    {
        public string Nutzer { get; set; } = "";
        public List<Wert> Werte { get; set; } = [];
    }

    private readonly string _ordner = konfiguration["Boerse:TagestrainingOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "tagestraining");
    private readonly Dictionary<string, Konto> _konten = [];
    private readonly Lock _schloss = new();
    private readonly SemaphoreSlim _wecker = new(0, 1), _plaetze = new(Zugleich, Zugleich);
    private readonly ConcurrentDictionary<Wert, Task> _laufend = new();
    private bool _bereit;

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>Der letzte fertige Börsentag endet um Mitternacht Weltzeit. Zwanzig Minuten Luft, bis der Kursdienst ihn hat.</summary>
    private static long Heute => (Jetzt - 1200) / TagSek * TagSek;
    private static long MonatAb(long ts) { var d = DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime; return Unix(d.Year, d.Month); }
    private static long Unix(int jahr, int monat) => new DateTimeOffset(jahr, monat, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    private static long Verschoben(long monatAb, int um) => new DateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(monatAb).UtcDateTime.AddMonths(um), TimeSpan.Zero).ToUnixTimeSeconds();
    private string Datei(string nutzer) => Path.Combine(_ordner, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)))[..24].ToLowerInvariant() + ".json");
    private string KursOrdner => Path.Combine(_ordner, "kurse");

    // ───────────────────────────── Für die Seite ─────────────────────────────

    public object Stand(string nutzer)
    {
        lock (_schloss)
        {
            var werte = _konten.GetValueOrDefault(nutzer)?.Werte ?? [];
            return new { bereit = _bereit, hoechstens = Hoechstens, monate = Monate, lernjahre = BoersenSpiel.TagesLernjahre, lerner = Seeds.Length, heute = Heute, werte = werte.Select(Zeigen).ToArray() };
        }
    }

    /// <param name="d">„aktien“: die ganze neue Auswahl, je Eintrag symbol und name. Wer herausfällt, verliert seine Ergebnisse.</param>
    public async Task<object> WaehlenAsync(string nutzer, JsonObject d)
    {
        static string T(JsonObject x, string f) => x[f] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
        var neu = (d["aktien"] as JsonArray ?? []).OfType<JsonObject>().Select(x => (Symbol: BoersenKurse.SymbolPruefen(T(x, "symbol")), Name: T(x, "name"))).DistinctBy(x => x.Symbol).ToArray();
        if (neu.Length > Hoechstens) throw new BoersenFehler($"Höchstens {Hoechstens} Aktien. Nimm erst eine heraus.");
        if (!await spiel.HatSpielAsync(nutzer)) throw new BoersenFehler("Starte zuerst ein Spiel");
        lock (_schloss)
        {
            if (!_bereit) throw new BoersenFehler("Der Server startet gerade, bitte gleich noch einmal");
            if (!_konten.TryGetValue(nutzer, out var k)) _konten[nutzer] = k = new() { Nutzer = nutzer };
            foreach (var w in k.Werte.Where(w => neu.All(x => x.Symbol != w.Symbol))) w.Stopp?.Cancel();
            k.Werte = [.. neu.Select(x => k.Werte.FirstOrDefault(w => w.Symbol == x.Symbol) ?? new Wert { Symbol = x.Symbol, Name = x.Name.Length > 0 ? x.Name[..Math.Min(80, x.Name.Length)] : x.Symbol })];
            Sichern(k);
        }
        Wecken();
        return new { ok = true };
    }

    internal IEnumerable<CockpitZeile> Cockpit()
    {
        lock (_schloss)
            return [.. _konten.Values.SelectMany(k => k.Werte.Where(w => w.Stopp is not null).Select(w => new CockpitZeile("📅", "Tagestraining", k.Nutzer, $"{w.Name}: {w.Gerade}",
                w.Schritte > 0 ? 100.0 * w.Schritt / w.Schritte : -1, w.Seit, w.Schritte > 0 ? "laeuft" : "wartet")))];
    }

    private static object Zeigen(Wert w)
    {
        var l = w.Monate.Where(m => m.Schritt is not null).TakeLast(Monate).ToArray();
        // Monat für Monat: der Schnitt der drei, nur halten, und „gleich viel Geld gehalten“.
        static (double Lerner, double Halten, double Markt) Zahl(TagesSchritt s) => (s.Lerner.Average(x => x.Ertrag), s.Halten, s.Lerner.Average(x => x.ImMarkt));
        static object Zeile(Monat m)
        {
            var (a, h, im) = Zahl(m.Schritt!);
            return new { ab = m.Ab, bis = m.Bis, lerner = a, halten = h, imMarkt = im, handel = m.Schritt!.Lerner.Sum(x => x.Handel.Length) };
        }
        object? ergebnis = null;
        if (l.Length > 0)
        {
            var geld = Seeds.Select(_ => 1.0).ToArray();
            double halten = 1, fair = 1;
            var kurve = new List<double[]>();
            foreach (var m in w.Laufend?.Schritt is not null ? [.. l, w.Laufend] : l)
            {
                var s = m.Schritt!;
                var kurs0 = s.Kurs / (1 + s.Halten / 100);
                for (var i = 0; i < s.Zeiten.Length; i++)
                    kurve.Add([s.Zeiten[i], Math.Round((geld.Select((g, n) => g * s.Lerner[n].Weg[i]).Average() - 1) * 100, 2), Math.Round((halten * s.Kurse[i] / kurs0 - 1) * 100, 2)]);
                if (m == w.Laufend) break;
                for (var n = 0; n < geld.Length; n++) geld[n] *= 1 + s.Lerner[n].Ertrag / 100;
                halten *= 1 + s.Halten / 100;
                fair *= 1 + s.Halten * Zahl(s).Markt / 10000;
            }
            var abstand = l.Select(m => Zahl(m.Schritt!) is var z ? z.Lerner - z.Halten : 0).ToArray();
            var mittel = abstand.Average();
            ergebnis = new
            {
                monate = l.Select(Zeile).ToArray(), laufend = w.Laufend?.Schritt is null ? null : Zeile(w.Laufend),
                lerner = (geld.Average() - 1) * 100, einzeln = geld.Select(g => (g - 1) * 100).ToArray(), halten = (halten - 1) * 100, fair = (fair - 1) * 100,
                einmal = w.Einmal?.Schritt is { } e && w.Einmal.Ab == l[0].Ab && w.Einmal.Bis == l[^1].Bis ? e.Lerner.Average(x => x.Ertrag) : (double?)null,
                abstand = mittel, besser = abstand.Count(x => x > 0),
                // Streuung der Monate: So weit kann der mittlere Abstand allein durch Zufall danebenliegen.
                unsicher = abstand.Length > 2 ? 2 * Math.Sqrt(abstand.Sum(x => (x - mittel) * (x - mittel)) / (abstand.Length - 1) / abstand.Length) : (double?)null,
                kurve,
            };
        }
        var bestand = (w.Laufend?.Schritt ?? l.LastOrDefault()?.Schritt)?.Lerner.Average(x => x.Bestand.Anteil) * 100;
        return new
        {
            symbol = w.Symbol, name = w.Name, stand = w.Stand, fehler = w.Fehler, rechnet = w.Stopp is not null, gerade = w.Gerade, anteil = w.Schritte > 0 ? (double)w.Schritt / w.Schritte : 0,
            waehrung = l.LastOrDefault()?.Schritt?.Waehrung, bestand, ergebnis, signale = w.Signale.AsEnumerable().Reverse().Take(15).ToArray(),
        };
    }

    // ───────────────────────────── Die Arbeit ─────────────────────────────

    private void Wecken() { try { _wecker.Release(); } catch (SemaphoreFullException) { /* ist schon geweckt */ } }

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        try
        {
            Directory.CreateDirectory(KursOrdner);
            foreach (var x in Directory.EnumerateFiles(_ordner, "*.json"))
                try { if (JsonSerializer.Deserialize<Konto>(await File.ReadAllTextAsync(x, ende)) is { Nutzer.Length: > 0 } k) lock (_schloss) _konten[k.Nutzer] = k; }
                catch (JsonException ex) { logger.LogWarning(ex, "Tagestraining: {Datei} unlesbar", x); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Tagestraining: Ordner nicht lesbar"); }
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), ende);   // nach einem Neustart erst die Seite hochkommen lassen
            lock (_schloss) _bereit = true;
            while (true)
            {
                try { await AnstellenAsync(ende); }
                catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Tagestraining: Runde fehlgeschlagen"); }
                await _wecker.WaitAsync(TimeSpan.FromMinutes(2), ende);
            }
        }
        catch (OperationCanceledException) { /* Herunterfahren */ }
        await Task.WhenAll(_laufend.Values);
    }

    /// <summary>Stellt jede Aktie an, die für heute noch nicht gerechnet ist.</summary>
    private async Task AnstellenAsync(CancellationToken ende)
    {
        foreach (var x in Directory.EnumerateFiles(KursOrdner)) if (File.GetLastWriteTimeUtc(x) < DateTime.UtcNow.AddDays(-2)) File.Delete(x);
        var da = (await spiel.SuchKontenAsync()).Select(x => x.Nutzer).ToHashSet();
        lock (_schloss)
        {
            foreach (var weg in _konten.Keys.Where(x => !da.Contains(x)).ToArray())   // Konto gelöscht
            {
                foreach (var w in _konten[weg].Werte) w.Stopp?.Cancel();
                _konten.Remove(weg);
                File.Delete(Datei(weg));
            }
            var heute = Heute;
            foreach (var k in _konten.Values)
                foreach (var w in k.Werte.Where(w => w.Stopp is null && w.Stand < heute && w.WarteBis < Jetzt))
                {
                    // Sonntag und Montag früh gibt es für Aktien nichts Neues. Der Monatswechsel rechnet trotzdem.
                    if (w.Stand > 0 && !(w.Symbol.EndsWith("-EUR") || w.Symbol.EndsWith("-USD")) && MonatAb(w.Stand) == MonatAb(heute) && heute - w.Stand <= 2 * TagSek
                        && DateTimeOffset.FromUnixTimeSeconds(heute).DayOfWeek is DayOfWeek.Sunday or DayOfWeek.Monday && w.Stand >= Samstag(heute)) { w.Stand = heute; Sichern(k); continue; }
                    w.Stopp = CancellationTokenSource.CreateLinkedTokenSource(ende);
                    (w.Schritt, w.Schritte, w.Gerade, w.Seit) = (0, 0, "wartet auf einen freien Platz", Jetzt);
                    _laufend[w] = Task.Run(() => LaufenAsync(k, w, heute, w.Stopp.Token), CancellationToken.None);
                }
        }
    }

    private static long Samstag(long heute) { var t = DateTimeOffset.FromUnixTimeSeconds(heute).DayOfWeek; return heute - (t == DayOfWeek.Sunday ? 1 : 2) * TagSek; }

    private async Task LaufenAsync(Konto k, Wert w, long heute, CancellationToken ende)
    {
        var platz = false;
        try
        {
            await _plaetze.WaitAsync(ende);
            platz = true;
            await RechnenAsync(k, w, heute, ende);
            lock (_schloss) (w.Stand, w.Fehler, w.WarteBis) = (heute, null, 0);
        }
        catch (OperationCanceledException) { /* abgewählt oder Neustart */ }
        catch (Exception ex)
        {
            if (ex is not BoersenFehler) logger.LogWarning(ex, "Tagestraining: {Symbol} fehlgeschlagen", w.Symbol);
            // Zu junge Aktien erst morgen wieder, alles andere in zehn Minuten.
            lock (_schloss) (w.Fehler, w.WarteBis) = (ex is BoersenFehler ? ex.Message : "Die Rechnung ist fehlgeschlagen", ZuWenig(ex) ? heute + TagSek + 1200 : Jetzt + 600);
        }
        finally
        {
            if (platz) _plaetze.Release();
            lock (_schloss)
            {
                w.Stopp?.Dispose();
                w.Stopp = null;
                _laufend.TryRemove(w, out _);
                if (_konten.GetValueOrDefault(k.Nutzer) == k) Sichern(k);
            }
        }
    }

    private static bool ZuWenig(Exception ex) => ex is BoersenFehler && (ex.Message.Contains("zu wenig", StringComparison.OrdinalIgnoreCase) || ex.Message.StartsWith("Keine Kursdaten"));

    private async Task RechnenAsync(Konto k, Wert w, long heute, CancellationToken ende)
    {
        var dieser = MonatAb(heute);
        // War der Server über einen Monat aus, geht es beim letzten fertigen Monat weiter.
        var ab = w.Monate.Count > 0 ? w.Monate[^1].Bis : Verschoben(dieser, -Monate);
        var offen = new List<long>();
        for (var m = ab; m < dieser; m = Verschoben(m, 1)) offen.Add(m);
        var anfang = Verschoben(dieser, -Monate);
        lock (_schloss) w.Schritte = offen.Count + 2 + (w.Einmal?.Bis == dieser ? 0 : 1);

        void Melden(string was) { lock (_schloss) w.Gerade = was; }
        void Fertig() { lock (_schloss) { w.Schritt++; if (_konten.GetValueOrDefault(k.Nutzer) == k) Sichern(k); } }
        TagesBestand[]? Bestand() => w.Monate.LastOrDefault()?.Schritt?.Lerner.Select(x => x.Bestand).ToArray();

        foreach (var m in offen)
        {
            var name = DateTimeOffset.FromUnixTimeSeconds(m).ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
            Melden($"lernt für {name}");
            TagesSchritt? s = null;
            try { s = await SchrittAsync(k.Nutzer, w.Symbol, m, Verschoben(m, 1), Bestand(), ende); }
            catch (BoersenFehler ex) when (ZuWenig(ex)) { /* so früh gab es die Aktie noch nicht lange genug */ }
            lock (_schloss)
            {
                if (s is not null && w.Name == w.Symbol) w.Name = s.Name;
                w.Monate.Add(new() { Ab = m, Bis = Verschoben(m, 1), Schritt = s });
                if (w.Monate.Count > Monate + 12) w.Monate.RemoveAt(0);
            }
            Fertig();
        }
        if (w.Monate.TakeLast(Monate).All(x => x.Schritt is null)) { lock (_schloss) w.Monate.Clear(); throw new BoersenFehler("Zu wenige Kurse: Diese Aktie gibt es noch nicht lange genug zum Lernen."); }

        Melden("rechnet den laufenden Monat");
        Monat? laufend = null;
        if (heute > dieser)
            try { laufend = new() { Ab = dieser, Bis = heute, Schritt = await SchrittAsync(k.Nutzer, w.Symbol, dieser, heute, Bestand(), ende) }; }
            catch (BoersenFehler ex) when (ex.Message == BoersenSpiel.NochKeineKurse) { /* Monatsanfang, Feiertag */ }
        lock (_schloss) w.Laufend = laufend;
        Fertig();

        Melden("lernt aus den Kursen bis heute");
        var h = await SchrittAsync(k.Nutzer, w.Symbol, 0, heute, laufend?.Schritt?.Lerner.Select(x => x.Bestand).ToArray() ?? Bestand(), ende);
        var stimmen = h.Lerner.Select(x => x.Handel.LastOrDefault() is { } t ? t.Kauf ? "kaufen" : "verkaufen" : x.Bestand.Anteil > 0.01 ? "halten" : "abwarten").ToArray();
        var mehrheit = stimmen.GroupBy(x => x).MaxBy(x => x.Count())!;
        var neu = new Signal(h.Letzter, h.Kurs, mehrheit.Count() * 2 > stimmen.Length ? mehrheit.Key : "uneinig", stimmen, [.. h.Lerner.Select(x => x.Handel.LastOrDefault()?.Grund ?? "")]);
        lock (_schloss)
        {
            var vorher = w.Signale.LastOrDefault(x => x.Ts < neu.Ts);
            w.Signale.RemoveAll(x => x.Ts >= neu.Ts);
            w.Signale.Add(neu);
            if (w.Signale.Count > 250) w.Signale.RemoveAt(0);
            if (vorher is not null && vorher.Was != neu.Was && neu.Was is "kaufen" or "verkaufen")
                BoersenNachrichten.Senden(k.Nutzer, $"Tagestraining: {w.Name} {neu.Was}", $"{mehrheit.Count()} von {stimmen.Length} Lernern würden jetzt {neu.Was}. Gehandelt wurde nichts.", "", "tagestraining");
        }
        Fertig();

        if (w.Einmal?.Bis != dieser)
        {
            Melden("rechnet den Vergleich mit dem Kauftraining");
            // Derselbe Anfang wie der erste Monat mit Ergebnis, sonst hinkte der Vergleich.
            var von = w.Monate.TakeLast(Monate).First(x => x.Schritt is not null).Ab;
            var e = await SchrittAsync(k.Nutzer, w.Symbol, Math.Max(von, anfang), dieser, null, ende);
            lock (_schloss) w.Einmal = new() { Ab = Math.Max(von, anfang), Bis = dieser, Schritt = e with { Zeiten = [], Kurse = [], Lerner = [.. e.Lerner.Select(x => x with { Weg = [], Handel = [] })] } };
            Fertig();
        }
    }

    /// <summary>Die drei Lerner gleichzeitig, jeder in seinem eigenen Programm. <paramref name="ab"/> 0 = nur der letzte Tag.</summary>
    private async Task<TagesSchritt> SchrittAsync(string nutzer, string symbol, long ab, long bis, TagesBestand[]? bestand, CancellationToken ende)
    {
        var einstellungen = await spiel.EinstellungenAsync(nutzer);
        using var alle = CancellationTokenSource.CreateLinkedTokenSource(ende);
        var teile = Seeds.Select(async (seed, n) =>
        {
            var d = new JsonObject { ["symbol"] = symbol, ["seeds"] = new JsonArray(seed), ["ab"] = ab, ["bisTs"] = bis, ["bestand"] = bestand is null ? null : JsonSerializer.SerializeToNode(new[] { bestand[n] }) };
            try
            {
                var r = await BoersenTief.ImProgramm(einstellungen, d, KursOrdner, false, BoersenTief.RechenPlaetze.Length > 0 ? n : -1, $"tagestraining|{nutzer}|{symbol}|{seed}", alle.Token, "tagestraining");
                return r.Deserialize<TagesSchritt>(JsonSerializerOptions.Web)!;
            }
            catch { await alle.CancelAsync(); throw; }
        }).ToArray();
        try { await Task.WhenAll(teile); }
        catch
        {
            // Der eigentliche Fehler, nicht das Abbrechen der beiden anderen
            if (!ende.IsCancellationRequested && teile.Select(t => t.Exception?.InnerException).FirstOrDefault(x => x is not null) is { } grund) throw grund;
            throw;
        }
        return teile[0].Result with { Lerner = [.. teile.Select(t => t.Result.Lerner[0])] };
    }

    /// <summary>Nur unter _schloss.</summary>
    private void Sichern(Konto k)
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            File.WriteAllBytes(Datei(k.Nutzer) + ".neu", JsonSerializer.SerializeToUtf8Bytes(k));
            File.Move(Datei(k.Nutzer) + ".neu", Datei(k.Nutzer), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Tagestraining: Stand nicht gespeichert"); }
    }
}
