using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

public sealed partial class BoersenSpiel
{
    /// <summary>Was die Kaufsatz-Suche vom Spielstand braucht: die Werte im Depot, der größte zuerst, und die Gebühren.</summary>
    internal sealed record SuchKonto(string Nutzer, (string Symbol, string Name)[] Depot, Func<double, double> Gebuehr);

    internal async Task<List<SuchKonto>> SuchKontenAsync()
    {
        await AlleLadenAsync();
        var aus = new List<SuchKonto>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var gebuehren = new BoersenStand { Settings = s.Settings };
                // Dieselbe Münze in Euro und Dollar zählt einmal, mit dem größeren Bestand.
                var depot = s.Positions.Values.Where(p => p.Qty > 0).OrderByDescending(p => p.Cost).DistinctBy(p => System.Text.RegularExpressions.Regex.Replace(p.Symbol, "-(EUR|USD)$", "-"))
                    .Select(p => (p.Symbol, System.Text.RegularExpressions.Regex.Replace(p.Name, @"^Fonds \d+: ", ""))).ToArray();
                aus.Add(new(nutzer, depot, betrag => Gebuehr(gebuehren, betrag)));
            }
        return aus;
    }
}

/// <summary>
/// Reiter „Kaufsätze Bruteforce“ (kaufsuche.js): Für eine Aktie, die der Nutzer wählt, probieren fünf Profile ohne Pause massenhaft Pakete aus drei Kauf- und drei Verkaufssätzen aus. Gezeigt wird je Aktie das beste. Läuft von selbst,
/// bis der Nutzer sie anhält (Pausenknopf seit 29.12.2026). Benutzt weder die Trainings noch deren Rechenplätze oder Ergebnisse. Sagt keine Kurse voraus.
///
/// <para><b>Lernen:</b> die letzten zehn Jahre ohne die letzten zwei Monate, davon nur das Fünftel der Zeiträume, vor denen es ähnlich aussah wie jetzt (Wunsch vom 01.01.2027: stärker auf die letzten
/// zwei Monate eingehen; SuchMarkt.Aehnliche). Jede Woche beginnt ein Zeitraum von zwei Monaten mit neuem Startgeld, denn genau so
/// lang ist auch die Prüfung. Die Note ist der mittlere Ertrag minus dem, was „immer gleich viel Geld gehalten“ gebracht hätte: Sonst gewänne immer, wer am schnellsten kauft.</para>
///
/// <para><b>Falle (bis 29.12.2026 falsch):</b> „Gleich viel“ ist der mittlere Anteil über <b>alle</b> Lernzeiträume, nie der des einzelnen Zeitraums. Wer nach einem Rutsch kauft,
/// hat gerade in fallenden Zeiträumen viel angelegt; mit deren eigenem Anteil verglichen, bekam er selbst bei zufällig gemischten Kursen 2 bis 3 Punkte geschenkt.</para>
///
/// <para><b>Prüfen:</b> die letzten zwei Monate im 4-Stunden-Takt. Nach ihnen wird nie ausgesucht, sie werden nur gezeigt.</para>
///
/// <para><b>Fünf Instanzen je Aktie, alle gleichzeitig:</b> Jede gewählte Aktie (höchstens sechs) rechnet ohne Unterbrechung mit einem Faden je Profil, dazu reihum ein Depotwert, zusammen
/// höchstens 35 Fäden (Wunsch vom 29.12.2026: öfter aktualisieren, durchgehend rechnen). Nach jedem <see cref="Stueck"/> steht der neue Stand bereit.
/// Gesucht wird der Reihe nach (<see cref="Lauf"/>): an jeder Stelle eines Pakets alle Abwandlungen, die beste bleibt, dann die nächste Stelle. Nebenher kommen reihum die Werte aus dem Depot.</para>
/// </summary>
public sealed partial class BoersenKaufsuche(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenKaufsuche> logger) : BackgroundService
{
    /// <summary>So viele Pakete probiert jedes Profil einer Aktie am Stück. Danach warten ihre fünf Fäden aufeinander, so bekommen alle gleich viel, und das Ergebnis geht auf die Seite.</summary>
    private const int Stueck = 4_000;
    /// <summary>So lange rechnen die Aktien nebeneinander, bis Kurse, Auswahl und der nächste Depotwert dran sind.</summary>
    private const double RundeSek = 10;
    /// <summary>Haben alle fünf Profile einer Aktie so viele Pakete lang nichts Besseres gefunden und ist der Optimalbereich um ihr bestes ganz durchgerechnet (<see cref="ProfilStand.Abgesucht"/>), ist sie fertig, und die Suche hört dort von selbst auf (Wunsch vom 29.12.2026).</summary>
    public const int Schluss = 2_000_000;
    /// <summary>Weniger als so viele Punkte mehr gelten nicht als „besser“, sonst hörte sie nie auf.</summary>
    private const double Spuerbar = 0.05;
    /// <summary>Nach so vielen Paketen fängt ein Profil bei einer Aktie ganz von vorn an, ohne die bisher besten als Vorlage.</summary>
    public const int JeSuche = 4_000_000;
    private const int Pause = 10, HoechstensAktien = 60, HoechstensDepot = 30, MindestFenster = 40;
    public const int HoechstensAuswahl = 6;
    private const double Startgeld = 10000, NeueKurse = 1800, NeueKurseReihum = 3 * 3600, Tag = 86400;

