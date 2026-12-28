using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Boerse;

public sealed partial class BoersenSpiel
{
    /// <summary>Was die Depot-Prognose vom Spielstand braucht: Bestände, freies Geld, Währung und Gebühren. Für offene Orders reserviertes Geld bleibt liegen, zählt aber zum Depot.</summary>
    internal sealed record PrognoseDepot(string Nutzer, double Erstellt, string Waehrung, double Frei, double Reserviert, (string Symbol, string Name, string? Waehrung, double Menge)[] Bestand, Func<double, double> Gebuehr);

    internal async Task<List<PrognoseDepot>> PrognoseDepotsAsync()
    {
        await AlleLadenAsync();
        var aus = new List<PrognoseDepot>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var gebuehren = new BoersenStand { Settings = s.Settings };
                aus.Add(new(nutzer, s.Created, s.Settings.Currency, Math.Max(0, s.Cash - ReserviertesGeld(s)), Math.Min(s.Cash, ReserviertesGeld(s)),
                    [.. s.Positions.Values.Where(p => p.Qty > 0).Select(p => (p.Symbol, System.Text.RegularExpressions.Regex.Replace(p.Name, @"^Fonds \d+: ", ""), p.Currency, p.Qty))],
                    betrag => Gebuehr(gebuehren, betrag)));
            }
        return aus;
    }
}

/// <summary>
/// Reiter „Live KI 30 Tage Depot Prognose“ (prognose.js): Fünf Profile probieren ohne Pause Kaufsätze für das freie Geld aus und sagen damit voraus, was in
/// 30 Tagen aus dem Depot wird. Läuft immer, es gibt absichtlich keinen Schalter. Benutzt weder die Trainings noch deren Rechenplätze oder Ergebnisse.
///
/// <para><b>Gleicher Anteil:</b> Jede Runde probiert jedes Profil genau <see cref="JeRunde"/> Kaufsätze, reihum in einem einzigen Faden.</para>
///
/// <para><b>Rechnung:</b> Der heutige Bestand wird gehalten, nur das freie Geld kauft nach dem Satz dazu, verkauft wird nie. Das wird an jedem Starttag des letzten
/// Jahres über 30 Tage durchgespielt. Mitte und Spanne dieser gut 330 Verläufe sind die Prognose. Ausgesucht wird nur an Zeiträumen, die vor den letzten
/// 90 Tagen enden; an diesen 90 Tagen zeigt die Gegenprobe, was der Satz bei Kursen bringt, die er nicht kannte.</para>
///
/// <para><b>Rückblick:</b> Einmal am Tag wird die Prognose festgehalten und danach mit den echten Kursen verglichen.</para>
/// </summary>
public sealed class BoersenPrognose(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenPrognose> logger) : BackgroundService
{
    public const int JeRunde = 20;
    private const int Pause = 10, Beste = 12, HoechstensWerte = 40, HoechstensTage = 400, NeueKurse = 3600, Laenge = PrognoseMarkt.Laenge;
    /// <summary>So viel freies Geld wird beim Aussuchen mindestens angenommen, sonst fräßen feste Gebühren jeden Unterschied auf.</summary>
    private const double MindestGeld = 1000;

    public sealed class Kandidat { public PrognoseSatz Satz { get; set; } = null!; public double Note { get; set; } }
    public sealed class ProfilStand
    {
        public long Versuche { get; set; }
        public long Seit { get; set; }
        public List<Kandidat> Beste { get; set; } = [];
    }
    public sealed record Fund(long Ts, int Profil, string Text, double Note);
    public sealed record Spanne(double Tief, double Mitte, double Hoch);
    /// <summary>Eine festgehaltene Prognose. „Ist“ und „IstHalten“ sind der Stand nach den bisher vergangenen Tagen.</summary>
    public sealed class Rueckblick
    {
        public int Tag { get; set; }
        public double Wert { get; set; }
        public double Frei { get; set; }
        public double Reserviert { get; set; }
        public Dictionary<string, double> Bestand { get; set; } = [];
        public Dictionary<string, string> Waehrung { get; set; } = [];
        public PrognoseSatz[] Saetze { get; set; } = [];
        public Spanne[] Prognose { get; set; } = [];
        public Spanne Halten { get; set; } = new(0, 0, 0);
        public double[]? Ist { get; set; }
        public double IstHalten { get; set; }
        public int Vergangen { get; set; }
    }
    public sealed class Ablage
    {
        public string Nutzer { get; set; } = "";
        public double Erstellt { get; set; }
        public long Beginn { get; set; }
        public List<ProfilStand> Profile { get; set; } = [];
        public List<Fund> Funde { get; set; } = [];
        public List<Rueckblick> Rueckblicke { get; set; } = [];
    }

