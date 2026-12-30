using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Massentest: eine Aktie, mehrere oder ein ganzer Index. Jede bekommt zuerst ein Kauf- und ein Tiefentraining, danach Durchlauf für Durchlauf
/// neue Versuche rund um ihre bisher beste Einstellung (wie im Marathon). Nach jedem Durchlauf wird die beste Einstellung einmal auf den letzten
/// Tagen geprüft, deren Zahl der Nutzer wählt.
///
/// <para><b>Die Prüfung ist ehrlich, weil sie andere Kurse nimmt:</b> Trainings und Versuche enden so viele Tage früher, wie die Prüfung lang ist.
/// Die Prüftage sieht also keine Auswahl. Ohne diese Trennung stünde oben in der Liste nur, wer am meisten Glück hatte.</para>
///
/// <para><b>Reihenfolge:</b> Durchlauf 0 (Kauf und Tief) für alle, je Aktie sofort die Prüfung, dann die KI, erst danach Durchlauf 1 und so weiter.
/// So steht früh für jede Aktie ein Ergebnis da. Wartet eine Instanz auf die letzten Rechnungen, fängt sie schon mit dem Nächsten an.</para>
///
/// <para><b>Die KI</b> (BoersenKi: Wissen und Bremse) rechnet nach jedem zweiten Durchlauf und nach dem letzten mit: dieselbe beste Einstellung, dazu die
/// Schätzungen der Aktien- oder Krypto-KI. Sie hat ihre eigene Wertung und löst die normale nie ab, denn ein Fonds kennt die Schätzungen nicht.</para>
///
/// <para>Läuft auf dem Server, die Seite darf zu sein, und nach einem Neustart geht es weiter. Je Lauf eine Datei. Oberfläche: massentest.js.</para>
/// </summary>
public sealed class BoersenMassentest(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenMassentest> logger) : BackgroundService
{
    /// <summary>Womit eine Aktie gerechnet wird. Dieselben Angaben ergeben immer dasselbe Ergebnis.</summary>
    public sealed class Versuch
    {
        public bool Tief { get; set; }
        public double Weite { get; set; } = 1;
        public int Seed { get; set; }
        public double Quote { get; set; } = 5;
        public double Grundstock { get; set; } = 50;
        public int Pannen { get; set; }
        /// <summary>Kombination der KI-Schalter wie „1-klein“ (Wissen, Bremse) oder null.</summary>
        public string? Ki { get; set; }
        [JsonIgnore] public bool Laeuft { get; set; }
    }
    public sealed record Ergebnis(Versuch V, double Pruef, double Halten, int Handel)
    {
        [JsonIgnore] public double Diff => Pruef - Halten;
        /// <summary>Abstand zum Halten in den einzelnen Zeiträumen; bei einer Prüfung der neueste zuerst, sonst Sechstel des Prüfteils der Zeit nach.</summary>
        public double[]? Einzeln { get; init; }
        /// <summary>Abstand zu „genauso viel Geld im Markt, aber einfach gehalten“: Nur das ist Können, der Rest ist ein kleinerer Einsatz.</summary>
        public double? Fair { get; init; }
        /// <summary>Welcher Teil des Geldes im Mittel im Markt war, 0 bis 1.</summary>
        public double? ImMarkt { get; init; }
        /// <summary>Dieselbe Einstellung zusätzlich im 4-Stunden-Takt über die letzten vier Monate. „Einzeln“ sind die vier Monate, der neueste zuerst; bis zum 28.12.2026 fehlt es. Zählt nicht in den Durchschnitt.</summary>
        public Ergebnis? Vier { get; init; }
        /// <summary>Die letzten zwei Monate. Sie zählen weder beim Verbessern noch in der Differenz, nach der sortiert wird.</summary>
        public BoersenZweitpruefung? Zwei { get; init; }
    }
    private const int VierTage = 122, VierTeile = 4;
    private const string VierTakt = "4h";
    /// <summary>Eine laufende Prüfung: dieselbe Einstellung in mehreren aufeinanderfolgenden Zeiträumen, jeder eine eigene Rechnung (0 = der neueste).</summary>
    public sealed class Pruefplan
    {
        public Versuch V { get; set; } = new();
        public List<int> Offen { get; set; } = [];
        public Dictionary<int, Ergebnis> Fertig { get; set; } = [];
        public int Pannen { get; set; }
        [JsonIgnore] public HashSet<int> Laeuft { get; } = [];
        [JsonIgnore] public bool Frei => Offen.Any(x => !Laeuft.Contains(x));
    }
    /// <summary>Was die KI bei einer Aktie macht, neben der normalen Wertung.</summary>
    public sealed class KiTeil
    {
        public int Runde { get; set; }
        public int Naechste { get; set; }
        /// <summary>War beim letzten Mal noch beschäftigt und holt die Runde nach.</summary>
        public bool Nachholen { get; set; }
        public List<Versuch> Offen { get; set; } = [];
        public Ergebnis? Beste { get; set; }
        public Ergebnis? Pruefung { get; set; }
        public Pruefplan? Plan { get; set; }
        /// <summary>Kennt die KI die Aktie nicht, rechnet sie hier nicht mit.</summary>
        public string? Fehler { get; set; }
        [JsonIgnore] public bool Leer => Offen.Count == 0 && Plan is null;   // Nachholen gilt nur, solange noch etwas rechnet
        [JsonIgnore] public bool Frei => Plan is { } p ? p.Frei : Offen.Any(o => !o.Laeuft);
    }
    public sealed class Wert
    {
        public KiTeil Ki { get; set; } = new();
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>0 = Kauf- und Tiefentraining, danach die Verbesserungen.</summary>
        public int Runde { get; set; }
        public List<Versuch> Offen { get; set; } = [];
        /// <summary>Beste Einstellung bisher, gemessen vor den Prüftagen.</summary>
        public Ergebnis? Beste { get; set; }
        public double? Anfang { get; set; }
        public Pruefplan? Plan { get; set; }
        /// <summary>Die letzte Prüfung der besten Einstellung.</summary>
        public Ergebnis? Pruefung { get; set; }
        /// <summary>Abstand zum Halten in der Prüfung, je Durchlauf.</summary>
        public List<double?> Weg { get; set; } = [];
        public int Versuche { get; set; }
        public int Verbessert { get; set; }
        public string? Fehler { get; set; }
        public bool Fertig { get; set; }
        /// <summary>So viele Durchläufe hintereinander ohne etwas Besseres.</summary>
        public int OhneNeues { get; set; }
        [JsonIgnore] public bool Frei => !Fertig && (Plan is { } p ? p.Frei : Offen.Any(o => !o.Laeuft));
        [JsonIgnore] public bool Vorbei => Fertig && Ki.Leer;
    }
    public sealed class Lauf
    {
        public bool MitKi { get; set; }
        /// <summary>Höchstens so lange rechnen, 0 = bis alles fertig ist. „Schluss“ ist die Uhrzeit dazu und zählt ab „Start“ oder „Weiter“.</summary>
        public double Stunden { get; set; }
        public long Schluss { get; set; }
        public string Nutzer { get; set; } = "";
        public string Titel { get; set; } = "";
        public long Beginn { get; set; }
        public long Ende { get; set; }
        /// <summary>Letzter Kurstag. Bleibt fest, sonst verschöben sich die Prüftage nach Mitternacht.</summary>
        public long Bis { get; set; }
        public string Takt { get; set; } = "1d";
        public double Jahre { get; set; } = 5;
        /// <summary>So lang ist ein Prüfzeitraum, und so viele davon werden hintereinander einzeln geprüft. Vor dem Abend des 27.12.2026 immer nur einer.</summary>
        public int Tage { get; set; } = 91;
        public int Teile { get; set; } = 1;
        /// <summary>Nach so vielen Durchläufen ohne Verbesserung ist eine Aktie fertig, 0 = nie vorzeitig.</summary>
        public int Geduld { get; set; }
        /// <summary>Jede Aktie zusätzlich über vier Monate im 4-Stunden-Takt prüfen. In Läufen von vor dem Umbau aus.</summary>
        public bool MitVier { get; set; }
        /// <summary>So viele Tage vor dem Ende hören alle Versuche auf: Kein Prüfzeitraum darf beim Verbessern vorkommen, auch die vier Monate nicht.</summary>
        [JsonIgnore] public int PruefTage => Sperre + Math.Max(Tage * Teile, MitVier ? VierTage : 0);
        /// <summary>So viele Tage am Ende gehören nur der zweiten Prüfung (BoersenZweitpruefung). 0 in Läufen von vor dem 28.12.2026.</summary>
        public int Sperre { get; set; }
        public int Runden { get; set; } = 5;
        public int JeRunde { get; set; } = 3;
        public int Instanzen { get; set; } = 10;
        public int Seed { get; set; }
        public bool Aktiv { get; set; }
        public double Rechenzeit { get; set; }
        public List<Wert> Werte { get; set; } = [];
    }
    private sealed record Laufend(string Symbol, string Name, string Was, string Balken, long Seit);