    public sealed class Kandidat { public SuchPaket Paket { get; set; } = null!; public double Note { get; set; } }
    /// <summary>Beim Lernen und in den letzten zwei Monaten besser als Halten. Wert = die kleinere der beiden Zahlen: So zählt nur, was in beiden Zeiten gut war.
    /// <b>Die letzten zwei Monate sind für ihn keine unabhängige Prüfung mehr</b>, er wurde ja auch danach ausgesucht. Das muss überall dabeistehen.</summary>
    public sealed class Treffer { public SuchPaket Paket { get; set; } = null!; public double Lernen { get; set; } public double Zuletzt { get; set; } public double Wert => Math.Min(Lernen, Zuletzt); }
    /// <summary>„Weit hingeschaut“ rund um einen Treffer: erst <see cref="SuchProfil.Weit"/>, dann sein Optimalbereich. Findet sich dabei ein besserer, geht es um diesen herum weiter.</summary>
    public sealed class Spuer { public SuchPaket Um = null!; public IReadOnlyList<SuchPaket> Reihe = []; public int Pos; public bool Umkreis; }
    public sealed class ProfilStand
    {
        public long Versuche { get; set; }
        public long Seit { get; set; }
        /// <summary>Pakete seit der letzten spürbaren Verbesserung und die Note, die sie zuletzt brachte</summary>
        public long OhneNeu { get; set; }
        public double? Spur { get; set; }
        /// <summary>Das Beste aus allen Suchen.</summary>
        public Kandidat? Bester { get; set; }
        /// <summary>Die laufende Suche: Nummer, Versuche und ihr eigenes bestes Paket. Nur von diesem aus wird gesprungen.</summary>
        public int Nr { get; set; } = 1;
        public int InSuche { get; set; }
        public Kandidat? ImLauf { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public Lauf? Lauf;
        /// <summary>Um dieses Paket herum ist der Optimalbereich schon ganz durchgerechnet.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public string Umkreist = "";
        /// <summary>Das beste Paket, dessen Optimalbereich zum Schluss ganz durchgerechnet ist. Neue Kurse ändern daran nichts, sonst hörte die Suche nie auf.</summary>
        public string Abgesucht { get; set; } = "";
        /// <summary>Das beste Paket, das <b>auch in den letzten zwei Monaten</b> besser war als Halten. Bei ihm schaut die Suche besonders genau hin (<see cref="Spuer"/>).</summary>
        public Treffer? Treffer { get; set; }
        /// <summary>Dieser Treffer ist ganz abgesucht.</summary>
        public string Gespuert { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public Spuer? Spuer;
        /// <summary>Pakete, die rund um Treffer probiert wurden</summary>
        public long Spuerte { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public bool Offen => Treffer is not null && Gespuert != Schluessel(Treffer.Paket);
        /// <summary>Wert des Treffers bei der letzten spürbaren Verbesserung</summary>
        public double SpurWert { get; set; }
        /// <summary>Was die Seite zeigt: der Treffer, sonst das beste Paket beim Lernen. Groß steht dort die Zahl, nach der auch gesucht wird (Wunsch vom 29.12.2026).</summary>
        [System.Text.Json.Serialization.JsonIgnore] public SuchPaket? Gezeigt => Treffer?.Paket ?? Bester?.Paket;
        internal bool Fertig(SuchProfil p) => OhneNeu >= (long)Schluss * p.Geduld && (Bester is null || Abgesucht == Schluessel(Bester.Paket)) && !Offen;
    }
    /// <summary>
    /// Ein Durchgang der systematischen Suche. Er beginnt mit dem besten von einigen gewürfelten Paketen oder einem Sprung vom bisher besten und geht dann den
    /// <see cref="SuchProfil.Ablauf"/> reihum durch: grob, fein, dann Paare, zuletzt den Optimalbereich um das beste Paket vollständig. Hat eine ganze Runde nichts mehr verbessert, ist er fertig.
    /// </summary>
    public sealed class Lauf
    {
        public SuchPaket? Basis;
        public double Note = double.MinValue;
        /// <summary>So viele Pakete werden noch gewürfelt, bevor es der Reihe nach geht.</summary>
        public int Wuerfeln;
        /// <summary>Nummer im Ablauf, Platz in der Reihe, Schritte seit der letzten Verbesserung</summary>
        public int Schritt, Pos, OhneErfolg;
        public IReadOnlyList<SuchPaket>? Reihe;
        public Kandidat? Beste;
        public double? ZuletztNote;
        public List<Schritt> Schritte = [];
    }
    /// <summary>Eine Verbesserung: was an einer Stelle stand und was jetzt dort steht.</summary>
    public sealed record Schritt(int Stelle, string Vorher, string Nachher, double? NoteVorher, double Note);
    public sealed class Aktie
    {
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        public long Zuletzt { get; set; }
        /// <summary>Wann die Suche hier von selbst aufgehört hat; 0 = sie sucht noch.</summary>
        public long Fertig { get; set; }
        public List<ProfilStand> Profile { get; set; } = [];
    }
    public sealed class Ablage
    {
        public string Nutzer { get; set; } = "";
        /// <summary>Steigt, wenn alte Sätze nicht mehr zu lesen sind. 3 = Pakete aus drei Kauf- und drei Verkaufssätzen, Note berichtigt (29.12.2026), 5 = nur Paare, die zusammenpassen, 6 = gelernt nur aus ähnlichen Zeiten (beides 01.01.2027).</summary>
        public int Fassung { get; set; }
        public string Gewaehlt { get; set; } = "";
        /// <summary>Die nebeneinander verglichenen Aktien, in der Reihenfolge der Auswahl. Bis zum 29.12.2026 nur <see cref="Gewaehlt"/>.</summary>
        public List<string> Auswahl { get; set; } = [];
        public bool Pausiert { get; set; }
        /// <summary>Zeitpunkt der letzten fertigen Aktie, als „alles fertig“ gemeldet wurde: So kommt die Nachricht nur einmal.</summary>
        public long Gemeldet { get; set; }
        public List<Aktie> Aktien { get; set; } = [];
    }
    /// <summary>Eine Aktie, an der gerechnet wird, mit allem, was nicht auf die Platte muss.</summary>
    private sealed class Werk
    {
        public required Aktie A;
        public SuchMarkt? Markt;
        public double KurseTs, NaechsterVersuch;
        public string Hinweis = "";
        public object[]? Profile;
        /// <summary>Das Profil, dessen Paket beim Lernen am besten war; −1, solange keines etwas gefunden hat.</summary>
        public int Sieger = -1;
        public object[] Varianten = [], Bekannte = [];
        public object? Kurve, Kurz;
        /// <summary>Die große Zahl des besten Pakets, für die Nachricht am Ende</summary>
        public double? Geprueft;
        /// <summary>Für diese Aktie gibt es keine oder zu wenige Kurse: Auf sie wartet das Ende der Suche nicht.</summary>
        public bool OhneKurse;
        public bool Durch => A.Fertig > 0 || OhneKurse;
        /// <summary>Wann sie zuletzt dran war und wie viele Sekunden im Mittel dazwischen liegen.</summary>
        public double Dran, JeSekunde;
        /// <summary>Je Profil ein eigener Zufall und ein wiederverwendeter Plan: Mehrere Aktien rechnen gleichzeitig.</summary>
        public readonly Random[] Zufall = [.. SuchProfil.Liste.Select(_ => new Random())];
        public readonly SuchMarkt.Plan?[] Platz = new SuchMarkt.Plan?[SuchProfil.Liste.Length];
        /// <summary>Die Antwort für diese Aktie, zuletzt fertig gemacht, als ihre Fäden standen</summary>
        public object? Bild;
    }
    /// <summary>Nur der Rechenfaden ändert das Konto. Die Seite liest <see cref="Antwort"/> und legt höchstens einen <see cref="Wunsch"/> ab.</summary>
    private sealed class Konto
    {
        public required Ablage A;
        public Dictionary<string, Werk> Werke = [];
        /// <summary>Wer als Nächstes dran ist, und wie viele Runden schon an die Auswahl gingen, seit zuletzt ein anderer Wert dran war.</summary>
        public int Reihum;
        public double Tempo;
        public long GespeichertTs;
        /// <summary>Setzt der Nutzer. Es wird nichts mehr probiert, Kurse und Ergebnisse bleiben aber frisch.</summary>
        public volatile bool Pausiert;
        public volatile object? Antwort;
        /// <summary>Für den Härtetest: alle Werte, die gewählten zuerst. Legt der Rechenfaden ab, liest der Härtetest-Faden.</summary>
        public volatile Tuple<(string Symbol, string Name)[], Func<double, double>, int>? HaerteAuftrag;
        public ((string Symbol, string Name)[] Werte, Func<double, double> Gebuehr, int Gewaehlt)? HaerteFuer => HaerteAuftrag is { } x ? (x.Item1, x.Item2, x.Item3) : null;
        public volatile object? HaerteBild;
        /// <summary>Zeile im Master-Cockpit; null, wenn die Suche fertig ist</summary>
        public volatile CockpitZeile? Cockpit;
        /// <summary>Nur der Härtetest-Faden</summary>
        public HaerteStand? Haerte;
        public volatile (string Symbol, string Name)[]? Wunsch;
        /// <summary>Diese Aktie soll von vorn anfangen, „*“ = alle. Legt die Seite ab, führt der Rechenfaden aus.</summary>
        public volatile string? Nullen;
        /// <summary>Alles ist fertig, der Nutzer will die gewählten Aktien trotzdem noch einmal durchsuchen lassen.</summary>
        public volatile bool Nochmal;
        public bool Beendet;
    }

    private readonly string _ordner = konfiguration["Boerse:KaufsucheOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "kaufsuche");
    private readonly ConcurrentDictionary<string, Konto> _konten = new();
    private readonly SemaphoreSlim _wecker = new(0, 1);
    /// <summary>Je Profil ein Faden mit eigenem Zufall und eigenem Speicher.</summary>

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string Datei(string nutzer) => Path.Combine(_ordner, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)))[..24].ToLowerInvariant() + ".json");

