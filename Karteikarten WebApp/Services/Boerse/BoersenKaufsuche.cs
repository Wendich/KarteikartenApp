using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

public sealed partial class BoersenSpiel
{
    /// <summary>Was die Kaufsatz-Suche vom Spielstand braucht: den größten Wert als Vorgabe und die Gebühren.</summary>
    internal sealed record SuchKonto(string Nutzer, string? Symbol, string? Name, Func<double, double> Gebuehr);

    internal async Task<List<SuchKonto>> SuchKontenAsync()
    {
        await AlleLadenAsync();
        var aus = new List<SuchKonto>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var gebuehren = new BoersenStand { Settings = s.Settings };
                var p = s.Positions.Values.Where(p => p.Qty > 0).MaxBy(p => p.Cost);
                aus.Add(new(nutzer, p?.Symbol, p is null ? null : System.Text.RegularExpressions.Regex.Replace(p.Name, @"^Fonds \d+: ", ""), betrag => Gebuehr(gebuehren, betrag)));
            }
        return aus;
    }
}

/// <summary>
/// Reiter „Live KI Kaufsätze“ (kaufsuche.js): Für eine Aktie, die der Nutzer wählt, probieren fünf Profile ohne Pause massenhaft Kaufsätze aus. Läuft immer,
/// es gibt auf Wunsch keinen Schalter. Benutzt weder die Trainings noch deren Rechenplätze oder Ergebnisse. Sagt keine Kurse voraus.
///
/// <para><b>Lernen:</b> die letzten zehn Jahre ohne die letzten zwei Monate. Jede Woche beginnt darin ein Zeitraum von zwei Monaten mit neuem Startgeld, denn genau so
/// lang ist auch die Prüfung. Die Note ist der mittlere Abstand zu „gleich viel Geld die ganze Zeit gehalten“: Sonst gewänne immer, wer am schnellsten kauft.</para>
///
/// <para><b>Prüfen:</b> die letzten zwei Monate im 4-Stunden-Takt. Nach ihnen wird nie ausgesucht, sie werden nur gezeigt.</para>
///
/// <para><b>Gleicher Anteil:</b> Jede Runde probiert jedes Profil genau <see cref="JeRunde"/> Sätze, reihum in einem einzigen Faden.</para>
/// </summary>
public sealed class BoersenKaufsuche(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenKaufsuche> logger) : BackgroundService
{
    public const int JeRunde = 5000;
    /// <summary>Nach so vielen Sätzen fängt ein Profil ganz von vorn an, ohne die bisher besten als Vorlage: rund alle fünf Minuten.</summary>
    public const int JeSuche = 150_000;
    private const int Pause = 10, Beste = 15, Suchen = 12, HoechstensAktien = 20, MindestFenster = 40;
    private const double Startgeld = 10000, NeueKurse = 1800, Tag = 86400;

    public sealed class Kandidat { public SuchSatz Satz { get; set; } = null!; public double Note { get; set; } }
    public sealed class ProfilStand
    {
        public long Versuche { get; set; }
        public long Seit { get; set; }
        /// <summary>Die Besten aus allen Suchen.</summary>
        public List<Kandidat> Beste { get; set; } = [];
        /// <summary>Die laufende Suche: Nummer, Versuche und ihre eigenen Besten. Nur diese dienen als Vorlage für Varianten.</summary>
        public int Nr { get; set; } = 1;
        public int InSuche { get; set; }
        public List<Kandidat> Laufend { get; set; } = [];
        /// <summary>Der Sieger jeder der letzten Suchen, der neueste zuerst.</summary>
        public List<Ergebnis> Fertig { get; set; } = [];
        [System.Text.Json.Serialization.JsonIgnore] public SuchSatz? Zuletzt;
        [System.Text.Json.Serialization.JsonIgnore] public double? ZuletztNote;
    }
    public sealed class Ergebnis { public int Nr { get; set; } public long Ts { get; set; } public SuchSatz Satz { get; set; } = null!; public double Note { get; set; } }
    public sealed class Aktie
    {
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        public long Zuletzt { get; set; }
        public List<ProfilStand> Profile { get; set; } = [];
    }
    public sealed class Ablage
    {
        public string Nutzer { get; set; } = "";
        public string Gewaehlt { get; set; } = "";
        public List<Aktie> Aktien { get; set; } = [];
    }
    /// <summary>Nur der Rechenfaden ändert das Konto. Die Seite liest <see cref="Antwort"/> und legt höchstens einen <see cref="Wunsch"/> ab.</summary>
    private sealed class Konto
    {
        public required Ablage A;
        public SuchMarkt? Markt;
        public string Symbol = "";
        public double KurseTs, NaechsterVersuch;
        public long GespeichertTs;
        public object[]? Profile;
        public object? Kurve;
        public volatile object? Antwort;
        public volatile Tuple<string, string>? Wunsch;
    }