    public const int MaxWerte = 1000, MaxLaeufe = 20, MaxRunden = 200;
    private static int MaxInstanzen => Math.Max(1, BoersenTief.MarathonPlaetze.Length);
    /// <summary>Bei wenigen Aktien mehr Versuche je Durchlauf, sonst stünden die meisten Instanzen still.</summary>
    private static int Versuche(int instanzen, int aktien) => Math.Clamp(instanzen / aktien, 3, 16);
    /// <summary>Erst ab diesem Vorsprung (Prozentpunkte) löst ein Versuch die beste Einstellung ab.</summary>
    private const double Vorsprung = 0.5;
    /// <summary>Alle Kombinationen der KI-Schalter außer „beides aus“. Reihum, die mit dem Kursbild zuerst.</summary>
    private static readonly string[] KiArten = ["1-aus", "0-klein", "1-klein", "0-raus", "1-kein", "0-kein", "1-raus"];
    public static readonly string[] Takte = ["2h", "4h", "12h", "1d", "2d"];
    public static readonly int[] Zeitspannen = [30, 91, 182, 365, 730];

    private readonly string _ordner = konfiguration["Boerse:MassentestOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "massentest");
    private readonly Lock _schloss = new();
    private readonly ConcurrentDictionary<string, Laufend> _laufend = new();
    private readonly List<Lauf> _laeufe = [];
    private Lauf? _aktiv;
    private CancellationTokenSource? _stopp;
    private Task _arbeit = Task.CompletedTask;
    private CancellationToken _ende;
    private bool _bereit;
    private DateTimeOffset _warteBis;

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string KursOrdner => Path.Combine(_ordner, "kurse");
    private string Datei(Lauf l) => Path.Combine(_ordner, $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(l.Nutzer)))[..16].ToLowerInvariant()}-{l.Beginn}.json");

    private static double Z(JsonObject d, string feld, double sonst) => d[feld] is JsonValue w && w.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : sonst;
    private static string T(JsonObject d, string feld, string sonst) => d[feld] is JsonValue w && w.TryGetValue<string>(out var x) ? x : sonst;

    // ───────────────────────────── Für die Seite ─────────────────────────────

    public object Starten(string nutzer, JsonObject d)
    {
        string titel; List<(string Symbol, string Name)> werte;
        if (d["werte"] is JsonArray { Count: > 0 } eigene)
        {
            werte = [.. eigene.OfType<JsonArray>().Where(x => x.Count > 0).Select(x => (BoersenKurse.SymbolPruefen((string?)x[0]), x.Count > 1 && (string?)x[1] is { Length: > 0 } n ? n[..Math.Min(n.Length, 80)] : (string)x[0]!)).DistinctBy(x => x.Item1)];
            titel = werte.Count == 1 ? werte[0].Name : $"{werte.Count} Aktien";
        }
        else (titel, werte) = spiel.IndexLesen(T(d, "liste", ""));
        if (werte.Count == 0) throw new BoersenFehler("Wähle mindestens eine Aktie");
        if (werte.Count > MaxWerte) throw new BoersenFehler($"Höchstens {MaxWerte} Aktien auf einmal, diese Liste hat {werte.Count}");
        var takt = T(d, "takt", "2h");
        if (!Takte.Contains(takt)) throw new BoersenFehler("Diesen Takt gibt es im Massentest nicht");
        var tage = (int)Z(d, "tage", 30);
        if (!Zeitspannen.Contains(tage)) throw new BoersenFehler("Diese Zeitspanne gibt es im Massentest nicht");
        // Stundenkurse reichen rund zwei Jahre zurück. Davon gehen die Prüftage ab, und der Rest muss zum Lernen reichen.
        var teile = (int)Math.Clamp(Z(d, "teile", 6), 1, 12);
        if (!takt.EndsWith('h') && tage * teile > 1095) throw new BoersenFehler("Zusammen dürfen die Prüfzeiträume höchstens 3 Jahre lang sein");
        if (takt.EndsWith('h') && tage * teile > 182) throw new BoersenFehler("In Stunden-Takten reichen die Kurse nur für Prüfungen bis 6 Monate. Nimm den Takt „1 Tag“ oder eine kürzere Zeitspanne.");
        lock (_schloss)
        {
            if (!_bereit) throw new BoersenFehler("Der Server startet gerade, bitte gleich noch einmal");
            FreiPruefen(nutzer);
            var instanzen = (int)Math.Clamp(Z(d, "instanzen", 40), 1, MaxInstanzen);
            var neu = new Lauf
            {
                Nutzer = nutzer, Titel = titel, Sperre = BoersenZweitpruefung.Tage, Beginn = Math.Max(Jetzt, _laeufe.Select(x => x.Beginn + 1).DefaultIfEmpty().Max()), Takt = takt, Tage = tage, Teile = teile, MitVier = d["vier"] is not JsonValue mv || !mv.TryGetValue<bool>(out var vierAn) || vierAn, Geduld = (int)Math.Clamp(Z(d, "geduld", 3), 0, 50), Jahre = takt.EndsWith('h') ? 1.5 : 5,
                Bis = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).ToUnixTimeSeconds(), Runden = (int)Math.Clamp(Z(d, "runden", 5), 1, 100), Instanzen = instanzen,
                JeRunde = Versuche(instanzen, werte.Count), Seed = Random.Shared.Next(1, 100_000), Aktiv = true, Stunden = Math.Clamp(Z(d, "stunden", 0), 0, 168), MitKi = d["ki"] is not JsonValue ki || !ki.TryGetValue<bool>(out var an) || an,
            };
            foreach (var (s, n) in werte)
                neu.Werte.Add(new Wert { Symbol = s, Name = n, Offen = [new() { Seed = neu.Seed }, new() { Tief = true, Seed = neu.Seed }] });
            neu.Schluss = SchlussVon(neu);
            _laeufe.Add(neu);
            foreach (var x in _laeufe.Where(x => x.Nutzer == nutzer && !x.Aktiv).OrderByDescending(x => x.Beginn).Skip(MaxLaeufe - 1).ToArray()) Entfernen(x);
            Los(neu);
            return new { ok = true, beginn = neu.Beginn };
        }
    }

    private static long SchlussVon(Lauf l) => l.Stunden > 0 ? Jetzt + (long)(l.Stunden * 3600) : 0;

    private void FreiPruefen(string nutzer)
    {
        if (_aktiv is not null) throw new BoersenFehler(_aktiv.Nutzer == nutzer ? "Es läuft schon ein Massentest. Halte ihn erst an." : "Gerade läuft der Massentest eines anderen Spielers");
        if (!_arbeit.IsCompleted) throw new BoersenFehler("Der letzte Massentest hält gerade an, bitte gleich noch einmal");
    }

    public object Anhalten(string nutzer)
    {
        lock (_schloss)
        {
            if (_aktiv is not { } l || l.Nutzer != nutzer) return new { ok = true };
            (l.Aktiv, l.Ende, _aktiv) = (false, Jetzt, null);
            Sichern(l);
            _stopp?.Cancel();
        }
        return new { ok = true };
    }

    /// <summary>Macht einen angehaltenen Lauf weiter; ein fertiger bekommt „mehr“ Durchläufe dazu.</summary>
    public object Weiter(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            var l = Meiner(nutzer, (long)Z(d, "beginn", 0)) ?? throw new BoersenFehler("Diesen Massentest gibt es nicht mehr");
            FreiPruefen(nutzer);
            // In der Pause änderbar: Durchläufe, Leistung und KI. Takt und Zeitspanne nicht, sonst stünden in einer Liste Zahlen von verschiedenen Tagen.
            var vorbei = l.Werte.All(x => x.Vorbei);
            var runden = d["runden"] is not null ? (int)Math.Clamp(Z(d, "runden", l.Runden), 1, MaxRunden) : vorbei ? Math.Min(MaxRunden, l.Runden + (int)Math.Clamp(Z(d, "mehr", 5), 1, 50)) : l.Runden;
            if (vorbei && !l.Werte.Any(x => x.Beste is not null && x.Runde < runden)) throw new BoersenFehler("Diese Durchläufe sind schon fertig. Stell mehr ein.");
            var (vorher, geduld) = (l.Runden, (int)Math.Clamp(Z(d, "geduld", l.Geduld), 0, 50));
            (l.Runden, l.Geduld) = (runden, geduld);
            if (d["instanzen"] is not null) (l.Instanzen, l.JeRunde) = ((int)Math.Clamp(Z(d, "instanzen", 40), 1, MaxInstanzen), Versuche((int)Math.Clamp(Z(d, "instanzen", 40), 1, MaxInstanzen), l.Werte.Count));
            if (d["ki"] is JsonValue ki && ki.TryGetValue<bool>(out var an))
            {
                l.MitKi = an;
                if (!an) foreach (var w in l.Werte) { w.Ki.Offen.Clear(); (w.Ki.Plan, w.Ki.Nachholen) = (null, false); }
            }
            // Wer in einer Pause schon von selbst fertig war, bleibt es. Wieder dran kommt er nur, wenn alle fertig sind oder „Nein, alle Durchläufe“ gewählt wurde.
            foreach (var w in l.Werte.Where(x => x is { Fertig: true, Beste: not null } && x.Runde < l.Runden && (vorbei || geduld == 0 || x.Runde >= vorher))) { (w.Fertig, w.OhneNeues) = (false, 0); NaechsteRunde(l, w); }
            l.Stunden = Math.Clamp(Z(d, "stunden", l.Stunden), 0, 168);
            l.Schluss = SchlussVon(l);
            l.Aktiv = true;
            Los(l);
        }
        return new { ok = true };
    }

    public object Loeschen(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, (long)Z(d, "beginn", 0)) is not { } l) return new { ok = true };
            if (l == _aktiv) throw new BoersenFehler("Halte diesen Massentest erst an");
            Entfernen(l);
        }
        return new { ok = true };
    }

    private Lauf? Meiner(string nutzer, long beginn) => _laeufe.FirstOrDefault(x => x.Nutzer == nutzer && x.Beginn == beginn);
    private void Entfernen(Lauf l) { _laeufe.Remove(l); try { File.Delete(Datei(l)); } catch (IOException) { /* beim nächsten Mal */ } }

    /// <summary>Nur welche Läufe es gibt und ob sie zu Ende sind, für autopruefen.js. Von Hand angehalten ist nicht zu Ende.</summary>
    public object Kurz(string nutzer)
    {
        lock (_schloss) return new { laeufe = _laeufe.Where(x => x.Nutzer == nutzer).OrderByDescending(x => x.Beginn)
            .Select(x => new { x.Beginn, listenName = x.Titel, x.Ende, aktiv = x.Aktiv || !(x.Werte.All(w => w.Vorbei) || x.Schluss > 0 && x.Ende >= x.Schluss) }).ToArray() };
    }

    internal IEnumerable<CockpitZeile> Cockpit()
    {
        lock (_schloss)
            return _aktiv is { } l ? [new("🧪", "Massentest", l.Nutzer, $"{l.Titel}, {l.Werte.Count(x => x.Vorbei)} von {l.Werte.Count} Aktien fertig, {_laufend.Count} Rechnungen gleichzeitig", l.Werte.Count == 0 ? -1 : 100.0 * l.Werte.Count(x => x.Vorbei) / l.Werte.Count, l.Beginn)] : [];
    }

    public object Stand(string nutzer, long beginn)
    {
        lock (_schloss)
        {
            var meine = _laeufe.Where(x => x.Nutzer == nutzer).OrderByDescending(x => x.Beginn).ToArray();
            var l = meine.FirstOrDefault(x => x.Beginn == beginn) ?? meine.FirstOrDefault(x => x == _aktiv) ?? meine.FirstOrDefault();
            // Je Aktie: zwei Trainings und eine Prüfung, dann je Durchlauf die Versuche und höchstens eine Prüfung
            double Schritte(Wert w) => w.Fertig ? 1 : (w.Runde + (w.Runde == 0 ? 2 - w.Offen.Count : Math.Max(0, l!.JeRunde - w.Offen.Count)) / (w.Runde == 0 ? 2.0 : l!.JeRunde) * 0.95) / (l!.Runden + 1);
            return new
            {
                jetzt = Jetzt, fremd = _aktiv is not null && _aktiv.Nutzer != nutzer, laeuft = _aktiv is { } a && a.Nutzer == nutzer ? a.Beginn : 0,
                warten = Math.Max(0, (_warteBis - DateTimeOffset.UtcNow).TotalSeconds),
                laeufe = meine.Select(x => new { x.Beginn, x.Titel, x.Aktiv }),
                laufend = l is not null && l == _aktiv ? _laufend.Values.OrderBy(x => x.Balken).Select(x => new { x.Symbol, x.Name, x.Was, stand = BoersenFortschritt.Lesen(x.Balken) }).ToArray() : null,
                lauf = l is null ? null : new
                {
                    l.Beginn, l.Ende, l.Titel, l.Takt, taktName = BoersenTakt.Lesen(l.Takt).Name, l.Jahre, l.Tage, l.Teile, l.Sperre, vier = l.MitVier, l.Geduld, l.Runden, l.JeRunde, l.Instanzen, l.Aktiv, l.Bis, l.Rechenzeit,
                    fertig = l.Werte.All(x => x.Vorbei), l.MitKi, l.Stunden, l.Schluss, prozent = l.Werte.Count == 0 ? 0 : Math.Min(l.Werte.All(x => x.Vorbei) ? 100 : 99, 100 * l.Werte.Average(Schritte)),
                    durchlauf = l.Werte.Where(x => !x.Fertig).Select(x => x.Runde).DefaultIfEmpty(l.Runden).Min(),
                    werte = l.Werte.Select(w => new
                    {
                        w.Symbol, w.Name, w.Runde, w.Versuche, w.Verbessert, w.Fehler, w.Fertig, w.Weg, w.Anfang, tief = w.Pruefung?.V.Tief ?? w.Beste?.V.Tief,
                        vorher = w.Beste?.Diff, ertrag = w.Pruefung?.Pruef, halten = w.Pruefung?.Halten, handel = w.Pruefung?.Handel, einzeln = w.Pruefung?.Einzeln, fair = w.Pruefung?.Fair, imMarkt = w.Pruefung?.ImMarkt,
                        zwei = w.Pruefung?.Zwei, vier = w.Pruefung?.Vier is { } m4 ? new { ertrag = m4.Pruef, halten = m4.Halten, handel = m4.Handel, fair = m4.Fair, einzeln = m4.Einzeln } : null,
                        ki = w.Ki.Pruefung is { } kp ? new { ertrag = kp.Pruef, halten = kp.Halten, handel = kp.Handel, fair = kp.Fair, art = kp.V.Ki } : null, kiFehler = w.Ki.Fehler,
                    }).ToArray(),
                },
            };
        }
    }

    /// <summary>Rechnet die angezeigte Prüfung noch einmal, diesmal mit Diagramm und Regeln: für „Diagramm“ und „Als Fonds“.</summary>
    public async Task<object> NachrechnenAsync(string nutzer, JsonObject d, bool fonds, CancellationToken ende)
    {
        Lauf l; Wert w; Ergebnis p;
        lock (_schloss)
        {
            l = Meiner(nutzer, (long)Z(d, "beginn", 0)) ?? throw new BoersenFehler("Diesen Massentest gibt es nicht mehr");
            w = l.Werte.FirstOrDefault(x => x.Symbol == T(d, "symbol", "")) ?? throw new BoersenFehler("Diese Aktie ist nicht in diesem Massentest");
            p = w.Pruefung ?? throw new BoersenFehler("Diese Aktie ist noch nicht geprüft");
        }
        // Der Fonds bekommt die Regeln, die die zweite Prüfung gesehen hat; sie sind auch die neuesten.
        var r = await RufenAsync(l, w, p.V, fonds && p.Zwei is not null ? l.Teile + 1 : 0, true, -1, $"massentest|einzeln|{nutzer}|{w.Symbol}", ende);
        if (!fonds) return new { diagramm = r["diagramm"], grundstock = r["grundstock"], pruef = (double)r["pruef"]!, w.Name, w.Symbol };
        if (r["fonds"] is not JsonObject regeln) throw new BoersenFehler("Zu diesem Ergebnis gibt es keine Regeln");
        if (p.Zwei is { } zwei) regeln["notiz"] = "Aus dem Massentest. " + zwei.Text;
        return Z(d, "nurRegeln", 0) > 0 ? new { fonds = regeln, ersetzt = false, bestaetigt = p.Zwei?.Ok } : await spiel.FondsAsync(nutzer, regeln);
    }

    // ───────────────────────────── Die Arbeit ─────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        _ende = ende;
        try
        {
            Directory.CreateDirectory(KursOrdner);
            foreach (var x in Directory.EnumerateFiles(KursOrdner)) if (File.GetLastWriteTimeUtc(x) < DateTime.UtcNow.AddDays(-2)) File.Delete(x);
            foreach (var x in Directory.EnumerateFiles(_ordner, "*.json"))
                try { if (JsonSerializer.Deserialize<Lauf>(await File.ReadAllTextAsync(x, ende)) is { Beginn: > 0 } l) lock (_schloss) _laeufe.Add(l); }
                catch (JsonException ex) { logger.LogWarning(ex, "Massentest: {Datei} unlesbar", x); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Massentest: Ordner nicht lesbar"); }
        // Nach einem Neustart erst die Seite hochkommen lassen, dann weiterrechnen.
        try { await Task.Delay(9000, ende); } catch (OperationCanceledException) { return; }
        lock (_schloss)
        {
            _bereit = true;
            foreach (var l in _laeufe.Where(x => x.Aktiv)) if (_aktiv is null) Los(l); else l.Aktiv = false;
        }
        try { await Task.Delay(Timeout.Infinite, ende); } catch (OperationCanceledException) { /* Herunterfahren */ }
        await _arbeit;
    }

    /// <summary>Nur unter _schloss.</summary>
    private void Los(Lauf l)
    {
        foreach (var w in l.Werte)
        {
            foreach (var v in w.Offen.Concat(w.Ki.Offen)) v.Laeuft = false;
            w.Plan?.Laeuft.Clear(); w.Ki.Plan?.Laeuft.Clear();
            // Ein Lauf von vor dem Umbau, der gerade bei der Prüfung war: Ohne Plan stünde diese Aktie für immer.
            if (w is { Fertig: false, Plan: null, Beste: not null, Offen.Count: 0 }) w.Plan = PlanFuer(l, w.Beste.V);
            // Fertig, aber die vier Monate noch am Stück: einmal nachprüfen, danach ist die Aktie wieder fertig.
            if (w is { Fertig: true, Beste: not null } && VierAlt(l, w)) (w.Fertig, w.Plan) = (false, PlanFuer(l, w.Beste.V));
        }
        _aktiv = l;
        Sichern(l);
        var stopp = _stopp = CancellationTokenSource.CreateLinkedTokenSource(_ende);
        _arbeit = Task.Run(async () =>
        {
            try { await Task.WhenAll(Enumerable.Range(0, l.Instanzen).Select(n => SpurAsync(l, n, stopp.Token))); }
            catch (OperationCanceledException) { /* angehalten oder Neustart */ }
            catch (Exception ex) { logger.LogError(ex, "Massentest abgebrochen"); }
            lock (_schloss)
            {
                // Beim Herunterfahren bleibt er „aktiv“ und macht danach weiter.
                if (!stopp.IsCancellationRequested)
                {
                    if (l.Aktiv) BoersenNachrichten.Senden(l.Nutzer, $"Massentest ist fertig: {l.Titel}", "Die Ergebnisse stehen im Reiter Massentest.", "ok", "massentest");
                    (l.Aktiv, l.Ende) = (false, Jetzt);
                }
                if (_aktiv == l) _aktiv = null;
                Sichern(l);
            }
        }, CancellationToken.None);
    }

    private async Task SpurAsync(Lauf l, int nummer, CancellationToken ende)
    {
        await Task.Delay(nummer * 400, ende);   // nicht alle im selben Augenblick beim Kursdienst
        while (true)
        {
            ende.ThrowIfCancellationRequested();
            if (_warteBis > DateTimeOffset.UtcNow) { await Task.Delay(1000, ende); continue; }
            Wert? w; Versuch? v = null; var ki = false; var teil = -1; Pruefplan? plan = null;
            lock (_schloss)
            {
                if (l.Werte.All(x => x.Vorbei)) return;
                if (l.Schluss > 0 && Jetzt >= l.Schluss) return;   // Zeit um: Angefangenes wird fertig, danach steht der Lauf wie in der Pause
                // Der kleinste Durchlauf zuerst: Alle bekommen ihr Kauf- und Tiefentraining, bevor die erste verbessert wird.
                w = l.Werte.Where(x => x.Frei).MinBy(x => x.Runde);
                // Die KI kommt nach allen normalen Rechnungen ihres Durchlaufs und vor dem nächsten.
                if (l.Werte.Where(x => x.Ki.Frei).MinBy(x => x.Ki.Runde) is { } k && (w is null || k.Ki.Runde < w.Runde)) (w, ki) = (k, true);
                if (w is not null)
                {
                    plan = ki ? w.Ki.Plan : w.Plan;
                    if (plan is not null) plan.Laeuft.Add(teil = plan.Offen.First(x => !plan.Laeuft.Contains(x)));
                    else (v = (ki ? w.Ki.Offen : w.Offen).First(o => !o.Laeuft)).Laeuft = true;
                }
            }
            if (w is null) { await Task.Delay(500, ende); continue; }   // die letzten Rechnungen dieses Durchlaufs laufen noch
            var was = v ?? plan!.V;
            var tief = was.Tief;
            var balken = $"massentest|{nummer:00}";
            _laufend[balken] = new(w.Symbol, w.Name, (v is null && teil > l.Teile ? "Zweite Prüfung" : v is null && teil == l.Teile ? "Prüfung über 4 Monate" : v is null && l.Teile > 1 ? $"Prüfung {teil + 1} von {l.Teile}" : v is null ? "Prüfung" : ki ? "Versuch" : "") is { Length: > 0 } text ? text + (ki ? " mit KI" : "") : w.Runde == 0 ? tief ? "Tiefentraining" : "Kauftraining" : $"Verbesserung {w.Runde}", balken, Jetzt);
            var uhr = System.Diagnostics.Stopwatch.StartNew();
            Ergebnis? e = null; string? fehler = null; var nochmal = false;
            try
            {
                var platz = tief ? BoersenTief.MarathonPlaetze.Length - 1 - nummer : nummer;
                var r = await RufenAsync(l, w, was, teil, false, platz, balken, ende);
                e = Lesen(was, r, v is not null || teil == l.Teile);
                if (teil == l.Teile && e.Einzeln is { } monate) Array.Reverse(monate);   // der neueste zuerst, wie bei den Zeiträumen
                if (w.Name == w.Symbol && (string?)r["name"] is { Length: > 0 } name) w.Name = name;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                fehler = ex is BoersenFehler ? ex.Message : "Die Rechnung ist fehlgeschlagen";
                if (ex is not BoersenFehler) logger.LogWarning(ex, "Massentest: {Symbol} fehlgeschlagen", w.Symbol);
                // Bremst der Kursdienst, warten alle kurz. Ist das Rechenprogramm selbst abgestürzt, hilft ein zweiter Start.
                var bremst = fehler.Contains("Kursdienst");
                if (bremst) _warteBis = DateTimeOffset.UtcNow.AddSeconds(60);
                var pannen = v is not null ? ++v.Pannen : ++plan!.Pannen;
                nochmal = bremst ? pannen < 6 + l.Teile : fehler.Contains("abgebrochen") && pannen < 3;
            }
            finally { _laufend.TryRemove(balken, out _); }
            lock (_schloss)
            {
                l.Rechenzeit += uhr.Elapsed.TotalSeconds;
                if (nochmal) { if (v is not null) v.Laeuft = false; else plan!.Laeuft.Remove(teil); }
                else if (v is null && !TeilFertig(plan!, teil, e)) { /* die anderen Zeiträume rechnen noch */ }
                else if (ki) { KiFertig(l, w.Ki, v, v is null ? Zusammen(l, plan!) : e, fehler); if (w.Ki is { Leer: true, Nachholen: true }) KiRunde(l, w); }
                else if (v is null) { w.Plan = null; if (Zusammen(l, plan!) is { } z) (w.Pruefung, w.Fehler) = (z, null); else w.Fehler = fehler; RundeZuEnde(l, w); }
                else VersuchFertig(l, w, v, e, fehler);
                Sichern(l);
            }
        }
    }

    /// <summary>Die Nummer nach dem letzten Zeitraum (= Teile) steht für die vier Monate, die danach für die zweite Prüfung. Die KI rechnet beide nicht mit.</summary>
    private static Pruefplan PlanFuer(Lauf l, Versuch v) => new() { V = v, Offen = [.. Enumerable.Range(0, l.Teile + 2).Where(x => x < l.Teile || v.Ki is null && (x == l.Teile ? l.MitVier : l.Sperre > 0))] };

    /// <summary>true, wenn damit alle Zeiträume dieser Prüfung durch sind.</summary>
    private static bool TeilFertig(Pruefplan p, int teil, Ergebnis? e)
    {
        p.Laeuft.Remove(teil); p.Offen.Remove(teil);
        if (e is not null) p.Fertig[teil] = e;
        return p.Offen.Count == 0;
    }

    /// <summary>Der Durchschnitt über alle Zeiträume. Fiel einer aus, zählen die übrigen.</summary>
    private static Ergebnis? Zusammen(Lauf l, Pruefplan p)
    {
        var vier = p.Fertig.GetValueOrDefault(l.Teile);
        if (!p.Fertig.Keys.Any(x => x < l.Teile)) return null;
        var zwei = p.Fertig.GetValueOrDefault(l.Teile + 1) is { } e ? new BoersenZweitpruefung(e.Pruef, e.Halten, e.Fair ?? e.Diff, e.Handel) : null;
        var z = p.Fertig.Where(x => x.Key < l.Teile).OrderBy(x => x.Key).Select(x => x.Value).ToArray();
        return new(p.V, z.Average(x => x.Pruef), z.Average(x => x.Halten), z.Sum(x => x.Handel))
        { Einzeln = [.. z.Select(x => x.Diff)], Fair = z.Average(x => x.Fair), ImMarkt = z.Average(x => x.ImMarkt), Vier = vier, Zwei = zwei };
    }

    private static Ergebnis Lesen(Versuch v, JsonNode r, bool stuecke)
    {
        var (pruef, halten, stock) = ((double)r["pruef"]!, (double)r["halten"]!, v.Grundstock / 100);
        var teile = r["teile"]!.AsArray().Select(x => (Lerner: (double)x![0]!, Halten: (double)x[1]!, Anteil: (double)x[2]!)).ToArray();
        double? markt = teile.Length == 0 ? null : stock + (1 - stock) * teile.Average(x => x.Anteil);
        // Der Grundstock ist selbst Halten, deshalb zählt vom Abstand nur der Teil des Lerners.
        return new(v, pruef, halten, (int)r["handel"]!) { Einzeln = stuecke && teile.Length > 0 ? [.. teile.Select(x => (1 - stock) * (x.Lerner - x.Halten))] : null, ImMarkt = markt, Fair = (double?)r["fair"] };
    }

    /// <summary>Die Prüfung stammt von vor dem 28.12.2026: Von den vier Monaten gibt es nur eine Zahl am Stück.</summary>
    private static bool VierAlt(Lauf l, Wert w) => l.MitVier && w.Pruefung?.Vier is { Einzeln: null };

    private static void VersuchFertig(Lauf l, Wert w, Versuch v, Ergebnis? e, string? fehler)
    {
        w.Offen.Remove(v);
        w.Versuche++;
        if (e is not null && (w.Beste is null || e.Diff > w.Beste.Diff + (w.Runde == 0 ? 0 : Vorsprung)))
        {
            if (w.Runde > 0) w.Verbessert++;
            w.Beste = e;
            w.OhneNeues = -1;   // RundeZuEnde zählt gleich eins dazu
        }
        if (w.Offen.Count > 0) return;
        if (w.Beste is null) { (w.Fehler, w.Fertig) = (fehler ?? "Kein Ergebnis", true); return; }
        if (w.Runde == 0) w.Anfang = w.Beste.Diff;
        // Dieselbe Einstellung ergäbe auf denselben Tagen dieselbe Zahl: dann gilt die letzte Prüfung weiter.
        if (w.Pruefung is null || VierAlt(l, w) || !ReferenceEquals(w.Pruefung.V, w.Beste.V) && JsonSerializer.Serialize(w.Pruefung.V) != JsonSerializer.Serialize(w.Beste.V)) w.Plan = PlanFuer(l, w.Beste.V);
        else RundeZuEnde(l, w);
    }

    private static void RundeZuEnde(Lauf l, Wert w)
    {
        w.Weg.Add(w.Pruefung?.Diff);
        if (l.MitKi && w.Beste is not null && (w.Runde % 2 == 0 || w.Runde >= l.Runden || l.Geduld > 0 && w.OhneNeues + 1 >= l.Geduld)) KiRunde(l, w);
        w.OhneNeues++;
        if (w.Runde >= l.Runden || l.Geduld > 0 && w.OhneNeues >= l.Geduld) w.Fertig = true; else NaechsteRunde(l, w);
    }

    /// <summary>Die KI bekommt die gerade beste Einstellung: zuerst mit ihrer bisher besten Kombination, dann mit den nächsten der Reihe.</summary>
    private static void KiRunde(Lauf l, Wert w)
    {
        var k = w.Ki;
        if (k.Fehler is not null) return;
        if (!k.Leer) { k.Nachholen = true; return; }
        k.Nachholen = false;
        if (KiTraining.Schaetzung(w.Symbol) is null) { k.Fehler = "Die KI kennt diese Aktie nicht"; return; }
        k.Runde = w.Runde;
        var b = w.Beste!.V;
        Versuch Mit(string art) => new() { Tief = b.Tief, Weite = b.Weite, Quote = b.Quote, Grundstock = b.Grundstock, Seed = b.Seed, Ki = art };
        if (k.Beste?.V is { } alt && (alt.Tief, alt.Weite, alt.Quote, alt.Grundstock, alt.Seed) != (b.Tief, b.Weite, b.Quote, b.Grundstock, b.Seed)) k.Offen.Add(Mit(alt.Ki!));
        for (var je = Math.Clamp(l.JeRunde / 2, 2, KiArten.Length); k.Offen.Count < je;) k.Offen.Add(Mit(KiArten[k.Naechste++ % KiArten.Length]));
        k.Offen = [.. k.Offen.DistinctBy(x => x.Ki)];
    }

    private static void KiFertig(Lauf l, KiTeil k, Versuch? v, Ergebnis? e, string? fehler)
    {
        if (v is null)
        {
            k.Plan = null;
            if (e is not null) k.Pruefung = e;
            return;
        }
        k.Offen.Remove(v);
        if (e is not null && (k.Beste is null || e.Diff > k.Beste.Diff + Vorsprung)) k.Beste = e;
        if (fehler?.Contains("kennt diese Aktie nicht") == true) { k.Fehler = fehler; k.Offen.RemoveAll(x => !x.Laeuft); }
        if (k.Offen.Count == 0 && k.Beste is not null && (k.Pruefung is null || JsonSerializer.Serialize(k.Pruefung.V) != JsonSerializer.Serialize(k.Beste.V))) k.Plan = PlanFuer(l, k.Beste.V);
    }

    /// <summary>Neue Versuche rund um die beste Einstellung: ein bis zwei Stellschrauben anders, dazu immer ein anderes Suchgebiet (Seed).</summary>
    private static void NaechsteRunde(Lauf l, Wert w)
    {
        w.Runde++;
        var b = w.Beste!.V;
        var wuerfel = new Random(unchecked((l.Seed * 397 + w.Runde) * 397 + l.Werte.IndexOf(w)));   // nicht HashCode.Combine, das ist nach jedem Neustart anders
        T Aus<T>(params T[] x) => x[wuerfel.Next(x.Length)];
        w.Offen = [.. Enumerable.Range(0, l.JeRunde).Select(i =>
        {
            var v = new Versuch { Tief = b.Tief, Weite = b.Weite, Quote = b.Quote, Grundstock = b.Grundstock, Seed = wuerfel.Next(1, 900_000) };
            if (i == 0) v.Weite = b.Weite == 1 ? 0.6 : 1;            // jedes Mal ein anderes Raster; 0,35 war an 154 Marathon-Aktien 4,8 Punkte (±3,7) schlechter als 1
            else if (i == 1) v.Tief = !b.Tief;                       // der andere Trainer bekommt in jedem Durchlauf eine Gelegenheit
            else for (var n = wuerfel.Next(1, 3); n > 0; n--)
                switch (wuerfel.Next(3))
                {
                    case 0: v.Weite = Aus(1, 0.8, 0.6); break;
                    case 1: v.Quote = Aus(2.5, 5, 10, 15, 0); break;
                    default: v.Grundstock = Aus(0.0, 25, 50, 75); break;
                }
            return v;
        })];
    }

    /// <summary><paramref name="teil"/>: welcher Prüfzeitraum (0 = der neueste), −1 = ein Versuch, der vor allen Prüfzeiträumen endet.</summary>
    private async Task<JsonNode> RufenAsync(Lauf l, Wert w, Versuch v, int teil, bool voll, int platz, string balken, CancellationToken ende)
    {
        // Die Prüfung lernt aus gleich vielen Jahren und bekommt die Prüftage obendrauf.
        // Die vier Monate laufen im 4-Stunden-Takt, und dafür reichen die Kurse nur zum Lernen aus anderthalb Jahren.
        var (pruefung, vier, zweite) = (teil >= 0, teil == l.Teile, teil > l.Teile);
        var (takt, jahre, tage) = zweite ? (l.Takt, l.Jahre, l.Sperre) : vier ? (VierTakt, 1.5, VierTage) : (l.Takt, l.Jahre, l.Tage);
        var d = BoersenMarathon.Frage(w.Symbol, takt, pruefung ? jahre + tage / 365.0 : jahre, v.Quote, v.Grundstock, v.Seed);
        (d["rasterWeite"], d["runden"], d["bisTs"], d["voll"]) = (v.Weite, 40.0, l.Bis - (zweite ? 0 : vier ? l.Sperre : pruefung ? l.Sperre + teil * l.Tage : l.PruefTage) * 86400L, voll);
        d["teile"] = vier ? VierTeile : pruefung ? 1 : 6;
        if (pruefung) d["pruefTage"] = tage;
        if (v.Ki?.Split('-') is [var wissen, var bremse]) d["ki"] = new JsonObject { ["wissen"] = wissen == "1", ["bremse"] = bremse };
        return await BoersenTief.ImProgramm(await spiel.EinstellungenAsync(l.Nutzer), d, KursOrdner, v.Tief, platz, balken, ende, "massentest");
    }

    private void Sichern(Lauf l)
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            var neu = Datei(l) + ".neu";
            File.WriteAllText(neu, JsonSerializer.Serialize(l));
            File.Move(neu, Datei(l), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Massentest: Stand nicht gespeichert"); }
    }
}