    public object Stand(string nutzer) => _konten.TryGetValue(nutzer, out var k) && k.Antwort is { } a ? a : new { bereit = false, hinweis = "Die Suche startet gerade." };

    /// <param name="d">„aktien“: die ganze neue Auswahl, je Eintrag symbol und name</param>
    public object Waehlen(string nutzer, JsonObject d)
    {
        static string T(JsonObject x, string f) => x[f] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
        var neu = (d["aktien"] as JsonArray ?? []).OfType<JsonObject>().Select(x => (Symbol: BoersenKurse.SymbolPruefen(T(x, "symbol")), Name: T(x, "name")))
            .DistinctBy(x => x.Symbol).Select(x => (x.Symbol, x.Name.Length > 0 ? x.Name[..Math.Min(80, x.Name.Length)] : x.Symbol)).ToArray();
        if (neu.Length == 0) throw new BoersenFehler("Wähle mindestens eine Aktie");
        if (neu.Length > HoechstensAuswahl) throw new BoersenFehler($"Höchstens {HoechstensAuswahl} Aktien nebeneinander");
        if (!_konten.TryGetValue(nutzer, out var k)) throw new BoersenFehler("Der Server startet gerade, bitte gleich noch einmal");
        k.Wunsch = neu;
        try { _wecker.Release(); } catch (SemaphoreFullException) { /* ist schon geweckt */ }
        return new { ok = true };
    }

    /// <param name="d">„an“: true hält die Suche an, false lässt sie weiterlaufen</param>
    public object Pausieren(string nutzer, JsonObject d)
    {
        if (d["an"] is not JsonValue v || !v.TryGetValue<bool>(out var an)) throw new BoersenFehler("Es fehlt, ob pausiert werden soll");
        if (!_konten.TryGetValue(nutzer, out var k)) throw new BoersenFehler("Der Server startet gerade, bitte gleich noch einmal");
        if (!an && !k.Pausiert) k.Nochmal = true;
        k.Pausiert = an;
        try { _wecker.Release(); } catch (SemaphoreFullException) { /* ist schon geweckt */ }
        return new { ok = true };
    }

