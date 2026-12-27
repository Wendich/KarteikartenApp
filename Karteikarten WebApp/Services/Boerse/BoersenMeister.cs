using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Meister gegen Herausforderer: sucht laufend die beste Einstellung des Trainings über viele Aktien hinweg.
///
/// <para>Der Meister ist die beste bisher gefundene Einstellung („Rechenstrang“). Ein Herausforderer ändert daran ein oder zwei
/// Stellschrauben. Beide rechnen dieselbe Aktie mit demselben Seed, verglichen wird der Abstand zum Halten im Prüfteil.</para>
///
/// <para><b>Zwei Runden, damit nicht das Glück gewinnt.</b> Der Vorkampf (20 Aktien) siebt nur aus. Über den Titel entscheidet allein der
/// Endkampf auf anderen Aktien, und dort muss der Vorsprung dreimal so groß sein wie seine Unsicherheit. Wer endlos sucht, prüft
/// Hunderte Herausforderer: Mit der üblichen Grenze von zwei gewänne etwa jede Stunde einer durch Zufall.</para>
///
/// <para>Gerechnet wird im Reiter „Live“ (bis zum Abbrechen, <see cref="ExecuteAsync"/>) oder nebenher im Marathon (<see cref="DuelleAsync"/>).
/// Beide spielen an derselben Arena je Nutzer und Takt weiter. Oberfläche: wwwroot/boerse/spiel/live.js.</para>
/// </summary>
public sealed class BoersenMeister(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenMeister> logger) : BackgroundService
{
    // ───────────────────────────── Der Rechenstrang ─────────────────────────────

    /// <summary>Die Stellschrauben und ihre Werte; der erste ist der Ausgangspunkt (so rechnet der Marathon).
    /// Der Grundstock fehlt mit Absicht: Er zieht jedes Ergebnis zum Halten hin und gewänne, ohne etwas zu können.</summary>
    private static readonly (string Id, string Name, (string Wert, string Text)[] Werte)[] Schrauben =
    [
        ("art", "Training", [("kauf", "Kauftraining"), ("tief", "Tiefentraining")]),
        ("suche", "Suche", [("automatik", "Automatik"), ("auto", "alle Charaktere"), ("vorsichtig", "vorsichtig"), ("ausgewogen", "ausgewogen"), ("mutig", "mutig")]),
        ("raster", "Raster", [("1", "normal (1)"), ("0.35", "sehr fein (0,35)"), ("0.6", "fein (0,6)"), ("1.5", "grob (1,5)"), ("2", "sehr grob (2)")]),
        ("stufen", "Stufen", [("0", "werden gesucht"), ("1", "1 Stufe"), ("2", "2 Stufen"), ("4", "4 Stufen"), ("8", "8 Stufen")]),
        ("betrag", "Kaufbetrag", [("auto", "wird gesucht"), ("0", "immer gleich")]),
        ("quote", "Handel", [("5", "bis 5 je 100 Takte"), ("2", "bis 2 je 100 Takte"), ("10", "bis 10 je 100 Takte"), ("20", "bis 20 je 100 Takte"), ("0", "ohne Grenze")]),
        ("runden", "Nachschärfen", [("40", "40 Runden"), ("10", "10 Runden"), ("120", "120 Runden"), ("300", "300 Runden")]),
    ];

    public static Dictionary<string, string> Ausgang => Schrauben.ToDictionary(x => x.Id, x => x.Werte[0].Wert);
    private static string Kennung(Dictionary<string, string> s) => string.Join('|', Schrauben.Select(x => s.GetValueOrDefault(x.Id, x.Werte[0].Wert)));