    private readonly string _ordner = konfiguration["Boerse:KaufsucheOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "kaufsuche");
    private readonly ConcurrentDictionary<string, Konto> _konten = new();
    private readonly SemaphoreSlim _wecker = new(0, 1);
    private readonly Random _zufall = new();
    private int[] _platz = [];

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string Datei(string nutzer) => Path.Combine(_ordner, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)))[..24].ToLowerInvariant() + ".json");

    public object Stand(string nutzer) => _konten.TryGetValue(nutzer, out var k) && k.Antwort is { } a ? a : new { bereit = false, hinweis = "Die Suche startet gerade." };

    /// <param name="d">symbol und name der Aktie, für die ab jetzt gesucht wird</param>
    public object Waehlen(string nutzer, JsonObject d)
    {
        string T(string f) => d[f] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
        var symbol = BoersenKurse.SymbolPruefen(T("symbol"));
        if (!_konten.TryGetValue(nutzer, out var k)) throw new BoersenFehler("Der Server startet gerade, bitte gleich noch einmal");
        var name = T("name") is { Length: > 0 } n ? n[..Math.Min(80, n.Length)] : symbol;
        k.Wunsch = Tuple.Create(symbol, name);
        k.Antwort = new { bereit = false, symbol, name, hinweis = $"Die Kurse von {name} werden geholt." };
        try { _wecker.Release(); } catch (SemaphoreFullException) { /* ist schon geweckt */ }
        return k.Antwort;
    }

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ende);
            while (true)
            {
                try { await RundeAsync(ende); }
                catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Kaufsatz-Suche: Runde fehlgeschlagen"); }
                await _wecker.WaitAsync(TimeSpan.FromSeconds(Pause), ende);
            }
        }
        catch (OperationCanceledException) { }
        foreach (var k in _konten.Values) Speichern(k);
    }

    private async Task RundeAsync(CancellationToken ende)
    {
        var konten = await spiel.SuchKontenAsync();
        foreach (var weg in _konten.Keys.Except(konten.Select(d => d.Nutzer)).ToArray())
        {
            // Konto gelöscht
            _konten.TryRemove(weg, out _);
            try { File.Delete(Datei(weg)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var d in konten)
        {
            ende.ThrowIfCancellationRequested();
            var k = _konten.GetOrAdd(d.Nutzer, _ => new Konto { A = Laden(d.Nutzer) });
            try { await KontoAsync(k, d); }
            catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Kaufsatz-Suche: ein Konto übersprungen"); }
        }
    }

    private Ablage Laden(string nutzer)
    {
        try
        {
            if (File.Exists(Datei(nutzer)) && JsonSerializer.Deserialize<Ablage>(File.ReadAllBytes(Datei(nutzer))) is { } a && a.Nutzer == nutzer)
            {
                a.Aktien.RemoveAll(x => x.Profile.Count != SuchProfil.Liste.Length);
                return a;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { logger.LogWarning(ex, "Kaufsatz-Suche: Datei nicht lesbar, es geht von vorn los"); }
        return new Ablage { Nutzer = nutzer };
    }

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

    private Aktie? Gewaehlt(Konto k, BoersenSpiel.SuchKonto d)
    {
        var wunsch = Interlocked.Exchange(ref k.Wunsch, null);
        var (symbol, name) = wunsch is not null ? (wunsch.Item1, wunsch.Item2) : k.A.Gewaehlt.Length > 0 ? (k.A.Gewaehlt, "") : (d.Symbol ?? "", d.Name ?? "");
        if (symbol.Length == 0) return null;
        if (k.A.Aktien.FirstOrDefault(x => x.Symbol == symbol) is not { } a)
        {
            // Was für andere Aktien gefunden wurde, bleibt: Beim Zurückwechseln geht es dort weiter.
            k.A.Aktien.Add(a = new Aktie { Symbol = symbol, Name = name.Length > 0 ? name : symbol, Profile = [.. SuchProfil.Liste.Select(_ => new ProfilStand())] });
            if (k.A.Aktien.Count > HoechstensAktien) k.A.Aktien.Remove(k.A.Aktien.Where(x => x != a).MinBy(x => x.Zuletzt)!);
        }
        (k.A.Gewaehlt, a.Zuletzt) = (symbol, Jetzt);
        if (k.Symbol != symbol) { (k.Symbol, k.Markt, k.Profile) = (symbol, null, null); k.NaechsterVersuch = 0; }
        return a;
    }

    private async Task KontoAsync(Konto k, BoersenSpiel.SuchKonto d)
    {
        void Melden(object antwort) { if (k.Wunsch is null) k.Antwort = antwort; }   // inzwischen etwas anderes gewählt: dessen Meldung stehen lassen
        if (Gewaehlt(k, d) is not { } a) { Melden(new { bereit = false, hinweis = "Wähle eine Aktie aus, dann beginnt die Suche." }); return; }
        var jetzt = BoersenKurse.Jetzt();
        var neu = false;
        if (jetzt >= k.NaechsterVersuch && (k.Markt is null || jetzt - k.KurseTs > NeueKurse))
        {
            k.NaechsterVersuch = jetzt + 60;
            try
            {
                var m = await HolenAsync(a.Symbol, jetzt);
                if (m.Fenster.Length < MindestFenster)
                {
                    k.NaechsterVersuch = jetzt + 6 * 3600;
                    Melden(new { bereit = false, symbol = a.Symbol, name = a.Name, hinweis = $"Für {a.Name} gibt es zu wenige Kurse. Nötig ist gut ein Jahr. Wähle eine andere Aktie." });
                    return;
                }
                (k.Markt, k.KurseTs, neu) = (m, jetzt, true);
            }
            catch (ArgumentException)
            {
                k.NaechsterVersuch = jetzt + 6 * 3600;
                Melden(new { bereit = false, symbol = a.Symbol, name = a.Name, hinweis = $"Für {a.Name} gibt es keine Kurse. Wähle eine andere Aktie." });
                return;
            }
            catch (Exception ex) when (ex is KursdienstPause or HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
            {
                if (k.Markt is null) { Melden(new { bereit = false, symbol = a.Symbol, name = a.Name, hinweis = "Der Kursdienst antwortet gerade nicht. In einer Minute kommt der nächste Versuch." }); return; }
            }
        }
        if (k.Markt is not { } markt) return;

        if (_platz.Length < markt.K.Length + 1) _platz = new int[markt.K.Length + 1];
        if (neu)
            for (var i = 0; i < SuchProfil.Liste.Length; i++)
            {
                var p = SuchProfil.Liste[i];
                foreach (var b in new[] { a.Profile[i].Beste, a.Profile[i].Laufend })
                {
                    foreach (var x in b) x.Note = p.Passt(x.Satz) && Bewerten(markt, p, x.Satz, d.Gebuehr) is { } note ? note : double.MinValue;
                    b.RemoveAll(x => x.Note == double.MinValue);
                    b.Sort((x, y) => y.Note.CompareTo(x.Note));
                }
                foreach (var x in a.Profile[i].Fertig) x.Note = Bewerten(markt, p, x.Satz, d.Gebuehr) ?? x.Note;
            }
        for (var n = 0; n < JeRunde && k.Wunsch is null; n++)
            for (var i = 0; i < SuchProfil.Liste.Length; i++) neu |= Probieren(a.Profile[i], markt, SuchProfil.Liste[i], d.Gebuehr);
        if (neu || k.Profile is null) Auswerten(k, a, markt, d.Gebuehr);
        Melden(new
        {
            bereit = true, jetzt = Jetzt, symbol = a.Symbol, name = a.Name, pause = Pause, jeRunde = JeRunde, startgeld = Startgeld, kurseTs = k.KurseTs,
            versuche = a.Profile.Select(p => p.Versuche).ToArray(), profile = k.Profile, kurve = k.Kurve,
            lernVon = markt.K[markt.Fenster[0].Von].Ts, lernBis = markt.K[markt.Fenster[^1].Bis].Ts, feinAb = markt.FeinAb < markt.K.Length ? markt.K[markt.FeinAb].Ts : (double?)null, zeitraeume = markt.Fenster.Length,
            jeSuche = JeSuche,
            laufend = a.Profile.Select(p => new
            {
                nr = p.Nr, anteil = p.InSuche / (double)JeSuche, bester = p.Laufend.Count > 0 ? new { text = markt.Text(p.Laufend[0].Satz), note = p.Laufend[0].Note } : null,
                zuletzt = p.Zuletzt is { } z ? new { text = markt.Text(z), note = p.ZuletztNote } : null,
            }).ToArray(),
            andere = k.A.Aktien.OrderByDescending(x => x.Zuletzt).Select(x => new { symbol = x.Symbol, name = x.Name, versuche = x.Profile.Sum(p => p.Versuche) }).ToArray(),
        });
        if (Jetzt - k.GespeichertTs > 120) Speichern(k);
    }

    private static async Task<SuchMarkt> HolenAsync(string symbol, double jetzt)
    {
        // Auf die Stunde gerundet, damit derselbe Abruf im Speicher von BoersenKurse wiedergefunden wird
        double bis = Math.Floor(jetzt / 3600) * 3600 + 7200, heute = Math.Floor(jetzt / Tag) * Tag;
        var tage = (await BoersenKurse.VerlaufAsync(symbol, heute - (SuchMarkt.LernTage + SuchMarkt.PruefTage + SuchMarkt.Vorlauf) * Tag, bis, "1d")).Kerzen;
        List<Kerze> stunden = [];
        try { stunden = (await BoersenKurse.VerlaufAsync(symbol, heute - 725 * Tag, bis, "60m")).Kerzen; }
        catch (ArgumentException) { /* Fonds ohne Stundenkurse: dann nur Tageskurse, die Seite sagt es dazu */ }
        return new SuchMarkt(tage, stunden);
    }

    /// <summary>Mittlerer Abstand zu „gleich viel Geld gehalten“ in Prozentpunkten je Zeitraum, nur aus der Lernzeit. null, wenn der Satz zu selten kauft.</summary>
    private double? Bewerten(SuchMarkt m, SuchProfil p, SuchSatz s, Func<double, double> gebuehr)
    {
        var naechste = m.Naechste(s, _platz);
        var n = m.Fenster.Length;
        Span<double> werte = stackalloc double[n];
        double imMarkt = 0, summe = 0;
        for (var i = 0; i < n; i++)
        {
            var (e, h, anteil) = m.Spielen(s, naechste, m.Fenster[i], Startgeld, gebuehr);
            werte[i] = (e - anteil * h) * 100;
            summe += werte[i];
            imMarkt += anteil;
        }
        if (imMarkt / n < p.MinImMarkt) return null;
        if (!p.Vorsicht) return summe / n;
        werte.Sort();
        summe = 0;
        foreach (var w in werte[..(n / 4)]) summe += w;
        return summe / (n / 4);
    }

    /// <summary>Ein neuer Versuch eines Profils. true, wenn sich die Bestenliste geändert hat oder eine Suche fertig ist.</summary>
    private bool Probieren(ProfilStand st, SuchMarkt m, SuchProfil p, Func<double, double> gebuehr)
    {
        var fertig = false;
        if (st.InSuche >= JeSuche)
        {
            if (st.Laufend.Count > 0) st.Fertig.Insert(0, new Ergebnis { Nr = st.Nr, Ts = Jetzt, Satz = st.Laufend[0].Satz, Note = st.Laufend[0].Note });
            if (st.Fertig.Count > Suchen) st.Fertig.RemoveAt(Suchen);
            (st.Nr, st.InSuche, st.Laufend, fertig) = (st.Nr + 1, 0, [], true);
        }
        // Die Hälfte ganz neu, die Hälfte rund um die besten dieser Suche
        var satz = st.Laufend.Count == 0 || _zufall.Next(2) == 0 ? p.Wuerfeln(_zufall) : p.Abwandeln(st.Laufend[_zufall.Next(st.Laufend.Count)].Satz, _zufall);
        st.Versuche++; st.InSuche++;
        (st.Zuletzt, st.ZuletztNote) = (satz, Bewerten(m, p, satz, gebuehr));
        if (st.ZuletztNote is not { } note) return fertig;
        Einreihen(st.Laufend, satz, note);
        var bisher = st.Beste.Count > 0 ? st.Beste[0].Note : double.MinValue;
        if (!Einreihen(st.Beste, satz, note)) return fertig;
        if (note > bisher) st.Seit = Jetzt;
        return true;
    }

    /// <summary>Nimmt den Satz in eine Bestenliste auf, wenn er gut genug ist. Je Mischung von Bedingungen bleibt nur der beste.</summary>
    private static bool Einreihen(List<Kandidat> liste, SuchSatz satz, double note)
    {
        if (liste.Count >= Beste && note <= liste[^1].Note) return false;
        var gleich = liste.FirstOrDefault(x => x.Satz.Mischung == satz.Mischung);
        if (gleich is not null && note <= gleich.Note) return false;
        if (gleich is not null) liste.Remove(gleich);
        liste.Add(new Kandidat { Satz = satz, Note = note });
        liste.Sort((a, b) => b.Note.CompareTo(a.Note));
        if (liste.Count > Beste) liste.RemoveAt(Beste);
        return true;
    }

    private static void Auswerten(Konto k, Aktie a, SuchMarkt m, Func<double, double> gebuehr)
    {
        (double Fair, int Kaeufe) Pruefen(SuchSatz s)
        {
            var buch = new List<SuchMarkt.Kauf>();
            var (e, h, anteil) = m.Spielen(s, m.Naechste(s), m.Pruefung, Startgeld, gebuehr, buch);
            return ((e - anteil * h) * 100, buch.Count);
        }
        k.Profile = [.. SuchProfil.Liste.Select((p, i) => new
        {
            name = p.Name, info = p.Info, vorsicht = p.Vorsicht, seit = a.Profile[i].Seit,
            suchen = a.Profile[i].Fertig.Select(x => Pruefen(x.Satz) is var (fair, kaeufe) ? new { nr = x.Nr, ts = x.Ts, text = m.Text(x.Satz), note = x.Note, fair, kaeufe } : null).ToArray(),
            saetze = a.Profile[i].Beste.Select(x =>
            {
                var naechste = m.Naechste(x.Satz);
                double ertrag = 0, halten = 0, fair = 0, imMarkt = 0; var besser = 0;
                foreach (var f in m.Fenster)
                {
                    var (e, h, anteil) = m.Spielen(x.Satz, naechste, f, Startgeld, gebuehr);
                    var ab = e - anteil * h;
                    ertrag += e; halten += h; fair += ab; imMarkt += anteil;
                    if (ab > 0) besser++;
                }
                var n = m.Fenster.Length / 100.0;
                var buch = new List<SuchMarkt.Kauf>();
                var (pe, ph, pa) = m.Spielen(x.Satz, naechste, m.Pruefung, Startgeld, gebuehr, buch);
                return new
                {
                    text = m.Text(x.Satz), note = x.Note, jetzt = naechste[m.K.Length - 1] == m.K.Length - 1,
                    lernen = new { ertrag = ertrag / n, halten = halten / n, fair = fair / n, imMarkt = imMarkt / n, besser = besser / n },
                    pruefen = new { ertrag = pe * 100, halten = ph * 100, fair = (pe - pa * ph) * 100, imMarkt = pa * 100, kaeufe = buch },
                };
            }).ToArray(),
        })];
        k.Kurve = m.K[m.Pruefung.Von..].Select(x => new[] { x.Ts, x.Close }).ToArray();
    }
}