    /// <param name="d">„symbol“: diese Aktie, „*“: alle. Verwirft Zähler, Suche und gefundene Pakete; Auswahl, Pause und angelegte Agenten bleiben.</param>
    public object Zuruecksetzen(string nutzer, JsonObject d)
    {
        if (d["symbol"] is not JsonValue v || !v.TryGetValue<string>(out var symbol) || symbol.Length == 0) throw new BoersenFehler("Es fehlt, welche Aktie zurückgesetzt werden soll");
        if (!_konten.TryGetValue(nutzer, out var k)) throw new BoersenFehler("Der Server startet gerade, bitte gleich noch einmal");
        // Zwei verschiedene Wünsche kurz nacheinander: Der erste ist noch nicht ausgeführt und darf nicht verloren gehen.
        if (k.Nullen is { } noch && noch != symbol && symbol != "*") throw new BoersenFehler("Es wird gerade schon etwas zurückgesetzt, bitte gleich noch einmal");
        k.Nullen = symbol;
        try { _wecker.Release(); } catch (SemaphoreFullException) { /* ist schon geweckt */ }
        return new { ok = true };
    }

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        var haerte = Task.CompletedTask;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ende);
            haerte = HaerteSchleifeAsync(ende);
            while (true)
            {
                var gerechnet = false;
                try { gerechnet = await RundeAsync(ende); }
                catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Kaufsatz-Suche: Runde fehlgeschlagen"); }
                // Ohne Pause weiter; nur wenn es nichts zu rechnen gibt, wird gewartet.
                await _wecker.WaitAsync(gerechnet ? TimeSpan.FromMilliseconds(20) : TimeSpan.FromSeconds(Pause), ende);
            }
        }
        catch (OperationCanceledException) { }
        foreach (var k in _konten.Values) Speichern(k);
        await haerte;
    }

    private async Task<bool> RundeAsync(CancellationToken ende)
    {
        var konten = await spiel.SuchKontenAsync();
        foreach (var weg in _konten.Keys.Except(konten.Select(d => d.Nutzer)).ToArray())
        {
            // Konto gelöscht
            _konten.TryRemove(weg, out _);
            BoersenNachrichten.Entfernen(weg);
            try { File.Delete(Datei(weg)); File.Delete(HaerteDatei(weg)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var gerechnet = false;
        foreach (var d in konten)
        {
            ende.ThrowIfCancellationRequested();
            var k = _konten.GetOrAdd(d.Nutzer, _ => Laden(d.Nutzer) is var a ? new Konto { A = a, Pausiert = a.Pausiert } : null!);
            try { gerechnet |= await KontoAsync(k, d, ende); }
            catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Kaufsatz-Suche: ein Konto übersprungen"); }
        }
        return gerechnet;
    }

    private Ablage Laden(string nutzer)
    {
        try
        {
            if (File.Exists(Datei(nutzer)) && JsonSerializer.Deserialize<Ablage>(File.ReadAllBytes(Datei(nutzer))) is { } a && a.Nutzer == nutzer)
            {
                // Der alte Stand bleibt daneben liegen, falls ihn noch jemand braucht.
                if (a.Fassung != Fassung) File.Copy(Datei(nutzer), Datei(nutzer) + $".fassung{a.Fassung}", overwrite: true);
                if (a.Fassung != Fassung) return new Ablage { Nutzer = nutzer, Fassung = Fassung, Gewaehlt = a.Gewaehlt, Auswahl = a.Auswahl, Pausiert = a.Pausiert, Aktien = [.. a.Aktien.Where(x => x.Symbol == a.Gewaehlt).Select(x => Neu(x.Symbol, x.Name))] };
                a.Aktien.RemoveAll(x => x.Profile.Count != SuchProfil.Liste.Length);
                return a;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { logger.LogWarning(ex, "Kaufsatz-Suche: Datei nicht lesbar, es geht von vorn los"); }
        return new Ablage { Nutzer = nutzer, Fassung = Fassung };
    }
    private const int Fassung = 6;
    private static Aktie Neu(string symbol, string name) => new() { Symbol = symbol, Name = name, Profile = [.. SuchProfil.Liste.Select(_ => new ProfilStand())] };

    private void Speichern(Konto k)
    {
        if (k.A.Aktien.Count == 0) return;
        try
        {
            Directory.CreateDirectory(_ordner);
            var datei = Datei(k.A.Nutzer);
            File.WriteAllBytes(datei + ".neu", JsonSerializer.SerializeToUtf8Bytes(k.A));
            File.Move(datei + ".neu", datei, overwrite: true);
            k.GespeichertTs = Jetzt;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Kaufsatz-Suche: Speichern fehlgeschlagen"); }
    }

    // ───────────────────────────── Rechnen ─────────────────────────────

    private static Werk Werken(Konto k, string symbol, string name)
    {
        if (k.Werke.TryGetValue(symbol, out var w)) return w;
        // Was für eine Aktie gefunden wurde, bleibt: Kommt sie wieder dran, geht es dort weiter.
        if (k.A.Aktien.FirstOrDefault(x => x.Symbol == symbol) is not { } a)
            k.A.Aktien.Add(a = Neu(symbol, name.Length > 0 ? name : symbol));
        return k.Werke[symbol] = new Werk { A = a };
    }

    /// <summary>Eine Runde: eine Aktie, alle fünf Profile. false, wenn es nichts zu rechnen gab.</summary>
    private async Task<bool> KontoAsync(Konto k, BoersenSpiel.SuchKonto d, CancellationToken ende)
    {
        if (Interlocked.Exchange(ref k.Wunsch, null) is { } wunsch)
        {
            foreach (var (symbol, name) in wunsch) Werken(k, symbol, name);
            k.A.Auswahl = [.. wunsch.Select(x => x.Symbol)];
            k.GespeichertTs = 0;
        }
        if (Interlocked.Exchange(ref k.Nullen, null) is { } nullen)
        {
            foreach (var x in k.A.Aktien.Where(x => nullen == "*" || x.Symbol == nullen))
            {
                (x.Profile, x.Fertig) = (Neu(x.Symbol, x.Name).Profile, 0);
                if (k.Werke.GetValueOrDefault(x.Symbol) is { Markt: { } da } wx) Auswerten(wx, da, d.Gebuehr);
            }
            k.GespeichertTs = 0;
        }
        if (k.A.Auswahl.Count == 0 && (k.A.Gewaehlt.Length > 0 ? k.A.Gewaehlt : d.Depot.FirstOrDefault().Symbol) is { Length: > 0 } erste) k.A.Auswahl.Add(erste);
        if (k.A.Auswahl.Count == 0) { Melden(k, new { bereit = false, hinweis = "Wähle eine Aktie aus, dann beginnt die Suche." }); return false; }
        var gewaehlt = k.A.Auswahl.Select(x => Werken(k, x, d.Depot.FirstOrDefault(y => y.Symbol == x).Name ?? "")).ToArray();
        var depot = d.Depot.Take(HoechstensDepot).Select(x => Werken(k, x.Symbol, x.Name)).ToArray();
        // Verkauftes und früher Gewähltes ruht: Die Ergebnisse bleiben in der Datei, die Kurse nicht im Speicher.
        foreach (var weg in k.Werke.Values.Where(w => !gewaehlt.Contains(w) && !depot.Contains(w)).ToArray()) k.Werke.Remove(weg.A.Symbol);
        foreach (var weg in k.A.Aktien.Where(x => !k.Werke.ContainsKey(x.Symbol)).OrderByDescending(x => x.Zuletzt).Skip(Math.Max(0, HoechstensAktien - k.Werke.Count)).ToArray()) k.A.Aktien.Remove(weg);

        var alle = gewaehlt.Where(x => !depot.Contains(x)).Concat(depot).ToArray();
        k.HaerteAuftrag = new([.. gewaehlt.Concat(depot).Distinct().Select(x => (x.A.Symbol, x.A.Name))], d.Gebuehr, gewaehlt.Length);
        if (k.A.Pausiert != k.Pausiert) (k.A.Pausiert, k.GespeichertTs) = (k.Pausiert, 0);
        if (k.Nochmal)
        {
            k.Nochmal = false;
            if (alle.All(x => x.Durch)) foreach (var x in gewaehlt) { x.A.Fertig = 0; foreach (var p in x.A.Profile) p.OhneNeu = 0; }
        }
        // Von selbst fertig: Es wird nichts mehr probiert, Kurse und Ergebnisse bleiben frisch, wie bei der Pause.
        var (beendet, zuletzt) = (k.Beendet = alle.All(x => x.Durch), alle.Max(x => x.A.Fertig));
        if (beendet && zuletzt > k.A.Gemeldet)
        {
            (k.A.Gemeldet, k.GespeichertTs) = (zuletzt, 0);
            BoersenNachrichten.Senden(k.A.Nutzer, "Kaufsätze Bruteforce ist fertig", (alle.Length == 1 ? "Die Aktie ist" : $"Alle {alle.Length} Aktien sind") + " durchsucht, es kommt nichts Besseres mehr. Die Suche hat von selbst aufgehört. Mit „Nochmal suchen“ geht es für die ausgewählten Aktien weiter.", "ok", "kaufsuche");
        }
        if (k.A.Pausiert || beendet)
        {
            Melden(k, Antworten(k, gewaehlt, alle));
            foreach (var x in gewaehlt.Concat(depot).Distinct())
            {
                if (k.Wunsch is not null || k.Nullen is not null || k.Nochmal || k.Pausiert != k.A.Pausiert || ende.IsCancellationRequested) break;
                if (await KurseAsync(x, gewaehlt.Contains(x) ? NeueKurse : NeueKurseReihum, d.Gebuehr) && x.Profile is null) { Auswerten(x, x.Markt!, d.Gebuehr); Melden(k, Antworten(k, gewaehlt, alle)); }
            }
            Melden(k, Antworten(k, gewaehlt, alle));
            if (k.GespeichertTs == 0) Speichern(k);
            // Beim Weitermachen zählt die Pause nicht beim Tempo mit.
            foreach (var x in alle) x.Dran = 0;
            return false;
        }

        bool Weiter() => k.Wunsch is null && k.Nullen is null && !k.Pausiert && !ende.IsCancellationRequested;
        // Fertige Aktien werden nicht mehr durchsucht, ihre Kurse und Ergebnisse bleiben trotzdem frisch. Je Runde höchstens eine, damit die Suche nicht wartet.
        if (alle.FirstOrDefault(x => x.A.Fertig > 0 && BoersenKurse.Jetzt() is var t && t >= x.NaechsterVersuch && t - x.KurseTs > (gewaehlt.Contains(x) ? NeueKurse : NeueKurseReihum)) is { } alt
            && await KurseAsync(alt, gewaehlt.Contains(alt) ? NeueKurse : NeueKurseReihum, d.Gebuehr) && alt.Profile is null) { Auswerten(alt, alt.Markt!, d.Gebuehr); }

        // Alle gewählten zugleich, dazu der nächste Wert aus dem Depot
        var offen = gewaehlt.Where(x => x.A.Fertig == 0).ToArray();
        var bereit = await Task.WhenAll(offen.Select(x => KurseAsync(x, NeueKurse, d.Gebuehr)));
        var dran = offen.Where((_, i) => bereit[i]).ToList();
        var andere = depot.Where(w => !gewaehlt.Contains(w)).ToArray();
        for (var n = 0; n < andere.Length && Weiter(); n++)
            if (andere[k.Reihum++ % andere.Length] is { A.Fertig: 0 } x && await KurseAsync(x, NeueKurseReihum, d.Gebuehr)) { dran.Add(x); break; }

        // Solange noch kein Faden läuft: Danach darf keine Aktie mehr in den Stand einer anderen hineinsehen.
        foreach (var x in dran) if (x.Profile is not null) x.Bild ??= EineAktie(x);
        var uhr = System.Diagnostics.Stopwatch.StartNew();
        var vorher = dran.Sum(w => w.A.Profile.Sum(p => p.Versuche));
        await Task.WhenAll(dran.Select(async w =>
        {
            await Task.Yield();
            var (neu, anfang) = (w.Profile is null, w.A.Profile.Max(p => p.Versuche));
            while (uhr.Elapsed.TotalSeconds < RundeSek && Weiter() && w.A.Fertig == 0)
            {
                var anders = await Task.WhenAll(SuchProfil.Liste.Select((p, i) => Task.Factory.StartNew(() =>
                {
                    var etwas = false;
                    // Wer fertig ist, wartet auf die anderen: „Mutig“ sucht länger.
                    for (var n = 0; n < Stueck && !w.A.Profile[i].Fertig(p); n++) etwas |= Probieren(w.A.Profile[i], w.Markt!, p, d.Gebuehr, w.Zufall[i], ref w.Platz[i]);
                    return etwas;
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
                if (neu || anders.Any(x => x)) { Auswerten(w, w.Markt!, d.Gebuehr); neu = false; }
                // Die Fäden der anderen Aktien laufen gerade weiter: Jede stellt ihr Bild selbst her, solange ihre eigenen stehen.
                w.Bild = EineAktie(w);
                lock (k)
                {
                    if (w.A.Profile.Zip(SuchProfil.Liste).All(x => x.First.Fertig(x.Second))) { Beenden(k, w, gewaehlt.Contains(w)); w.Bild = EineAktie(w); }
                    Melden(k, Antworten(k, gewaehlt, alle));
                }
            }
            var jetzt = BoersenKurse.Jetzt();
            if (w.Dran > 0 && w.A.Profile.Max(p => p.Versuche) - anfang is > 0 and var mehr && mehr / Math.Max(1, jetzt - w.Dran) is var tempo) w.JeSekunde = w.JeSekunde > 0 ? 0.7 * w.JeSekunde + 0.3 * tempo : tempo;
            (w.Dran, w.A.Zuletzt) = (jetzt, (long)jetzt);
        }));
        if (dran.Count > 0 && uhr.Elapsed.TotalSeconds > 1) k.Tempo = (dran.Sum(w => w.A.Profile.Sum(p => p.Versuche)) - vorher) / uhr.Elapsed.TotalSeconds;
        Melden(k, Antworten(k, gewaehlt, alle));
        if (Jetzt - k.GespeichertTs > 120) Speichern(k);
        return dran.Count > 0;
    }

    /// <summary>Hier kommt nichts Besseres mehr. Für die gewählten Aktien gibt es eine Nachricht, die Depotwerte im Hintergrund stehen in der Tabelle.</summary>
    private static void Beenden(Konto k, Werk w, bool melden)
    {
        (w.A.Fertig, k.GespeichertTs) = (Jetzt, 0);
        if (!melden) return;
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var probiert = $"{(w.A.Profile.Sum(x => x.Versuche) / 1e6).ToString("0.#", de)} Millionen Satzpaare wurden probiert, zuletzt kam nichts Besseres mehr.";
        var (titel, text) = w.Geprueft switch
        {
            null => ("nichts gefunden", "Kein Kaufsatz hat oft genug gekauft."),
            { } g when g < 0.05 => ("nichts Besseres als Halten gefunden", "Kein Kaufsatz war in ähnlichen Zeiten der 10 Jahre und in den letzten zwei Monaten besser als Halten."),
            { } g => ("Suche fertig", $"Der beste Kaufsatz war in beiden Zeiten mindestens {g.ToString("0.0", de)} % besser als Halten, in ähnlichen Zeiten der 10 Jahre und in den letzten zwei Monaten. Das sagt wenig über später, schau dir den Härtetest an."),
        };
        BoersenNachrichten.Senden(k.A.Nutzer, $"{w.A.Name}: {titel}", $"{text} {probiert}", w.Geprueft >= 0.05 ? "ok" : "", "kaufsuche");
    }

    internal IEnumerable<CockpitZeile> Cockpit() => _konten.Values.Select(k => k.Cockpit).OfType<CockpitZeile>();
    private static CockpitZeile? CockpitVon(Konto k, Werk[] gewaehlt, Werk[] alle)
    {
        if (k.Beendet) return null;
        var (namen, fertig) = (string.Join(", ", gewaehlt.Select(x => x.A.Name)), alle.Count(x => x.Durch));
        return new("🔎", "Kaufsätze Bruteforce", k.A.Nutzer, k.Pausiert ? $"{namen}, angehalten" : $"{namen}, {fertig} von {alle.Length} Aktien fertig, {k.Tempo.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} Versuche je Sekunde", 100.0 * fertig / Math.Max(1, alle.Length), Zustand: k.Pausiert ? "pause" : "laeuft");
    }
    /// <summary>Hat der Nutzer inzwischen etwas anderes gewählt, bleibt dessen Meldung stehen.</summary>
    private static void Melden(Konto k, object antwort) { if (k.Wunsch is null) k.Antwort = antwort; }

    private static object Antworten(Konto k, Werk[] gewaehlt, Werk[] alle)
    {
        k.Cockpit = CockpitVon(k, gewaehlt, alle);
        return AntwortBauen(k, gewaehlt, alle);
    }
    private static object AntwortBauen(Konto k, Werk[] gewaehlt, Werk[] alle) => new
    {
        bereit = true, pausiert = k.Pausiert, beendet = k.Beendet, schluss = Schluss, fertigZahl = alle.Count(x => x.Durch), werteZahl = alle.Length, jetzt = Jetzt, startgeld = Startgeld, tempo = k.Tempo, instanzen = SuchProfil.Liste.Length * Math.Max(1, gewaehlt.Count(x => x.A.Fertig == 0)), jeSuche = JeSuche, jeSeite = SuchProfil.JeSeite, hoechstens = HoechstensAuswahl,
        haerte = k.HaerteBild,
        aktien = gewaehlt.Select(x => x.Bild ?? EineAktie(x)).ToArray(),
        uebersicht = alle.Select(x => x.Kurz ?? new { symbol = x.A.Symbol, name = x.A.Name, hinweis = x.Hinweis, fertig = x.A.Fertig }).ToArray(),
        andere = k.A.Aktien.Where(x => !k.Werke.ContainsKey(x.Symbol)).OrderByDescending(x => x.Zuletzt).Select(x => new { symbol = x.Symbol, name = x.Name }).ToArray(),
    };

    private static object EineAktie(Werk w)
    {
        var a = w.A;
        if (w.Markt is not { } markt || w.Profile is null) return new { bereit = false, symbol = a.Symbol, name = a.Name, hinweis = w.Hinweis.Length > 0 ? w.Hinweis : "Die Kurse werden geholt." };
        return new
        {
            bereit = true, symbol = a.Symbol, name = a.Name, kurseTs = w.KurseTs, versuche = a.Profile.Select(p => p.Versuche).ToArray(), profile = w.Profile, sieger = w.Sieger, varianten = w.Varianten, spuert = a.Profile.Count(p => p.Offen || p.Spuer is not null), gespuert = a.Profile.Sum(p => p.Spuerte), bekannte = w.Bekannte, kurve = w.Kurve,
            lernVon = markt.K[markt.Alle[0].Von].Ts, lernBis = markt.K[markt.Alle[^1].Bis].Ts, feinAb = markt.FeinAb < markt.K.Length ? markt.K[markt.FeinAb].Ts : (double?)null, zeitraeume = markt.Fenster.Length, zeitraeumeAlle = markt.Alle.Length, lage = markt.Lage is { } g ? new { kurs = g.Kurs, schnitt = g.Schnitt, tag = g.Tagesbewegung, ruhiger = g.Ruhiger } : null,
            sucheDauer = w.JeSekunde > 0 ? JeSuche / w.JeSekunde : 0, satzarten = SuchProfil.Arten, fertig = a.Fertig, ohneNeu = a.Profile.Min(p => p.OhneNeu),
            laufend = a.Profile.Select(p => new
            {
                nr = p.Nr, anteil = p.InSuche / (double)JeSuche, fertig = p.Fertig(SuchProfil.Liste[a.Profile.IndexOf(p)]), bester = p.ImLauf?.Note,
                dran = p.Lauf is { Basis: { } b, Reihe: { Count: > 0 } r } l && Math.Clamp(l.Pos - 1, 0, r.Count - 1) is var i
                    && SuchProfil.Ablauf[l.Schritt] is var ab
                    ? new { stelle = ab.Stelle, fein = ab.Fein, nr = i + 1, von = r.Count, statt = SuchMarkt.Text(b, ab.Stelle, r[i]), text = SuchMarkt.Text(r[i], ab.Stelle, b), note = l.Pos > 0 ? l.ZuletztNote : null, basis = l.Note > double.MinValue ? l.Note : (double?)null } : null,
                schritte = p.Lauf?.Schritte.TakeLast(8).Reverse().ToArray() ?? [],
            }).ToArray(),
        };
    }

    /// <summary>Holt die Kurse, wenn sie fehlen oder zu alt sind. false, wenn mit dieser Aktie gerade nicht gerechnet werden kann.</summary>
    private async Task<bool> KurseAsync(Werk w, double alter, Func<double, double> gebuehr)
    {
        var jetzt = BoersenKurse.Jetzt();
        if (w.Markt is not null && jetzt - w.KurseTs <= alter) return true;
        if (jetzt < w.NaechsterVersuch) return w.Markt is not null;
        w.NaechsterVersuch = jetzt + 60;
        SuchMarkt m;
        try { m = await HolenAsync(w.A.Symbol, jetzt); }
        catch (ArgumentException)
        {
            (w.OhneKurse, w.NaechsterVersuch, w.Hinweis) = (w.Markt is null, jetzt + 6 * 3600, $"Für {w.A.Name} gibt es keine Kurse. Wähle eine andere Aktie.");
            return w.Markt is not null;
        }
        catch (Exception ex) when (ex is KursdienstPause or HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            w.Hinweis = "Der Kursdienst antwortet gerade nicht. In einer Minute kommt der nächste Versuch.";
            return w.Markt is not null;
        }
        if (m.Fenster.Length < MindestFenster)
        {
            (w.OhneKurse, w.NaechsterVersuch, w.Hinweis) = (w.Markt is null, jetzt + 6 * 3600, $"Für {w.A.Name} gibt es zu wenige Kurse. Nötig ist gut ein Jahr. Wähle eine andere Aktie.");
            return w.Markt is not null;
        }
        (w.Markt, w.KurseTs, w.Hinweis, w.Profile, w.OhneKurse) = (m, jetzt, "", null, false);
        // Neue Kurse, neue Noten
        for (var i = 0; i < SuchProfil.Liste.Length; i++)
        {
            var (p, st) = (SuchProfil.Liste[i], w.A.Profile[i]);
            double? Neu(SuchPaket x) => p.Passt(x) ? Bewerten(m, p, x, gebuehr, ref w.Platz[0]) : null;
            Kandidat? Frisch(Kandidat? x) => x is not null && Neu(x.Paket) is { } note ? new Kandidat { Paket = x.Paket, Note = note } : null;
            (st.Bester, st.ImLauf, st.Lauf, st.Umkreist) = (Frisch(st.Bester), Frisch(st.ImLauf), null, "");
            st.Spur = st.Bester?.Note;
            // Ein Treffer muss sich auch an den neuen Kursen bewähren
            if (st.Treffer is { } t)
            {
                double fair = 0;
                var zuletzt = p.Passt(t.Paket) && Bewerten(m, p, t.Paket, gebuehr, ref w.Platz[0], out fair, out var imMarkt) is not null ? Zuletzt(m, w.Platz[0]!, imMarkt, gebuehr) : null;
                st.Spuer = null;
                st.Treffer = zuletzt is { } z && Math.Min(z, fair) > 0 ? new Treffer { Paket = t.Paket, Lernen = fair, Zuletzt = z } : null;
            }
            st.SpurWert = st.Treffer?.Wert ?? 0;
        }
        return true;
    }

    internal static async Task<SuchMarkt> HolenAsync(string symbol, double jetzt)
    {
        // Auf die Stunde gerundet, damit derselbe Abruf im Speicher von BoersenKurse wiedergefunden wird
        double bis = Math.Floor(jetzt / 3600) * 3600 + 7200, heute = Math.Floor(jetzt / Tag) * Tag;
        var tage = (await BoersenKurse.VerlaufAsync(symbol, heute - (SuchMarkt.LernTage + SuchMarkt.PruefTage + SuchMarkt.Vorlauf) * Tag, bis, "1d")).Kerzen;
        List<Kerze> stunden = [];
        try { stunden = (await BoersenKurse.VerlaufAsync(symbol, heute - 725 * Tag, bis, "60m")).Kerzen; }
        catch (ArgumentException) { /* Fonds ohne Stundenkurse: dann nur Tageskurse, die Seite sagt es dazu */ }
        return new SuchMarkt(tage, stunden, aehnlich: true);
    }

    /// <summary>Punkte je Zeitraum, nur aus der Lernzeit: Ertrag minus „immer so viel gehalten, wie dieses Paket im Mittel anlegt“. null, wenn es zu selten kauft (in weniger
    /// als der Hälfte der Zeiträume) oder einer der sechs Sätze fast nie gebraucht wird: Der stünde nur zur Zierde da.</summary>
    private static double? Bewerten(SuchMarkt m, SuchProfil p, SuchPaket s, Func<double, double> gebuehr, ref SuchMarkt.Plan? platz) => Bewerten(m, p, s, gebuehr, ref platz, out _, out _);
    /// <param name="fair">Dasselbe als Mittel, auch beim vorsichtigen Profil</param>
    /// <param name="imMarkt">So viel legt es im Mittel an</param>
    private static double? Bewerten(SuchMarkt m, SuchProfil p, SuchPaket s, Func<double, double> gebuehr, ref SuchMarkt.Plan? platz, out double fair, out double imMarkt)
    {
        var plan = platz = m.Planen(s, platz);
        var n = m.Fenster.Length;
        Span<double> ertrag = stackalloc double[n], halten = stackalloc double[n];
        Span<int> genutzt = stackalloc int[2 * SuchMarkt.Plaetze];
        genutzt.Clear();
        double summeE = 0, summeH = 0;
        fair = imMarkt = 0;
        var gekauft = 0;
        for (var i = 0; i < n; i++)
        {
            (ertrag[i], halten[i], var anteil) = m.Spielen(plan, m.Fenster[i], Startgeld, gebuehr, genutzt);
            summeE += ertrag[i]; summeH += halten[i]; imMarkt += anteil;
            if (anteil > 0) gekauft++;
            // Kann es die Hälfte der Zeiträume nicht mehr erreichen, ist der Rest vergeblich.
            else if ((gekauft + n - 1 - i) * 2 < n) return null;
        }
        imMarkt /= n;
        if (gekauft * 2 < n || imMarkt < p.MinImMarkt) return null;
        for (var j = 0; j < SuchProfil.JeSeite; j++) if (genutzt[j] * 20 < n || genutzt[SuchMarkt.Plaetze + j] * 20 < n) return null;
        fair = (summeE - imMarkt * summeH) / n * 100;
        if (!p.Vorsicht) return fair;
        for (var i = 0; i < n; i++) ertrag[i] -= imMarkt * halten[i];
        ertrag.Sort();
        double summe = 0;
        foreach (var w in ertrag[..(n / 4)]) summe += w;
        return summe / (n / 4) * 100;
    }

    /// <summary>Ein neuer Versuch eines Profils. true, wenn es ein neues bestes Paket gibt.</summary>
    private static bool Probieren(ProfilStand st, SuchMarkt m, SuchProfil p, Func<double, double> gebuehr, Random zufall, ref SuchMarkt.Plan? platz)
    {
        if (st.InSuche >= JeSuche) (st.Nr, st.InSuche, st.ImLauf, st.Lauf) = (st.Nr + 1, 0, null, new Lauf { Wuerfeln = Proben });
        if (Spueren(st, p) is { } nah) { Zaehlen(st, m, p, nah, gebuehr, ref platz, out var besser); return besser; }
        // Kommt lange nichts Besseres, wird zum Schluss der Optimalbereich um das beste Paket aller Suchen ganz durchgerechnet. Erst danach ist das Profil fertig.
        // Steht der Durchgang schon beim besten Paket, kommt er von selbst dorthin.
        if (st.OhneNeu >= (long)Schluss * p.Geduld && st.Bester is { } b0 && st.Abgesucht != Schluessel(b0.Paket) && !(st.Lauf is { Basis: not null } l0 && l0.Note == b0.Note))
        {
            st.Lauf = new Lauf { Basis = b0.Paket, Note = b0.Note, OhneErfolg = SuchProfil.Ablauf.Length - 1 };
            ZumOptimalbereich(st, st.Lauf, p);
        }
        // Nach einem Neustart oder mit neuen Kursen geht es am besten Paket weiter.
        var l = st.Lauf ??= st.Bester is { } da ? new Lauf { Basis = da.Paket, Note = da.Note } : new Lauf { Wuerfeln = Proben };
        SuchPaket paket;
        var starten = l.Wuerfeln > 0 || l.Basis is null || l.Note == double.MinValue && l.Reihe is null && l.OhneErfolg == 0;
        // Unter den ersten gewürfelten sind auch die bekannten Handelsregeln.
        if (starten) paket = l.Wuerfeln > 0 || l.Basis is null ? (Proben - l.Wuerfeln is var nr && nr < SuchProfil.Vorlagen.Length ? p.Bekannt(nr, zufall) : null) ?? p.Wuerfeln(zufall) : l.Basis;
        else
        {
            l.Reihe ??= Reihen(l, p);
            while (l.Pos >= l.Reihe.Count)
            {
                (l.Schritt, l.Pos) = ((l.Schritt + 1) % SuchProfil.Ablauf.Length, 0);
                l.Reihe = Reihen(l, p);
            }
            paket = l.Reihe[l.Pos++];
            // Im Optimalbereich kann ein Nachbar sich selbst widersprechen: Der wird übergangen und zählt nicht als Versuch.
            if (l.Reihe is SuchProfil.Umkreis && !p.Passt(paket))
            {
                if (l.Pos >= l.Reihe.Count) StelleFertig(st, l, p, zufall);
                return false;
            }
        }
        st.InSuche++; st.OhneNeu++;
        var ergebnis = l.ZuletztNote = Zaehlen(st, m, p, paket, gebuehr, ref platz, out var neuer);
        if (ergebnis is { } note)
        {
            if (starten) { if (note > l.Note) (l.Basis, l.Note) = (paket, note); }
            else if (note > l.Note && (l.Beste is not { } v || note > v.Note)) l.Beste = new Kandidat { Paket = paket, Note = note };
        }
        if (starten)
        {
            if (l.Wuerfeln > 0) l.Wuerfeln--;
            else if (l.Basis is not null) l.Reihe = Reihen(l, p);
        }
        else if (l.Pos >= l.Reihe!.Count) StelleFertig(st, l, p, zufall);
        return neuer;
    }
    private const int Proben = 300;

    /// <summary>Bewertet ein Paket und merkt es sich, wenn es das beste ist, beim Lernen oder als Treffer.</summary>
    private static double? Zaehlen(ProfilStand st, SuchMarkt m, SuchProfil p, SuchPaket paket, Func<double, double> gebuehr, ref SuchMarkt.Plan? platz, out bool neuer)
    {
        (neuer, var ergebnis) = (false, Bewerten(m, p, paket, gebuehr, ref platz, out var fair, out var imMarkt));
        st.Versuche++;
        if (ergebnis is not { } note) return null;
        if (st.ImLauf is not { } i || note > i.Note) st.ImLauf = new Kandidat { Paket = paket, Note = note };
        if (st.Bester is not { } b || note > b.Note) (st.Bester, st.Seit, neuer) = (new Kandidat { Paket = paket, Note = note }, st.Treffer is null ? Jetzt : st.Seit, true);
        // Auch viele winzige Schritte zusammen zählen: verglichen wird mit der Note der letzten spürbaren Verbesserung.
        if (neuer && (st.Spur is not { } spur || note >= spur + Spuerbar)) (st.Spur, st.OhneNeu) = (note, 0);
        // Jedes Paket einzeln an den letzten zwei Monaten geprüft. Beim Lernen schlechter als der jetzige Treffer kann es ihn nicht ablösen.
        if (fair > (st.Treffer?.Wert ?? 0) && Zuletzt(m, platz!, imMarkt, gebuehr) is { } zuletzt && Math.Min(fair, zuletzt) > (st.Treffer?.Wert ?? 0))
        {
            (st.Treffer, st.Seit, neuer) = (new Treffer { Paket = paket, Lernen = fair, Zuletzt = zuletzt }, Jetzt, true);
            if (st.Treffer.Wert >= st.SpurWert + Spuerbar) (st.SpurWert, st.OhneNeu) = (st.Treffer.Wert, 0);
        }
        return note;
    }
    /// <summary>Die letzten zwei Monate gegen Halten; null, wenn es dort nie gekauft hat: Nichtstun in einem fallenden Markt ist kein Treffer.</summary>
    private static double? Zuletzt(SuchMarkt m, SuchMarkt.Plan plan, double imMarkt, Func<double, double> gebuehr)
    {
        Span<int> egal = stackalloc int[2 * SuchMarkt.Plaetze];
        var (ertrag, halten, angelegt) = m.Spielen(plan, m.Pruefung, Startgeld, gebuehr, egal);
        return angelegt > 0 ? (ertrag - imMarkt * halten) * 100 : null;
    }
    /// <summary>Das nächste Paket rund um den Treffer; null, wenn keiner offen ist oder die gewöhnliche Suche dran ist: Beide bekommen höchstens die Hälfte der Zeit.</summary>
    private static SuchPaket? Spueren(ProfilStand st, SuchProfil p)
    {
        if (st.Spuer is null && !st.Offen || st.Spuerte * 2 > st.Versuche) return null;
        while (true)
        {
            var s = st.Spuer ??= new Spuer { Um = st.Treffer!.Paket, Reihe = p.Weit(st.Treffer.Paket) };
            while (s.Pos < s.Reihe.Count) if (s.Reihe[s.Pos++] is var x && p.Passt(x)) { st.Spuerte++; return x; }
            // Inzwischen etwas Besseres gefunden: um dieses herum von vorn
            if (st.Treffer is null || Schluessel(st.Treffer.Paket) != Schluessel(s.Um)) st.Spuer = null;
            else if (!s.Umkreis) (s.Umkreis, s.Pos, s.Reihe) = (true, 0, new SuchProfil.Umkreis(p, s.Um));
            else (st.Spuer, st.Gespuert) = (null, Schluessel(s.Um));
            if (!st.Offen) return null;
        }
    }

    /// <summary>Alle Abwandlungen einer Stelle sind durch: Die beste bleibt stehen, dann kommt die nächste Stelle, oder ein neuer Durchgang.</summary>
    private static void StelleFertig(ProfilStand st, Lauf l, SuchProfil p, Random zufall)
    {
        if (l.Reihe is SuchProfil.Umkreis) st.Abgesucht = Schluessel(l.Basis!);
        if (l.Beste is { } v)
        {
            var stelle = SuchProfil.Ablauf[l.Schritt].Stelle;
            l.Schritte.Add(new(stelle, SuchMarkt.Text(l.Basis!, stelle, v.Paket), SuchMarkt.Text(v.Paket, stelle, l.Basis!), l.Note > double.MinValue ? l.Note : null, v.Note));
            (l.Basis, l.Note, l.Beste, l.OhneErfolg) = (v.Paket, v.Note, null, 0);
        }
        // Alle anderen Schritte bringen nichts mehr: Um das beste Paket dieser Suche herum wird einmal alles durchgerechnet.
        else if (++l.OhneErfolg >= SuchProfil.Ablauf.Length - 1)
        {
            if (st.Umkreist != Schluessel(l.Basis!) && (st.ImLauf is not { } bester || l.Note >= bester.Note))
            {
                ZumOptimalbereich(st, l, p);
                return;
            }
            // Abwechselnd ganz neu und mit einem Sprung vom besten Paket dieser Suche aus
            var wohin = zufall.Next(4);
            st.Lauf = wohin > 1 && st.ImLauf is { } i ? new Lauf { Basis = p.Springen(i.Paket, zufall) }
                // oder von einer bekannten Handelsregel aus, soweit eine zum Profil passt
                : wohin == 1 && p.Bekannt(zufall.Next(SuchProfil.Vorlagen.Length), zufall) is { } v0 ? new Lauf { Basis = v0 } : new Lauf { Wuerfeln = Proben };
            return;
        }
        (l.Schritt, l.Pos) = ((l.Schritt + 1) % SuchProfil.Ablauf.Length, 0);
        l.Reihe = Reihen(l, p);
    }

    private static string Schluessel(SuchPaket x) => JsonSerializer.Serialize(x);

    private static void ZumOptimalbereich(ProfilStand st, Lauf l, SuchProfil p)
    {
        st.Umkreist = Schluessel(l.Basis!);
        (l.Schritt, l.Pos) = (Array.FindIndex(SuchProfil.Ablauf, x => x.Stelle == SuchProfil.Optimal), 0);
        l.Reihe = new SuchProfil.Umkreis(p, l.Basis!);
    }

    /// <summary>Die Abwandlungen des jetzigen Schritts. Der Optimalbereich kommt nicht reihum dran, sondern erst, wenn alles andere nichts mehr bringt (<see cref="ZumOptimalbereich"/>).</summary>
    private static IReadOnlyList<SuchPaket> Reihen(Lauf l, SuchProfil p) => SuchProfil.Ablauf[l.Schritt].Stelle == SuchProfil.Optimal ? [] : p.Reihe(l.Basis!, l.Schritt);

    private static void Auswerten(Werk w, SuchMarkt m, Func<double, double> gebuehr)
    {
        var (a, letzte, pruefHalten) = (w.A, m.K.Length - 1, (m.K[m.Pruefung.Bis].Close / m.K[m.Pruefung.Von + 1].Open - 1) * 100);
        (w.Sieger, w.Geprueft) = (-1, null);
        double bestes = double.MinValue;
        w.Kurz = null;
        var profile = new object[SuchProfil.Liste.Length];
        for (var i = 0; i < profile.Length; i++)
        {
            var (p, st) = (SuchProfil.Liste[i], a.Profile[i]);
            object? paket = null;
            if (st.Gezeigt is { } b)
            {
                var plan = m.Planen(b);
                var (gelernt, geprueft) = (new int[2 * SuchMarkt.Plaetze], new int[2 * SuchMarkt.Plaetze]);
                double e = 0, h = 0, im = 0;
                foreach (var f in m.Fenster)
                {
                    var (x, y, z) = m.Spielen(plan, f, Startgeld, gebuehr, gelernt);
                    e += x; h += y; im += z;
                }
                var n = m.Fenster.Length;
                (e, h, im) = (e / n * 100, h / n * 100, im / n);
                var buch = new List<SuchMarkt.Handel>();
                var (pe, _, pim) = m.Spielen(plan, m.Pruefung, Startgeld, gebuehr, geprueft, buch);
                pe *= 100;
                // Auch hier der Anteil aus der Lernzeit, sonst wäre der Vergleich wieder schief (siehe oben)
                var (lernFair, fair) = (e - im * h, pe - im * pruefHalten);
                var wert = Math.Min(lernFair, fair);
                var verkaufen = SuchMarkt.Bit(plan.Raus[0], letzte);
                var jetzt = verkaufen ? "verkaufen" : SuchMarkt.Bit(plan.Rein, letzte) ? "kaufen" : "";
                object[] Saetze(SuchBedingung[] l, int ab) => [.. l.Select((x, j) => new { text = SuchMarkt.Text(x), jetzt = m.Trifft(x) is { } t && SuchMarkt.Bit(t, letzte), gelernt = gelernt[ab + j], geprueft = geprueft[ab + j] })];
                paket = new
                {
                    wert, jetzt, roh = b, betrag = SuchMarkt.Betrag(b), kaufAb = b.KaufAb, verkaufAb = b.VerkaufAb, kauf = Saetze(b.Kauf, 0), verkauf = Saetze(b.Verkauf, SuchMarkt.Plaetze),
                    lernen = new { ertrag = e, halten = h, fair = lernFair, imMarkt = im * 100 }, pruefen = new { ertrag = pe, halten = pruefHalten, fair, imMarkt = pim * 100, handel = buch },
                };
                // Verglichen wird mit derselben Zahl, nach der gesucht wird. Ein Kaufsatz, der in beiden Zeiten gut war, geht immer vor.
                if (wert > bestes)
                {
                    (bestes, w.Sieger, w.Geprueft) = (wert, i, wert);
                    w.Kurz = new { symbol = a.Symbol, name = a.Name, halten = pruefHalten, profil = p.Name, gelernt = lernFair, fair, wert, ertrag = pe, kaeufe = buch.Count(x => x.Kauf), verkaeufe = buch.Count(x => !x.Kauf), jetzt };
                }
            }
            profile[i] = new { name = p.Name, info = p.Info, vorsicht = p.Vorsicht, seit = st.Seit, paket };
        }
        w.Profile = profile;
        // Die bekannten Handelsregeln, unverändert an derselben Aktie gerechnet: ein Maßstab, ausgesucht wird danach nicht.
        w.Bekannte = [.. SuchProfil.Vorlagen.Select(v =>
        {
            var (plan, genutzt, buch) = (m.Planen(v.Paket), new int[2 * SuchMarkt.Plaetze], new List<SuchMarkt.Handel>());
            double e = 0, h = 0, im = 0;
            foreach (var f in m.Fenster) { var r = m.Spielen(plan, f, Startgeld, gebuehr, genutzt); e += r.Ertrag; h += r.Halten; im += r.ImMarkt; }
            var n = m.Fenster.Length;
            im /= n;
            var ertrag = m.Spielen(plan, m.Pruefung, Startgeld, gebuehr, genutzt, buch).Ertrag * 100;
            return new
            {
                name = v.Name, info = v.Info, roh = v.Paket, betrag = SuchMarkt.Betrag(v.Paket), kaufAb = v.Paket.KaufAb, verkaufAb = v.Paket.VerkaufAb,
                kauf = v.Paket.Kauf.Select(SuchMarkt.Text).ToArray(), verkauf = v.Paket.Verkauf.Select(SuchMarkt.Text).ToArray(),
                gelernt = (e - im * h) / n * 100, ertrag, fair = ertrag - im * pruefHalten, imMarkt = im * 100, kaeufe = buch.Count(x => x.Kauf),
            };
        })];
        // Derselbe Satz eine Stufe daneben: Bricht das Ergebnis dabei ein, war die genaue Zahl nur Glück.
        w.Varianten = w.Sieger < 0 ? [] : [.. Enumerable.Range(0, 2 * SuchProfil.JeSeite).Select(j =>
        {
            var (paket, genutzt) = (a.Profile[w.Sieger].Gezeigt!, new int[2 * SuchMarkt.Plaetze]);
            var satz = j < SuchProfil.JeSeite ? paket.Kauf[j] : paket.Verkauf[j - SuchProfil.JeSeite];
            return new
            {
                stelle = j,
                zeilen = SuchProfil.Daneben(satz).Prepend(satz).Select(x =>
                {
                    var plan = m.Planen(SuchProfil.Mit(paket, j, x));
                    double e = 0, h = 0, im = 0;
                    foreach (var f in m.Fenster) { var r = m.Spielen(plan, f, Startgeld, gebuehr, genutzt); e += r.Ertrag; h += r.Halten; im += r.ImMarkt; }
                    var n = m.Fenster.Length;
                    im /= n;
                    return new { text = SuchMarkt.Text(x), gelernt = (e - im * h) / n * 100, fair = m.Spielen(plan, m.Pruefung, Startgeld, gebuehr, genutzt).Ertrag * 100 - im * pruefHalten };
                }).ToArray(),
            };
        })];
        w.Kurve = m.K[m.Pruefung.Von..].Select(x => new[] { x.Ts, x.Close }).ToArray();
        w.Bild = null;
    }
}