    /// <summary>Der Strang als Anfrage an das Training.</summary>
    internal static (JsonObject D, bool Tief, bool Automatik) Anfrage(JsonObject strang, string symbol, string takt, double jahre, int seed)
    {
        string W(string id) => (string?)strang[id] ?? Ausgang[id];
        double Z(string id) => double.Parse(W(id), System.Globalization.CultureInfo.InvariantCulture);
        var stufen = Z("stufen");
        var d = new JsonObject
        {
            ["symbol"] = symbol, ["takt"] = takt, ["takte"] = false, ["jahre"] = jahre, ["start"] = 10000.0, ["einsatz"] = 10000.0,
            ["stufen"] = stufen > 0 ? stufen : 4.0, ["stufenZahlFest"] = stufen > 0, ["rasterWeite"] = Z("raster"), ["verkaufSuchen"] = true,
            ["quoteVon"] = 0.0, ["quoteBis"] = Z("quote"), ["runden"] = Z("runden"), ["grundstock"] = 0.0,
            ["seed"] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        d["kursStufen"] = W("betrag") == "auto" ? "auto" : 0.0;
        var automatik = W("suche") == "automatik";
        if (!automatik) (d["charakter"], d["verlust"], d["verkaufAnteil"], d["pause"], d["kauffreude"]) = (W("suche"), 15.0, 100.0, -1.0, 0.0);
        return (d, W("art") == "tief", automatik);
    }

    // ───────────────────────────── Die Arena ─────────────────────────────

    /// <summary>Was über einen Wert bekannt ist: geschätzter Vorsprung gegenüber dem Meister und wie sicher (Kehrwert der Varianz).</summary>
    public sealed class Schaetzung { public double Mittel { get; set; } public double Sicher { get; set; } = 1 / 4.0; public int Duelle { get; set; } }
    public sealed record Paar(long Ts, string Symbol, string Name, double Meister, double Gegner, double Halten);
    public sealed record Duell(long Ts, int Nr, Dictionary<string, string> Gegner, Dictionary<string, string> Meister, bool Endkampf, int Paare, double Vorsprung, double Fehler, bool Sieg);

    /// <summary>Ein Meister mit seinem laufenden Duell, je Nutzer und Takt.</summary>
    public sealed class Arena
    {
        public string Takt { get; set; } = "";
        public Dictionary<string, string> Meister { get; set; } = Ausgang;
        public long Seit { get; set; }
        public int Titel { get; set; }
        /// <summary>Ergebnisse des Meisters seit dem Titelgewinn, also ohne die, mit denen er ausgesucht wurde.</summary>
        public int MeisterZahl { get; set; }
        public double MeisterSumme { get; set; }
        public double MeisterQuadrat { get; set; }
        public int MeisterBesser { get; set; }
        public Dictionary<string, string>? Gegner { get; set; }
        public int Nr { get; set; }
        public bool Endkampf { get; set; }
        public List<Paar> Paare { get; set; } = [];
        public HashSet<string> Gesehen { get; set; } = [];
        public Dictionary<string, Schaetzung> Wissen { get; set; } = [];
        public List<Duell> Verlauf { get; set; } = [];
        public List<Paar> Letzte { get; set; } = [];
        public int Gesamt { get; set; }
    }

    public const int Vorkampf = 20;
    /// <summary>Zwischenstände des Endkampfs. Dort wird entschieden, dazwischen nicht: Wer nach jeder Aktie nachsieht, findet leichter Zufallssieger.</summary>
    private static readonly int[] EndkampfStaende = [60, 100, 150];
    public const double Grenze = 3;

    public static (double Mittel, double Fehler) Messen(IReadOnlyCollection<double> x)
    {
        if (x.Count < 2) return (x.Count == 0 ? 0 : x.First(), 0);
        var m = x.Average();
        return (m, Math.Sqrt(x.Sum(y => (y - m) * (y - m)) / (x.Count - 1) / x.Count));
    }
    /// <summary>Gekappt, damit nicht eine einzelne Aktie mit +400 % das Duell entscheidet.</summary>
    private static double Kappen(double x) => Math.Clamp(x, -50, 50);

    /// <summary>
    /// Der nächste Herausforderer (Thompson-Auswahl): Aus dem Wissen über jeden Wert wird gewürfelt, der beste Wurf tritt an.
    /// Unbekanntes streut weit und kommt deshalb auch dran, Bewährtes öfter, klar Schlechtes kaum noch.
    /// </summary>
    public static Dictionary<string, string> Vorschlagen(Arena a, Random wuerfel)
    {
        double Normal() => Math.Sqrt(-2 * Math.Log(1 - wuerfel.NextDouble())) * Math.Cos(2 * Math.PI * wuerfel.NextDouble());
        // Ab und zu fordert die Ausgangseinstellung zurück: So fliegt ein Meister auf, der seinen Titel doch dem Glück verdankt.
        if (Kennung(a.Meister) != Kennung(Ausgang) && wuerfel.NextDouble() < 0.1) return Ausgang;
        var zuletzt = a.Verlauf.TakeLast(15).Where(x => !x.Sieg).Select(x => Kennung(x.Gegner)).ToHashSet();
        Dictionary<string, string> neu = new(a.Meister);
        for (var versuch = 0; versuch < 40; versuch++)
        {
            var wuerfe = Schrauben.Select(s => s.Werte.Where(w => w.Wert != a.Meister[s.Id]).Select(w =>
            {
                var k = a.Wissen.GetValueOrDefault($"{s.Id}={w.Wert}") ?? new Schaetzung();
                return (s.Id, w.Wert, Wurf: k.Mittel + Normal() / Math.Sqrt(k.Sicher));
            }).MaxBy(x => x.Wurf)).OrderByDescending(x => x.Wurf).ToArray();
            neu = new(a.Meister) { [wuerfe[0].Id] = wuerfe[0].Wert };
            if (wuerfe[1].Wurf > 0 && wuerfel.NextDouble() < 0.35) neu[wuerfe[1].Id] = wuerfe[1].Wert;
            if (!zuletzt.Contains(Kennung(neu))) break;
        }
        return neu;
    }

    /// <summary>Trägt ein Paar ein. true = das Duell ist entschieden, ein neues beginnt.</summary>
    public static bool Eintragen(Arena a, Paar p, long jetzt, Random wuerfel)
    {
        a.Gesamt++;
        a.Letzte.Add(p);
        if (a.Letzte.Count > 30) a.Letzte.RemoveAt(0);
        var abstand = Kappen(p.Meister - p.Halten);
        a.MeisterZahl++; a.MeisterSumme += abstand; a.MeisterQuadrat += abstand * abstand;
        if (p.Meister > p.Halten) a.MeisterBesser++;
        a.Paare.Add(p);
        var n = a.Paare.Count;
        if (a.Endkampf ? !EndkampfStaende.Contains(n) : n < Vorkampf) return false;
        var (vorsprung, fehler) = Messen([.. a.Paare.Select(x => Kappen(x.Gegner - x.Halten) - Kappen(x.Meister - x.Halten))]);
        if (!a.Endkampf && vorsprung > 0)
        {
            // Der Vorkampf hat ausgesucht, seine Zahlen sind damit geschönt. Der Endkampf beginnt bei null, auf anderen Aktien.
            a.Endkampf = true;
            a.Paare.Clear();
            return false;
        }
        var sieg = a.Endkampf && vorsprung > 0 && vorsprung >= Grenze * fehler;
        if (a.Endkampf && !sieg && n < EndkampfStaende[^1] && vorsprung > fehler) return false;

        var geaendert = Schrauben.Where(s => a.Gegner![s.Id] != a.Meister[s.Id]).Select(s => s.Id).ToArray();
        foreach (var id in geaendert)
        {
            var schluessel = $"{id}={a.Gegner![id]}";
            if (!a.Wissen.TryGetValue(schluessel, out var k)) a.Wissen[schluessel] = k = new();
            var neu = 1 / Math.Max(0.25, fehler * fehler) / geaendert.Length;
            (k.Mittel, k.Sicher, k.Duelle) = ((k.Mittel * k.Sicher + vorsprung / geaendert.Length * neu) / (k.Sicher + neu), k.Sicher + neu, k.Duelle + 1);
        }
        a.Verlauf.Add(new(jetzt, a.Nr, a.Gegner!, a.Meister, a.Endkampf, n, vorsprung, fehler, sieg));
        if (a.Verlauf.Count > 200) a.Verlauf.RemoveAt(0);
        if (sieg)
        {
            // Das Wissen zählt gegenüber dem Meister. Mit dem neuen verschiebt es sich, und es wird unsicherer.
            foreach (var id in geaendert)
            {
                foreach (var (w, k) in a.Wissen) if (w.StartsWith(id + "=")) k.Mittel -= vorsprung / geaendert.Length;
                a.Wissen.Remove($"{id}={a.Gegner![id]}");
                a.Wissen[$"{id}={a.Meister[id]}"] = new() { Mittel = -vorsprung / geaendert.Length, Sicher = 1 / Math.Max(0.25, fehler * fehler) };
            }
            foreach (var k in a.Wissen.Values) k.Sicher = Math.Max(1 / 4.0, k.Sicher / 2);
            (a.Meister, a.Seit, a.MeisterZahl, a.MeisterSumme, a.MeisterQuadrat, a.MeisterBesser) = (a.Gegner!, jetzt, 0, 0, 0, 0);
            a.Titel++;
        }
        NeuesDuell(a, wuerfel);
        return true;
    }

    private static void NeuesDuell(Arena a, Random wuerfel)
    {
        (a.Gegner, a.Endkampf, a.Nr) = (Vorschlagen(a, wuerfel), false, a.Nr + 1);
        a.Paare.Clear();
        a.Gesehen.Clear();
    }

    // ───────────────────────────── Zustand ─────────────────────────────

    private sealed class Lauf
    {
        public string Nutzer { get; set; } = "";
        public bool Aktiv { get; set; }
        public long Beginn { get; set; }
        public string Liste { get; set; } = "alle";
        public string ListenName { get; set; } = "";
        public string Takt { get; set; } = "wechsel";
        public int Instanzen { get; set; } = 20;
    }
    private sealed class Ablage { public Lauf? Lauf { get; set; } public Dictionary<string, Arena> Arenen { get; set; } = []; }
    private sealed record Laufend(string Nutzer, string Symbol, string Name, string Takt, long Seit, bool Endkampf);

    private readonly string _ordner = konfiguration["Boerse:MarathonOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "marathon");
    private string Datei => Path.Combine(_ordner, "meister.json");
    private readonly Lock _schloss = new();
    private readonly SemaphoreSlim _start = new(0, 1);
    private readonly ConcurrentDictionary<string, Laufend> _laufend = new();
    private readonly Dictionary<string, CancellationTokenSource> _duelle = [];
    /// <summary>Aktie, Takt und Endtag, deren Kurse schon da sind: Damit geht es weiter, solange der Kursdienst bremst.</summary>
    private readonly ConcurrentDictionary<(string Symbol, string Takt, int Zurueck), string> _da = new();
    private Ablage? _ablage;
    private CancellationTokenSource? _stopp;
    private DateTimeOffset _warteBis;

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Beim ersten Zugriff von der Platte. Nur unter _schloss.</summary>
    private Ablage Alles
    {
        get
        {
            if (_ablage is not null) return _ablage;
            try { if (File.Exists(Datei)) _ablage = JsonSerializer.Deserialize<Ablage>(File.ReadAllText(Datei)); }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                logger.LogWarning(ex, "Meister: gespeicherter Stand unlesbar");
                try { File.Copy(Datei, Datei + ".kaputt", overwrite: true); } catch (IOException) { /* dann ohne Kopie */ }
            }
            return _ablage ??= new();
        }
    }

    private void Sichern()
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            File.WriteAllText(Datei + ".neu", JsonSerializer.Serialize(Alles));
            File.Move(Datei + ".neu", Datei, overwrite: true);
        }
        catch (IOException ex) { logger.LogWarning(ex, "Meister: Stand nicht gespeichert"); }
    }

    private Arena ArenaHolen(string nutzer, string takt)
    {
        var id = $"{nutzer}|{takt}";
        if (!Alles.Arenen.TryGetValue(id, out var a)) Alles.Arenen[id] = a = new() { Takt = takt, Seit = Jetzt };
        if (a.Gegner is null) NeuesDuell(a, Random.Shared);
        return a;
    }

    // ───────────────────────────── Für die Seite ─────────────────────────────

    public object Starten(string nutzer, JsonObject d)
    {
        string T(string f, string sonst) => d[f] is JsonValue w && w.TryGetValue<string>(out var x) ? x : sonst;
        var (liste, takt) = (T("liste", "alle"), T("takt", "wechsel"));
        var instanzen = d["instanzen"] is JsonValue i && i.TryGetValue<double>(out var z) && double.IsFinite(z) ? (int)Math.Clamp(z, 1, 20) : 20;
        var (name, werte) = spiel.IndexLesen(liste);
        // Vorkampf und Endkampf brauchen verschiedene Aktien, sonst prüft sich der Sieger an sich selbst.
        if (werte.Count < Vorkampf + EndkampfStaende[0]) throw new BoersenFehler($"Für den Live-Modus braucht die Liste mindestens {Vorkampf + EndkampfStaende[0]} Aktien");
        if (BoersenMarathon.Arten(takt, 0).Length == 0) throw new BoersenFehler("Diesen Takt gibt es im Live-Modus nicht");
        lock (_schloss)
        {
            if (Alles.Lauf is { Aktiv: true } l) throw new BoersenFehler(l.Nutzer == nutzer ? "Der Live-Modus läuft schon" : "Gerade läuft der Live-Modus eines anderen Spielers");
            Alles.Lauf = new() { Nutzer = nutzer, Aktiv = true, Beginn = Jetzt, Liste = liste, ListenName = name, Takt = takt, Instanzen = instanzen };
            Sichern();
        }
        Wecken();
        return new { ok = true };
    }

    public object Stoppen(string nutzer)
    {
        lock (_schloss)
        {
            if (Alles.Lauf is not { Aktiv: true } l || l.Nutzer != nutzer) return new { ok = true };
            l.Aktiv = false;
            Sichern();
            _stopp?.Cancel();
        }
        return new { ok = true };
    }

    /// <summary>Vergisst Meister und Wissen und beginnt wieder bei der Ausgangseinstellung.</summary>
    public object Leeren(string nutzer)
    {
        lock (_schloss)
        {
            if (Alles.Lauf is { Aktiv: true } l && l.Nutzer == nutzer || _laufend.Values.Any(x => x.Nutzer == nutzer))
                throw new BoersenFehler("Es wird noch gerechnet. Brich den Live-Modus und den Marathon erst ab.");
            foreach (var k in Alles.Arenen.Keys.Where(x => x.StartsWith(nutzer + "|")).ToArray()) Alles.Arenen.Remove(k);
            Sichern();
        }
        return new { ok = true };
    }

    private static object[] Zeigen(Dictionary<string, string> s, Dictionary<string, string>? gegen) => [.. Schrauben.Select(x => new
    {
        id = x.Id, name = x.Name, wert = x.Werte.FirstOrDefault(w => w.Wert == s.GetValueOrDefault(x.Id)).Text ?? s.GetValueOrDefault(x.Id),
        neu = gegen is not null && gegen.GetValueOrDefault(x.Id) != s.GetValueOrDefault(x.Id),
        vorher = gegen is null ? null : x.Werte.FirstOrDefault(w => w.Wert == gegen.GetValueOrDefault(x.Id)).Text,
    })];

    public object Stand(string nutzer)
    {
        lock (_schloss)
        {
            var lauf = Alles.Lauf;
            var meiner = lauf?.Nutzer == nutzer ? lauf : null;
            return new
            {
                jetzt = Jetzt, fremd = lauf is { Aktiv: true } && meiner is null,
                lauf = meiner is null ? null : new { meiner.Aktiv, meiner.Beginn, meiner.Liste, meiner.ListenName, meiner.Takt, meiner.Instanzen },
                warten = Math.Max(0, (_warteBis - DateTimeOffset.UtcNow).TotalSeconds),
                vorkampf = Vorkampf, grenze = Grenze,
                arenen = Alles.Arenen.Where(x => x.Key == $"{nutzer}|{x.Value.Takt}").Select(x => x.Value).OrderBy(x => x.Takt, StringComparer.Ordinal).Select(a =>
                {
                    var (vorsprung, fehler) = Messen([.. a.Paare.Select(x => Kappen(x.Gegner - x.Halten) - Kappen(x.Meister - x.Halten))]);
                    var mittel = a.MeisterZahl > 0 ? a.MeisterSumme / a.MeisterZahl : 0;
                    return new
                    {
                        takt = a.Takt, taktName = BoersenTakt.Lesen(a.Takt).Name, a.Seit, a.Titel, a.Gesamt,
                        meister = Zeigen(a.Meister, Ausgang),
                        abstand = new
                        {
                            zahl = a.MeisterZahl, mittel, besser = a.MeisterZahl > 0 ? 100.0 * a.MeisterBesser / a.MeisterZahl : 0,
                            fehler = a.MeisterZahl > 1 ? Math.Sqrt(Math.Max(0, a.MeisterQuadrat / a.MeisterZahl - mittel * mittel) / (a.MeisterZahl - 1)) : 0,
                        },
                        duell = a.Gegner is null ? null : new
                        {
                            a.Nr, a.Endkampf, paare = a.Paare.Count, ziel = a.Endkampf ? EndkampfStaende.First(x => x > a.Paare.Count || x == EndkampfStaende[^1]) : Vorkampf,
                            vorsprung, fehler, gegner = Zeigen(a.Gegner, a.Meister),
                        },
                        laufend = _laufend.Values.Where(x => x.Nutzer == nutzer && x.Takt == a.Takt).OrderBy(x => x.Seit).ToArray(),
                        letzte = a.Letzte.AsEnumerable().Reverse().Take(12).ToArray(),
                        verlauf = a.Verlauf.AsEnumerable().Reverse().Take(40).Select(x => new { x.Ts, x.Nr, x.Endkampf, x.Paare, x.Vorsprung, x.Fehler, x.Sieg, gegner = Zeigen(x.Gegner, x.Meister) }).ToArray(),
                        siege = a.Verlauf.Count(x => x.Sieg), duelle = a.Verlauf.Count,
                    };
                }).ToArray(),
            };
        }
    }

    // ───────────────────────────── Die Arbeit ─────────────────────────────

    private void Wecken() { if (_start.CurrentCount == 0) try { _start.Release(); } catch (SemaphoreFullException) { /* schon geweckt */ } }

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        bool weiter;
        lock (_schloss) weiter = Alles.Lauf is { Aktiv: true };
        try
        {
            // Nach einem Neustart erst die Seite hochkommen lassen, dann weiterrechnen.
            if (weiter) { await Task.Delay(9000, ende); Wecken(); }
            while (!ende.IsCancellationRequested)
            {
                await _start.WaitAsync(ende);
                using var stopp = CancellationTokenSource.CreateLinkedTokenSource(ende);
                Lauf lauf;
                lock (_schloss)
                {
                    if (Alles.Lauf is not { Aktiv: true } l) continue;
                    (lauf, _stopp) = (l, stopp);
                }
                try
                {
                    // Von hinten, also zuerst CPU 2: Bei halber Kraft bleibt die CPU der Website frei.
                    await Task.WhenAll(Enumerable.Range(0, lauf.Instanzen).Select(async n =>
                    {
                        await Task.Delay(n * 700, stopp.Token);
                        await DuelleAsync(lauf.Nutzer, lauf.Liste, lauf.Takt, BoersenTief.MarathonPlaetze.Length - 1 - n, long.MaxValue, stopp.Token);
                    }));
                }
                catch (OperationCanceledException) { /* abgebrochen oder Neustart */ }
                catch (Exception ex) { logger.LogError(ex, "Live-Modus abgebrochen"); lock (_schloss) { lauf.Aktiv = false; Sichern(); } }
                lock (_schloss) _stopp = null;
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Eine Spur: rechnet ein Paar nach dem anderen, bis <paramref name="bis"/> oder bis zum Abbruch. Auch der Marathon ruft das auf.</summary>
    public async Task DuelleAsync(string nutzer, string liste, string takte, int platz, long bis, CancellationToken ende)
    {
        var (_, werte) = spiel.IndexLesen(liste);
        var arten = BoersenMarathon.Arten(takte, 0);
        var spur = Guid.NewGuid().ToString("N");
        for (var i = Random.Shared.Next(arten.Length); Jetzt < bis; i++)
        {
            ende.ThrowIfCancellationRequested();
            var (takt, jahre) = arten[i % arten.Length];
            var bremst = _warteBis > DateTimeOffset.UtcNow;
            string symbol, name; int zurueck, nr; Dictionary<string, string> meister, gegner; CancellationToken duell;
            lock (_schloss)
            {
                var a = ArenaHolen(nutzer, takt);
                // Tageskurse reichen weit zurück: Verschiedene Endtage, sonst gewinnt nur, was zur Börse der letzten Monate passt.
                zurueck = takt.EndsWith('h') ? 0 : Random.Shared.Next(4);
                (symbol, name) = ("", "");
                if (bremst)
                {
                    var da = _da.Where(x => x.Key.Takt == takt && !a.Gesehen.Contains(x.Key.Symbol) && werte.Any(w => w.Symbol == x.Key.Symbol)).ToArray();
                    if (da.Length > 0) { var x = da[Random.Shared.Next(da.Length)]; (symbol, name, zurueck) = (x.Key.Symbol, x.Value, x.Key.Zurueck); }
                }
                else
                {
                    var frei = werte.Where(x => !a.Gesehen.Contains(x.Symbol)).ToArray();
                    if (frei.Length == 0) { a.Gesehen.Clear(); frei = [.. werte]; }
                    (symbol, name) = frei[Random.Shared.Next(frei.Length)];
                }
                if (symbol.Length > 0) a.Gesehen.Add(symbol);
                (nr, meister, gegner) = (a.Nr, a.Meister, a.Gegner!);
                var id = $"{nutzer}|{takt}";
                if (!_duelle.TryGetValue(id, out var quelle)) _duelle[id] = quelle = new();
                duell = quelle.Token;
                if (symbol.Length > 0) _laufend[spur] = new(nutzer, symbol, name, takt, Jetzt, a.Endkampf);
            }
            if (symbol.Length == 0) { await Task.Delay(1000, ende); continue; }
            // Ist das Duell vorher entschieden, wird der Rest abgebrochen statt umsonst fertig gerechnet.
            using var beides = CancellationTokenSource.CreateLinkedTokenSource(ende, duell);
            try
            {
                static JsonObject Obj(Dictionary<string, string> s) => new(s.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value)));
                var d = new JsonObject
                {
                    ["symbol"] = symbol, ["takt"] = takt, ["jahre"] = jahre, ["seed"] = Random.Shared.Next(1, 900_000), ["zurueck"] = zurueck,
                    ["meister"] = Obj(meister), ["gegner"] = Obj(gegner),
                };
                var r = await BoersenTief.ImProgramm(await spiel.EinstellungenAsync(nutzer), d, Path.Combine(_ordner, "kurse"), true, platz, "duell|" + spur, beides.Token, "duell");
                _da[(symbol, takt, zurueck)] = name;
                var p = new Paar(Jetzt, symbol, name, (double)r["meister"]!, (double)r["gegner"]!, (double)r["halten"]!);
                lock (_schloss)
                {
                    var a = ArenaHolen(nutzer, takt);
                    if (a.Nr != nr) continue;
                    if (Eintragen(a, p, Jetzt, Random.Shared))
                    {
                        var id = $"{nutzer}|{takt}";
                        var alt = _duelle[id];
                        _duelle[id] = new();
                        // Nicht unter dem Schloss abbrechen: Die anderen Spuren laufen sonst sofort in es hinein.
                        _ = Task.Run(alt.Cancel, CancellationToken.None);
                    }
                    Sichern();
                }
            }
            catch (OperationCanceledException) when (!ende.IsCancellationRequested) { /* Duell entschieden: weiter mit dem nächsten */ }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Eine Aktie ohne genug Kurse zählt für beide nicht. Der Bremse des Kursdienstes weichen alle Spuren kurz aus.
                if (ex.Message.Contains("Kursdienst bremst")) _warteBis = DateTimeOffset.UtcNow.AddSeconds(60);
                else if (ex is not BoersenFehler) logger.LogWarning(ex, "Meister: {Symbol} fehlgeschlagen", symbol);
                await Task.Delay(500, ende);
            }
            finally { _laufend.TryRemove(spur, out _); }
        }
    }
}