    /// <summary>Alles zu einem Depot, was nicht auf die Platte muss. Nur der Rechenfaden ändert es; die Seite liest nur <see cref="Antwort"/>.</summary>
    private sealed class Konto
    {
        public required Ablage A;
        public PrognoseMarkt? Markt;
        public string Schluessel = "";
        public double KurseTs, NaechsterVersuch;
        public long GespeichertTs;
        public object? Rechnung;
        public volatile object? Antwort;
        public string Hinweis = "";
        public string[] Ohne = [];
    }

    private readonly string _ordner = konfiguration["Boerse:PrognoseOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "prognose");
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Konto> _konten = new();
    private readonly Random _zufall = new();

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string Datei(string nutzer) => Path.Combine(_ordner, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)))[..24].ToLowerInvariant() + ".json");

    public object Stand(string nutzer) => _konten.TryGetValue(nutzer, out var k) && k.Antwort is { } a ? a : new { bereit = false, hinweis = k?.Hinweis is { Length: > 0 } h ? h : "Die Rechnung startet gerade." };

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), ende);
            while (true)
            {
                try { await RundeAsync(ende); }
                catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Depot-Prognose: Runde fehlgeschlagen"); }
                await Task.Delay(TimeSpan.FromSeconds(Pause), ende);
            }
        }
        catch (OperationCanceledException) { }
        foreach (var k in _konten.Values) Speichern(k);
    }

    private async Task RundeAsync(CancellationToken ende)
    {
        var depots = await spiel.PrognoseDepotsAsync();
        foreach (var weg in _konten.Keys.Except(depots.Select(d => d.Nutzer)).ToArray())
        {
            // Konto gelöscht
            _konten.TryRemove(weg, out _);
            try { File.Delete(Datei(weg)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var d in depots)
        {
            ende.ThrowIfCancellationRequested();
            var k = _konten.GetOrAdd(d.Nutzer, _ => new Konto { A = Laden(d) });
            if (k.A.Erstellt != d.Erstellt) { k.A = Neu(d); k.Markt = null; k.Antwort = null; }   // neues Spiel begonnen
            try { await KontoAsync(k, d); }
            catch (Exception ex) when (!ende.IsCancellationRequested) { logger.LogError(ex, "Depot-Prognose: ein Depot übersprungen"); }
        }
    }

    private static Ablage Neu(BoersenSpiel.PrognoseDepot d) => new() { Nutzer = d.Nutzer, Erstellt = d.Erstellt, Beginn = Jetzt, Profile = [.. PrognoseProfil.Liste.Select(_ => new ProfilStand())] };

    private Ablage Laden(BoersenSpiel.PrognoseDepot d)
    {
        try
        {
            if (File.Exists(Datei(d.Nutzer)) && JsonSerializer.Deserialize<Ablage>(File.ReadAllBytes(Datei(d.Nutzer))) is { } a
                && a.Nutzer == d.Nutzer && a.Profile.Count == PrognoseProfil.Liste.Length) return a;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { logger.LogWarning(ex, "Depot-Prognose: Datei nicht lesbar, es geht von vorn los"); }
        return Neu(d);
    }

    private void Speichern(Konto k)
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            var datei = Datei(k.A.Nutzer);
            File.WriteAllBytes(datei + ".neu", JsonSerializer.SerializeToUtf8Bytes(k.A));
            File.Move(datei + ".neu", datei, overwrite: true);
            k.GespeichertTs = Jetzt;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Depot-Prognose: Speichern fehlgeschlagen"); }
    }

    // ───────────────────────────── Rechnen ─────────────────────────────

    private async Task KontoAsync(Konto k, BoersenSpiel.PrognoseDepot d)
    {
        if (d.Bestand.Length == 0) { k.Hinweis = "Dein Depot ist leer. Sobald du etwas gekauft hast, beginnt die Prognose von selbst."; k.Antwort = null; k.Markt = null; return; }
        var neu = await MarktAsync(k, d);
        if (k.Markt is not { } m) return;

        var erlaubt = m.Symbole.Select(s => d.Bestand.Any(b => b.Symbol == s)).ToArray();
        var geld = Math.Max(d.Frei, MindestGeld);
        if (neu)
            foreach (var (p, i) in PrognoseProfil.Liste.Select((p, i) => (p, i)))
            {
                foreach (var x in k.A.Profile[i].Beste) x.Note = Bewerten(m, p, x.Satz, geld, erlaubt, d.Gebuehr) ?? double.MinValue;
                k.A.Profile[i].Beste.RemoveAll(x => x.Note == double.MinValue);
                k.A.Profile[i].Beste.Sort((a, b) => b.Note.CompareTo(a.Note));
            }
        for (var n = 0; n < JeRunde; n++)
            for (var i = 0; i < PrognoseProfil.Liste.Length; i++)
                neu |= Probieren(k, m, i, geld, erlaubt, d.Gebuehr);

        // Bestand und Geld ändern sich auch zwischen zwei Kursabfragen, etwa durch einen Kauf.
        var schluessel = string.Join('|', d.Bestand.Select(b => $"{b.Symbol}:{b.Menge:R}")) + $"|{d.Frei:0}|{d.Reserviert:0}";
        if (neu || schluessel != k.Schluessel || k.Rechnung is null)
        {
            k.Rechnung = Prognose(k, m, d, erlaubt, geld);
            k.Schluessel = schluessel;
        }
        k.Antwort = new
        {
            bereit = true, jetzt = Jetzt, beginn = k.A.Beginn, kurseTs = k.KurseTs, waehrung = d.Waehrung, pause = Pause, jeRunde = JeRunde, ohne = k.Ohne,
            versuche = k.A.Profile.Select(x => x.Versuche).ToArray(), rechnung = k.Rechnung,
            funde = k.A.Funde.AsEnumerable().Reverse().Take(12).ToArray(),
        };
        if (Jetzt - k.GespeichertTs > 300) Speichern(k);
    }

    /// <summary>Holt die Tageskurse neu, wenn eine Stunde vorbei ist oder ein Wert dazukam. true = es gibt neue Kurse.</summary>
    private async Task<bool> MarktAsync(Konto k, BoersenSpiel.PrognoseDepot d)
    {
        var jetzt = BoersenKurse.Jetzt();
        var waehrung = new Dictionary<string, string>();
        foreach (var r in k.A.Rueckblicke.Where(r => r.Vergangen < Laenge)) foreach (var (s, w) in r.Waehrung) waehrung[s] = w;
        foreach (var b in d.Bestand) waehrung[b.Symbol] = b.Waehrung ?? d.Waehrung;
        // Eigene Werte zuerst, dann die aus noch offenen Rückblicken
        var symbole = d.Bestand.Select(b => b.Symbol).Concat(waehrung.Keys).Distinct().Take(HoechstensWerte).ToArray();
        var fehlt = k.Markt is null || symbole.Except(k.Markt.Symbole).Except(k.Ohne).Any();
        if (jetzt < k.NaechsterVersuch || !fehlt && jetzt - k.KurseTs < NeueKurse) return false;
        k.NaechsterVersuch = jetzt + 120;

        var heute = (int)Math.Floor(jetzt / 86400);
        double von = (heute - PrognoseMarkt.Tage) * 86400.0, bis = (heute + 1) * 86400.0;
        var werte = new List<(string, IReadOnlyList<Kerze>, IReadOnlyList<Kerze>?)>();
        var ohne = new List<string>();
        var fx = new Dictionary<string, IReadOnlyList<Kerze>>();
        foreach (var s in symbole)
            try
            {
                IReadOnlyList<Kerze>? kurs = null;
                if (waehrung[s] != d.Waehrung && !fx.TryGetValue(waehrung[s], out kurs))
                    fx[waehrung[s]] = kurs = (await BoersenKurse.VerlaufAsync($"{waehrung[s]}{d.Waehrung}=X", von, bis, "1d")).Kerzen;
                var kerzen = (await BoersenKurse.VerlaufAsync(s, von, bis, "1d")).Kerzen;
                if (kerzen.Count < 2) ohne.Add(s); else werte.Add((s, kerzen, kurs));
            }
            catch (ArgumentException) { ohne.Add(s); }
            catch (Exception ex) when (ex is KursdienstPause or HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
            {
                k.Hinweis = "Der Kursdienst antwortet gerade nicht. In zwei Minuten kommt der nächste Versuch.";
                return false;   // bis dahin mit den alten Kursen weiter
            }
        if (werte.Count == 0) { k.Hinweis = "Für die Werte in deinem Depot gibt es keine Tageskurse."; k.Ohne = [.. ohne]; return false; }
        k.Markt = PrognoseMarkt.Bauen(werte, heute);
        (k.KurseTs, k.Ohne, k.Hinweis) = (jetzt, [.. ohne], "");
        return true;
    }

    /// <summary>
    /// Die Note eines Satzes in Prozent des freien Geldes, nur aus den Zeiträumen vor der Gegenprobe. null, wenn er zu selten kauft:
    /// Sonst gewänne in einem fallenden Jahr immer der Satz, der nie zutrifft.
    /// </summary>
    private static double? Bewerten(PrognoseMarkt m, PrognoseProfil p, PrognoseSatz s, double geld, bool[] erlaubt, Func<double, double> gebuehr)
    {
        var signal = m.Signale(s);
        var n = m.LernBis - m.Ab + 1;
        var werte = new double[n];
        double imMarkt = 0;
        for (var i = 0; i < n; i++)
        {
            var (e, anteil) = m.Spielen(s, signal, m.Ab + i, Laenge, geld, erlaubt, gebuehr);
            werte[i] = (e / geld - 1) * 100;
            imMarkt += anteil;
        }
        if (imMarkt / n < p.MinImMarkt) return null;
        if (!p.Vorsicht) return werte.Average();
        Array.Sort(werte);
        return werte.Take(Math.Max(1, n / 4)).Average();
    }

    /// <summary>Ein neuer Versuch eines Profils. true, wenn er der neue Beste ist.</summary>
    private bool Probieren(Konto k, PrognoseMarkt m, int i, double geld, bool[] erlaubt, Func<double, double> gebuehr)
    {
        var (p, st) = (PrognoseProfil.Liste[i], k.A.Profile[i]);
        // Die Hälfte ganz neu, die Hälfte rund um die bisher besten
        var satz = st.Beste.Count == 0 || _zufall.Next(2) == 0 ? p.Wuerfeln(_zufall) : p.Abwandeln(st.Beste[_zufall.Next(st.Beste.Count)].Satz, _zufall);
        st.Versuche++;
        if (st.Beste.Any(x => x.Satz == satz) || Bewerten(m, p, satz, geld, erlaubt, gebuehr) is not { } note) return false;
        if (st.Beste.Count >= Beste && note <= st.Beste[^1].Note) return false;
        var sieg = st.Beste.Count == 0 || note > st.Beste[0].Note;
        st.Beste.Add(new Kandidat { Satz = satz, Note = note });
        st.Beste.Sort((a, b) => b.Note.CompareTo(a.Note));
        if (st.Beste.Count > Beste) st.Beste.RemoveAt(Beste);
        if (!sieg) return false;
        st.Seit = Jetzt;
        k.A.Funde.Add(new(Jetzt, i, satz.Text, note));
        if (k.A.Funde.Count > 60) k.A.Funde.RemoveRange(0, k.A.Funde.Count - 60);
        return true;
    }

    private static double Teil(double[] sortiert, double q) => sortiert[(int)Math.Round((sortiert.Length - 1) * q)];

    /// <summary>Je Tag Tief, Mitte und Hoch über alle Starttage. Zwischen Tief und Hoch lagen acht von zehn Verläufen.</summary>
    private static double[][] Baender(double[][] wege)
    {
        var aus = new double[Laenge + 1][];
        var spalte = new double[wege.Length];
        for (var d = 0; d <= Laenge; d++)
        {
            for (var i = 0; i < wege.Length; i++) spalte[i] = wege[i][d];
            Array.Sort(spalte);
            aus[d] = [Math.Round(Teil(spalte, 0.1), 2), Math.Round(Teil(spalte, 0.5), 2), Math.Round(Teil(spalte, 0.9), 2)];
        }
        return aus;
    }

    private object Prognose(Konto k, PrognoseMarkt m, BoersenSpiel.PrognoseDepot d, bool[] erlaubt, double geld)
    {
        var werte = new double[m.Symbole.Length];
        for (var j = 0; j < werte.Length; j++)
            if (d.Bestand.FirstOrDefault(b => b.Symbol == m.Symbole[j]) is { Symbol: not null } b && !double.IsNaN(m.Kurs[j][m.Letzter])) werte[j] = b.Menge * m.Kurs[j][m.Letzter];
        var n = m.Bis - m.Ab + 1;
        var halten = new double[n][];
        for (var i = 0; i < n; i++) halten[i] = [.. Enumerable.Range(0, Laenge + 1).Select(t => m.Bestand(werte, m.Ab + i, t) + d.Reserviert)];
        var haltenBand = Baender([.. halten.Select(w => w.Select(x => x + d.Frei).ToArray())]);

        var profile = new List<object>();
        var ende = new List<Spanne>();
        var weg = new double[Laenge + 1];
        for (var i = 0; i < PrognoseProfil.Liste.Length; i++)
        {
            var (p, st) = (PrognoseProfil.Liste[i], k.A.Profile[i]);
            if (st.Beste.Count == 0) { profile.Add(new { id = p.Id, name = p.Name, info = p.Info }); continue; }
            var satz = st.Beste[0].Satz;
            var signal = m.Signale(satz);
            var wege = new double[n][];
            double probe = 0, sofort = 0, imMarkt = 0;
            var proben = 0;
            for (var s = 0; s < n; s++)
            {
                wege[s] = [.. halten[s]];
                var start = m.Ab + s;
                if (d.Frei > 0)
                {
                    m.Spielen(satz, signal, start, Laenge, d.Frei, erlaubt, d.Gebuehr, weg);
                    for (var t = 0; t <= Laenge; t++) wege[s][t] += weg[t];
                }
                if (start < m.ProbeAb) continue;
                var (e, anteil) = m.Spielen(satz, signal, start, Laenge, geld, erlaubt, d.Gebuehr);
                probe += (e / geld - 1) * 100; imMarkt += anteil * 100; sofort += m.SofortGekauft(erlaubt, start) * 100;
                proben++;
            }
            var band = Baender(wege);
            ende.Add(new(band[^1][0], band[^1][1], band[^1][2]));
            profile.Add(new
            {
                id = p.Id, name = p.Name, info = p.Info, satz = satz.Text, seit = st.Seit, note = st.Beste[0].Note, vorsicht = p.Vorsicht, band,
                probe = probe / proben, sofort = sofort / proben, imMarkt = imMarkt / proben,
                heute = m.Symbole.Where((_, j) => erlaubt[j] && signal[j][m.Letzter]).ToArray(),
            });
        }

        Rueckblicke(k, m, d, werte, ende, haltenBand);
        return new
        {
            tag = m.Heute, wert = werte.Sum() + d.Frei + d.Reserviert, frei = d.Frei, reserviert = d.Reserviert,
            // Der heutige Bestand zurückgerechnet: Der echte Verlauf springt bei jeder Einzahlung.
            zurueck = Enumerable.Range(0, Laenge + 1).Select(t => Math.Round(m.Bestand(werte, m.Letzter, t - Laenge) + d.Frei + d.Reserviert, 2)).ToArray(), halten = haltenBand, profile, starttage = n,
            werte = m.Symbole.Select((s, j) => (s, j)).Where(x => werte[x.j] > 0).Select(x =>
            {
                var r = Enumerable.Range(m.Ab, n).Where(s => !double.IsNaN(m.Kurs[x.j][s])).Select(s => (m.Kurs[x.j][s + Laenge] / m.Kurs[x.j][s] - 1) * 100).Order().ToArray();
                return new { symbol = x.s, wert = werte[x.j], tief = r.Length > 60 ? Teil(r, 0.1) : (double?)null, mitte = r.Length > 60 ? Teil(r, 0.5) : (double?)null, hoch = r.Length > 60 ? Teil(r, 0.9) : (double?)null };
            }).ToArray(),
            rueckblicke = k.A.Rueckblicke.AsEnumerable().Reverse().Select(r => new { r.Tag, r.Wert, r.Prognose, r.Halten, r.Ist, r.IstHalten, r.Vergangen }).ToArray(),
        };
    }

    /// <summary>Hält einmal am Tag die Prognose fest und rechnet die noch offenen mit den echten Kursen bis heute nach.</summary>
    private void Rueckblicke(Konto k, PrognoseMarkt m, BoersenSpiel.PrognoseDepot d, double[] werte, List<Spanne> ende, double[][] halten)
    {
        var liste = k.A.Rueckblicke;
        if (ende.Count == PrognoseProfil.Liste.Length && k.A.Profile.All(p => p.Versuche >= 500) && (liste.Count == 0 || liste[^1].Tag < m.Heute))
        {
            liste.Add(new Rueckblick
            {
                Tag = m.Heute, Wert = werte.Sum() + d.Frei + d.Reserviert, Frei = d.Frei, Reserviert = d.Reserviert, Bestand = m.Symbole.Select((s, j) => (s, j)).Where(x => werte[x.j] > 0).ToDictionary(x => x.s, x => werte[x.j]),
                Waehrung = d.Bestand.ToDictionary(b => b.Symbol, b => b.Waehrung ?? d.Waehrung), Saetze = [.. k.A.Profile.Select(p => p.Beste[0].Satz)], Prognose = [.. ende],
                Halten = new(halten[^1][0], halten[^1][1], halten[^1][2]),
            });
            if (liste.Count > HoechstensTage) liste.RemoveRange(0, liste.Count - HoechstensTage);
            Speichern(k);
        }
        foreach (var r in liste.Where(r => r.Vergangen < Laenge && r.Tag < m.Heute && m.Heute - r.Tag <= PrognoseMarkt.Jahr))
        {
            // Fehlen für einen damaligen Wert die Kurse, wäre der Vergleich falsch.
            if (r.Bestand.Keys.Except(m.Symbole).Any()) continue;
            var damals = m.Symbole.Select(s => r.Bestand.GetValueOrDefault(s)).ToArray();
            var (start, tage) = (m.Letzter - (m.Heute - r.Tag), Math.Min(Laenge, m.Heute - r.Tag));
            var darf = damals.Select(x => x > 0).ToArray();
            var bestand = m.Bestand(damals, start, tage) + r.Reserviert;
            r.Ist = [.. r.Saetze.Select(s => bestand + (r.Frei > 0 ? m.Spielen(s, m.Signale(s), start, tage, r.Frei, darf, d.Gebuehr).Ende : 0))];
            r.IstHalten = bestand + r.Frei;
            r.Vergangen = tage;
        }
    }
}
