using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Ein Satz: „Kaufen (oder verkaufen), wenn …“. Die Zahl ist ein runder Prozentwert, bei „serieab“ und „serieauf“ die Zahl der Tage in Folge.
/// „gewinn“, „verlust“ (gegen den eigenen Kaufpreis) und „dauer“ (Tage seit dem ersten Kauf) gibt es nur beim Verkaufen.</summary>
public sealed record SuchBedingung(string Art, double Zahl, int Tage);

/// <summary>Ein Versuch der Dauersuche: drei Kaufsätze und drei Verkaufssätze. Treffen mindestens <c>KaufAb</c> der Kaufsätze zu, wird gekauft, bei
/// <c>VerkaufAb</c> der Verkaufssätze alles verkauft (1 = einer genügt, 3 = alle drei); Verkaufen geht vor.
/// Hat nichts mit den Kaufsätzen des Trainings zu tun (BoersenKaufSatz).</summary>
public sealed record SuchPaket(SuchBedingung[] Kauf, SuchBedingung[] Verkauf, double Teil, double Pause, int KaufAb = 1, int VerkaufAb = 1);

/// <summary>
/// Ein Profil der Dauersuche: welche Kaufsätze es mischen darf, wie viel es je Kauf ausgibt und wonach es das beste Paket aussucht. Verkaufen dürfen alle gleich.
/// <para><b>Absichtlich kurz:</b> immer genau drei Kauf- und drei Verkaufssätze mit je einer Bedingung (Wunsch vom 29.12.2026). Die Zahlen sind auf Wunsch fein gestuft: halbe Prozent bis 10, dann ganze. Vorher gab es viele
/// einzelne Sätze, davor krumme Zahlen mit bis zu drei Bedingungen; die passten nur zu wenigen alten Tagen.</para>
/// </summary>
internal sealed record SuchProfil(string Name, string Info, string[] Kern, double[] Teile, double MinImMarkt, bool Vorsicht)
{
    public const int JeSeite = 3;
    private static readonly string[] Alle = ["fall", "stieg", "unter", "ueber", "hoch", "tief", "ausbruch", "boden", "serieab", "serieauf"];
    private static readonly string[] Raus = ["gewinn", "verlust", "dauer", "fall", "stieg", "unter", "ueber", "hoch", "ausbruch", "boden"];
    private static readonly double[] Mittel = [0.1, 0.15, 0.2, 0.25, 0.3, 0.35, 0.4, 0.45, 0.5];
    public static readonly SuchProfil[] Liste =
    [
        new("Vorsichtig", "Kleine Käufe. Es zählt das schlechteste Viertel aller Zeiträume.", Alle, [0.05, 0.1, 0.15, 0.2], 0.1, true),
        new("Rücksetzer", "Kauft nur, wenn der Kurs gefallen ist.", ["fall", "unter", "hoch", "boden", "serieab"], Mittel, 0.15, false),
        new("Ausgewogen", "Darf alles mischen, mit mittleren Beträgen.", Alle, [0.15, 0.2, 0.25, 0.3, 0.35], 0.2, false),
        new("Trend", "Kauft nur, wenn der Kurs steigt.", ["stieg", "ueber", "tief", "ausbruch", "serieauf"], Mittel, 0.15, false),
        new("Mutig", "Große Käufe, das Geld ist schnell angelegt.", Alle, [0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1], 0.3, false),
    ];
    private static readonly double[] Pausen = [1, 2, 3, 4, 5, 6, 7, 10, 14, 21];
    private static readonly double[] Prozente = [.. Enumerable.Range(1, 20).Select(x => x / 2.0), .. Enumerable.Range(11, 30).Select(x => (double)x), 45, 50, 55, 60];
    /// <summary>„Vom Hoch aus einem Tag“ oder „Schnitt aus drei Tagen“ sagt nichts: Diese Arten gibt es erst ab fünf Tagen.</summary>
    private static readonly int[] Lang = [.. SuchMarkt.TageListe.Where(t => t >= 5)];
    /// <summary>Je Art alle feinen Stufen und die wenigen groben, mit denen zuerst gesucht wird.</summary>
    private sealed record Stufen(double[] Zahlen, int[] Tage, double[] GrobZahlen, int[] GrobTage);
    private static readonly double[] GrobProzente = [3, 5, 10, 15, 20, 30];
    private static readonly int[] GrobTage = [1, 3, 7, 14, 30, 50, 100, 200, 365], GrobLang = [7, 14, 30, 50, 100, 200, 365];
    private static readonly Dictionary<string, Stufen> Auswahl = Alle.Union(Raus).ToDictionary(a => a, a => a switch
    {
        "serieab" or "serieauf" => new Stufen([2, 3, 4, 5, 6, 7], [1], [2, 3, 4, 5], [1]),
        "gewinn" or "verlust" => new Stufen(Prozente, [1], GrobProzente, [1]),
        "dauer" => new Stufen([0], [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 25, 30, 35, 40, 45], [0], [7, 14, 30]),
        "ausbruch" or "boden" => new Stufen([0], Lang, [0], GrobLang),
        "unter" or "ueber" => new Stufen([0, .. Prozente.Where(x => x <= 30)], Lang, [0, 5, 10], GrobLang),
        "fall" or "stieg" => new Stufen(Prozente, SuchMarkt.TageListe, GrobProzente, GrobTage),
        _ => new Stufen(Prozente, Lang, GrobProzente, GrobLang),
    });

    /// <summary>Drei und drei, jede Art nur einmal: Ein Paket, das bei derselben Sache kauft und verkauft, widerspräche sich.</summary>
    public bool Passt(SuchPaket s) => s.Kauf.Length == JeSeite && s.Verkauf.Length == JeSeite && s.Kauf.All(b => Kern.Contains(b.Art)) && s.Kauf.Concat(s.Verkauf).DistinctBy(b => b.Art).Count() == 2 * JeSeite;

    public SuchPaket Wuerfeln(Random z)
    {
        var kauf = Kern.ToArray();
        z.Shuffle(kauf);
        var raus = Raus.Where(a => !kauf.AsSpan(0, JeSeite).Contains(a)).ToArray();
        z.Shuffle(raus);
        return new([.. kauf.Take(JeSeite).Select(a => Eine(a, z))], [.. raus.Take(JeSeite).Select(a => Eine(a, z))], Teile[z.Next(Teile.Length)], Pausen[z.Next(Pausen.Length)], Regel(z), Regel(z));
    }
    /// <summary>Meist genügt ein Satz: Müssten alle drei zutreffen, würde fast nie gehandelt.</summary>
    private static int Regel(Random z) => z.Next(6) switch { < 4 => 1, 4 => 2, _ => 3 };

    /// <summary>Die Stellen eines Pakets: 0–2 Kaufsätze, 3–5 Verkaufssätze, 6 Betrag je Kauf, 7 Pause, 8 und 9 wie viele Kauf- und Verkaufssätze zutreffen müssen,
    /// 10 zwei Sätze zugleich.</summary>
    public const int Betrag = 2 * JeSeite, PauseStelle = Betrag + 1, KaufRegel = Betrag + 2, VerkaufRegel = Betrag + 3, Paar = Betrag + 4;

    /// <summary>Ein Durchgang der Reihe nach: erst jede Stelle mit groben Stufen und allen Arten von Sätzen, dann jeder Satz fein, dann alle Paare von Sätzen zugleich.</summary>
    public static readonly (int Stelle, bool Fein, int A, int B)[] Ablauf =
    [
        .. Enumerable.Range(0, Paar).Select(i => (i, false, 0, 0)),
        .. Enumerable.Range(0, 2 * JeSeite).Select(i => (i, true, 0, 0)),
        .. Enumerable.Range(0, 2 * JeSeite).SelectMany(a => Enumerable.Range(a + 1, 2 * JeSeite - a - 1).Select(b => (Paar, true, a, b))),
    ];

    /// <summary>Alle Abwandlungen eines Schritts im <see cref="Ablauf"/>, der Reihe nach.</summary>
    public List<SuchPaket> Reihe(SuchPaket s, int schritt)
    {
        var (stelle, fein, a, b) = Ablauf[schritt];
        switch (stelle)
        {
            case Betrag: return [.. Teile.Where(t => t != s.Teil).Select(t => s with { Teil = t })];
            case PauseStelle: return [.. Pausen.Where(x => x != s.Pause).Select(x => s with { Pause = x })];
            case KaufRegel: return [.. Enumerable.Range(1, JeSeite).Where(x => x != s.KaufAb).Select(x => s with { KaufAb = x })];
            case VerkaufRegel: return [.. Enumerable.Range(1, JeSeite).Where(x => x != s.VerkaufAb).Select(x => s with { VerkaufAb = x })];
            case Paar: return [.. Nahe(Satz(s, a), NahPaar).SelectMany(x => Nahe(Satz(s, b), NahPaar).Select(y => Mit(Mit(s, a, x), b, y)))];
        }
        var alt = Satz(s, stelle);
        if (fein) return [.. Nahe(alt, NahFein, true).Select(x => Mit(s, stelle, x))];
        var belegt = s.Kauf.Concat(s.Verkauf).Select(x => x.Art).ToHashSet();
        var aus = new List<SuchPaket>();
        foreach (var art in (stelle < JeSeite ? Kern : Raus).Where(x => !belegt.Contains(x)).Prepend(alt.Art))
            foreach (var zahl in Auswahl[art].GrobZahlen)
                foreach (var tage in Auswahl[art].GrobTage)
                    if (new SuchBedingung(art, zahl, tage) is var neu && neu != alt) aus.Add(Mit(s, stelle, neu));
        return aus;
    }

    private static readonly int[] NahFein = [-4, -3, -2, -1, 0, 1, 2, 3, 4], NahPaar = [-3, -1, 1, 3];
    /// <summary>Derselbe Satz einige feine Stufen daneben. <paramref name="schraeg"/>: Zahl und Tage auch zusammen verändert, sonst immer nur eines.</summary>
    private static IEnumerable<SuchBedingung> Nahe(SuchBedingung b, int[] weit, bool schraeg = false)
    {
        var x = Auswahl[b.Art];
        var (z, t) = (Array.IndexOf(x.Zahlen, b.Zahl), Array.IndexOf(x.Tage, b.Tage));
        bool Da(int i, int n) => i >= 0 && i < n;
        if (schraeg)
        {
            foreach (var i in weit) foreach (var j in weit)
                if ((i, j) != (0, 0) && Da(z + i, x.Zahlen.Length) && Da(t + j, x.Tage.Length)) yield return b with { Zahl = x.Zahlen[z + i], Tage = x.Tage[t + j] };
            yield break;
        }
        foreach (var i in weit) if (Da(z + i, x.Zahlen.Length)) yield return b with { Zahl = x.Zahlen[z + i] };
        foreach (var j in weit) if (Da(t + j, x.Tage.Length)) yield return b with { Tage = x.Tage[t + j] };
    }
    /// <summary>Derselbe Satz deutlich daneben, für die Tabelle auf der Seite: Eine einzige feine Stufe änderte fast nie etwas.</summary>
    public static IEnumerable<SuchBedingung> Daneben(SuchBedingung b) => Nahe(b, b.Art is "serieab" or "serieauf" ? [-1, 1] : [-3, 3]);

    public static SuchBedingung Satz(SuchPaket s, int stelle) => stelle < JeSeite ? s.Kauf[stelle] : s.Verkauf[stelle - JeSeite];

    public static SuchPaket Mit(SuchPaket s, int stelle, SuchBedingung neu)
    {
        SuchBedingung[] seite = [.. (stelle < JeSeite ? s.Kauf : s.Verkauf)];
        seite[stelle % JeSeite] = neu;
        return stelle < JeSeite ? s with { Kauf = seite } : s with { Verkauf = seite };
    }

    /// <summary>Ein Sprung weg von einem guten Paket: zwei Sätze ausgetauscht. Von dort aus wird wieder der Reihe nach verbessert.</summary>
    public SuchPaket Springen(SuchPaket s, Random z)
    {
        for (var n = 0; n < 2; n++)
            if (Reihe(s, z.Next(Betrag)) is { Count: > 0 } r) s = r[z.Next(r.Count)];
        return s;
    }

    private static SuchBedingung Eine(string art, Random z) => Auswahl[art] is var x ? new(art, x.Zahlen[z.Next(x.Zahlen.Length)], x.Tage[z.Next(x.Tage.Length)]) : null!;
}

/// <summary>
/// Die Kurse einer Aktie, mit allem, was die Bedingungen brauchen, einmal vorgerechnet. Ältere Kerzen sind Tage, die der letzten rund zwei Jahre vier Stunden:
/// Weiter zurück liefert der Kursdienst keine Stundenkurse. Alle Zeitangaben zählen deshalb in Tagen und nie in Kerzen.
/// </summary>
internal sealed class SuchMarkt
{
    private const double Tag = 86400;
    /// <summary>Die letzten zwei Monate. Kein Zeitraum, nach dem ausgesucht wird, reicht hinein. Auch jeder Zeitraum beim Lernen ist so lang.</summary>
    public const int PruefTage = 61;
    public const int LernTage = 3652, Vorlauf = 370;
    /// <summary>Alle sieben Tage beginnt beim Lernen ein neuer Zeitraum.</summary>
    private const int Schritt = 7;
    public static readonly int[] TageListe = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 22, 25, 30, 35, 40, 45, 50, 60, 70, 80, 90, 100, 120, 150, 175, 200, 250, 300, 365];

    public Kerze[] K { get; }
    public int FeinAb { get; }
    /// <summary>Anfang und Ende der Zeiträume, aus denen gelernt wird.</summary>
    public (int Von, int Bis)[] Fenster { get; }
    public (int Von, int Bis) Pruefung { get; }
    /// <summary>Zeit, Eröffnung und Schluss noch einmal dicht hintereinander: Das Spielen liest sie millionenfach.</summary>
    private readonly double[] _ts, _auf, _zu;
    /// <summary>Tage in Folge gefallen (negativ) oder gestiegen, je Kerze.</summary>
    private readonly int[] _serie;
    private readonly int[][] _ab;
    private readonly double[][] _schnitt, _hoch, _tief;

    public SuchMarkt(IReadOnlyList<Kerze> tage, IReadOnlyList<Kerze> stunden)
    {
        var fein = Vierstunden(stunden);
        // An dem Tag, an dem die Stundenkurse beginnen, wäre der Tageskurs doppelt.
        var grenze = fein.Count > 0 ? Math.Floor(fein[0].Ts / Tag) * Tag : double.MaxValue;
        var grob = tage.Where(k => k.Close > 0 && k.Open > 0 && k.Ts < grenze).OrderBy(k => k.Ts).ToArray();
        K = [.. grob, .. fein];
        FeinAb = grob.Length;
        (_ts, _auf, _zu) = ([.. K.Select(k => k.Ts)], [.. K.Select(k => k.Open)], [.. K.Select(k => k.Close)]);
        var n = K.Length;
        var summe = new double[n + 1];
        for (var i = 0; i < n; i++) summe[i + 1] = summe[i] + K[i].Close;
        _serie = new int[n];
        for (int i = 0, vortag = -1; i < n; i++)
        {
            // Gezählt werden Tage und nicht Kerzen: Sonst hieße „dreimal gefallen“ früher drei Tage und heute zwölf Stunden. Der laufende Tag zählt mit seinem jetzigen Stand.
            if (i > 0 && Math.Floor(K[i].Ts / Tag) != Math.Floor(K[i - 1].Ts / Tag)) vortag = i - 1;
            if (vortag < 0) continue;
            var (richtung, davor) = (K[i].Close.CompareTo(K[vortag].Close), _serie[vortag]);
            _serie[i] = richtung == 0 ? 0 : Math.Sign(davor) == richtung ? davor + richtung : richtung;
        }
        var m = TageListe.Length;
        (_ab, _schnitt, _hoch, _tief) = (new int[m][], new double[m][], new double[m][], new double[m][]);
        for (var t = 0; t < m; t++)
        {
            var (ab, schnitt, hoch, tief) = (new int[n], new double[n], new double[n], new double[n]);
            var (h, l) = (new LinkedList<int>(), new LinkedList<int>());
            for (int i = 0, a = -1; i < n; i++)
            {
                while (a + 1 < i && K[a + 1].Ts <= K[i].Ts - TageListe[t] * Tag) a++;
                while (h.Last is { } x && K[x.Value].Close <= K[i].Close) h.RemoveLast();
                while (l.Last is { } y && K[y.Value].Close >= K[i].Close) l.RemoveLast();
                h.AddLast(i); l.AddLast(i);
                while (h.First!.Value < a) h.RemoveFirst();
                while (l.First!.Value < a) l.RemoveFirst();
                ab[i] = a;
                // Ohne Kurse so weit zurück gibt es keinen Wert: Jeder Vergleich mit NaN ist falsch.
                var fehlt = a < 0;
                schnitt[i] = fehlt ? double.NaN : (summe[i + 1] - summe[a + 1]) / (i - a);
                hoch[i] = fehlt ? double.NaN : K[h.First.Value].Close;
                tief[i] = fehlt ? double.NaN : K[l.First.Value].Close;
            }
            (_ab[t], _schnitt[t], _hoch[t], _tief[t]) = (ab, schnitt, hoch, tief);
        }

        if (n == 0) { Fenster = []; return; }
        var ende = K[^1].Ts - PruefTage * Tag;
        Pruefung = (Bei(ende), n - 1);
        var f = new List<(int, int)>();
        for (var b = ende; b - PruefTage * Tag >= ende - LernTage * Tag; b -= Schritt * Tag)
        {
            var (von, bis) = (Bei(b - PruefTage * Tag), Bei(b));
            if (von < 0 || K[von].Ts - K[0].Ts < 90 * Tag) break;
            if (bis - von >= 20) f.Add((von, bis));
        }
        f.Reverse();
        Fenster = [.. f];
    }

    /// <summary>Die letzte Kerze, die zu dieser Zeit schon da war; −1, wenn es keine gab.</summary>
    private int Bei(double ts)
    {
        int a = 0, b = K.Length;
        while (a < b) { var m = (a + b) / 2; if (K[m].Ts <= ts) a = m + 1; else b = m; }
        return a - 1;
    }

    private static List<Kerze> Vierstunden(IReadOnlyList<Kerze> stunden)
    {
        var aus = new List<Kerze>();
        foreach (var k in stunden.Where(k => k.Close > 0 && k.Open > 0).OrderBy(k => k.Ts))
        {
            var block = Math.Floor(k.Ts / 14400);
            if (aus.Count > 0 && Math.Floor(aus[^1].Ts / 14400) == block)
                aus[^1] = aus[^1] with { High = Math.Max(aus[^1].High, k.High), Low = Math.Min(aus[^1].Low, k.Low), Close = k.Close };
            else aus.Add(k);
        }
        return aus;
    }

    /// <summary>Wo ein Satz zutrifft, je Kerze ein Bit und nur aus Kursen bis zu ihr. Jeder Satz wird nur einmal gerechnet; als Bits passen auch zehntausend davon
    /// in wenige Megabyte. null bei „gewinn“, „verlust“ und „dauer“: Die hängen am eigenen Kauf.</summary>
    public ulong[]? Trifft(SuchBedingung b) => b.Art is "gewinn" or "verlust" or "dauer" ? null : _trifft.GetOrAdd(b, Rechnen);
    private readonly ConcurrentDictionary<SuchBedingung, ulong[]> _trifft = new();
    private ulong[] Rechnen(SuchBedingung b)
    {
        var ja = new ulong[(K.Length + 63) / 64];
        var t = Array.IndexOf(TageListe, b.Tage);
        var (ab, schnitt, hoch, tief, f, tage) = (_ab[t], _schnitt[t], _hoch[t], _tief[t], b.Zahl / 100, (int)b.Zahl);
        for (var i = 0; i < K.Length; i++)
        {
            var c = _zu[i];
            if (b.Art switch
            {
                "fall" => ab[i] >= 0 && c <= _zu[ab[i]] * (1 - f),
                "stieg" => ab[i] >= 0 && c >= _zu[ab[i]] * (1 + f),
                "unter" => c <= schnitt[i] * (1 - f),
                "ueber" => c >= schnitt[i] * (1 + f),
                "hoch" => c <= hoch[i] * (1 - f),
                "tief" => c >= tief[i] * (1 + f),
                "ausbruch" => c >= hoch[i],
                "boden" => c <= tief[i],
                "serieab" => _serie[i] <= -tage,
                "serieauf" => _serie[i] >= tage,
                _ => throw new ArgumentException(b.Art),
            }) ja[i >> 6] |= 1UL << (i & 63);
        }
        return ja;
    }
    public static bool Bit(ulong[] b, int i) => (b[i >> 6] >> (i & 63) & 1) != 0;
    /// <summary>Das nächste gesetzte Bit ab hier; <see cref="int.MaxValue"/>, wenn keines mehr kommt.</summary>
    private static int Naechstes(ulong[] b, int i)
    {
        var w = i >> 6;
        if (w >= b.Length) return int.MaxValue;
        var x = b[w] & (ulong.MaxValue << (i & 63));
        while (x == 0) { if (++w >= b.Length) return int.MaxValue; x = b[w]; }
        return (w << 6) + BitOperations.TrailingZeroCount(x);
    }

    /// <summary>Ein Paket, fertig zum Spielen.</summary>
    public sealed class Plan(int n)
    {
        public SuchPaket P = null!;
        /// <summary>Raus[k]: Hier treffen mindestens k Verkaufssätze zu, die nur am Kurs hängen (k = 1 bis 3).</summary>
        public readonly ulong[][] Raus = [[], new ulong[(n + 63) / 64], new ulong[(n + 63) / 64], new ulong[(n + 63) / 64]];
        /// <summary>Gekauft wird nur, wenn nicht zugleich verkauft würde: Sonst ginge es sofort wieder hinaus.</summary>
        public readonly ulong[] Rein = new ulong[(n + 63) / 64];
        public ulong[][] Kauf = [];
        public ulong[]?[] Verkauf = [];
        public double Gewinn, Verlust, Dauer;
        public bool AmKauf;
    }
    private static readonly ulong[] Leer = new ulong[1024];
    public Plan Planen(SuchPaket p, Plan? platz = null)
    {
        var x = platz is { } alt && alt.Rein.Length == (K.Length + 63) / 64 ? alt : new Plan(K.Length);
        (x.P, x.Kauf, x.Verkauf) = (p, [.. p.Kauf.Select(b => Trifft(b)!)], [.. p.Verkauf.Select(Trifft)]);
        (x.Gewinn, x.Verlust, x.Dauer) = (double.MaxValue, double.MaxValue, double.MaxValue);
        foreach (var b in p.Verkauf)
            if (b.Art == "gewinn") x.Gewinn = b.Zahl / 100; else if (b.Art == "verlust") x.Verlust = b.Zahl / 100; else if (b.Art == "dauer") x.Dauer = b.Tage * Tag;
        x.AmKauf = x.Verkauf.Any(v => v is null);
        var (ka, kb, kc) = (x.Kauf[0], x.Kauf[1], x.Kauf[2]);
        var (va, vb, vc) = (x.Verkauf[0] ?? Leer, x.Verkauf[1] ?? Leer, x.Verkauf[2] ?? Leer);
        for (var i = 0; i < x.Rein.Length; i++)
        {
            var (a, b, c) = (va[i], vb[i], vc[i]);
            (x.Raus[1][i], x.Raus[2][i], x.Raus[3][i]) = (a | b | c, a & b | a & c | b & c, a & b & c);
            (a, b, c) = (ka[i], kb[i], kc[i]);
            x.Rein[i] = (p.KaufAb == 1 ? a | b | c : p.KaufAb == 2 ? a & b | a & c | b & c : a & b & c) & ~x.Raus[p.VerkaufAb][i];
        }
        return x;
    }

    /// <summary>Ein Kauf oder Verkauf. Saetze = Nummern der Sätze, die ihn ausgelöst haben; genügt einer, dann nur der erste.</summary>
    public sealed record Handel(double Ts, double Kurs, double Betrag, bool Kauf, int[] Saetze);

    /// <summary>
    /// Ein Zeitraum mit Startgeld: Treffen genug Sätze am Ende einer Kerze zu, wird zur Eröffnung der <b>nächsten</b> gehandelt. Verkauft wird immer alles. Gibt Ertrag,
    /// „sofort alles gekauft“ und den mittleren Anteil des Startgeldes in der Aktie zurück, alles als Bruchteil. <paramref name="genutzt"/> zählt je Satz seine Einsätze.
    /// </summary>
    public (double Ertrag, double Halten, double ImMarkt) Spielen(Plan p, (int Von, int Bis) f, double start, Func<double, double> gebuehr, Span<int> genutzt, List<Handel>? buch = null)
    {
        double geld = start, menge = 0, einsatz = 0, zeit = 0, frei = 0, seit = 0, ziel = 0, stopp = 0, ende = _ts[f.Bis], pause = p.P.Pause * Tag;
        var (ab, raus) = (p.P.VerkaufAb, p.Raus[p.P.VerkaufAb]);
        var i = f.Von;
        // Welche Sätze jetzt zutreffen, als Bits; genügt einer, zählt nur der erste
        int Merken(int treffer, int genug, int davor, Span<int> z)
        {
            if (genug == 1) treffer &= -treffer;
            for (var j = 0; j < SuchProfil.JeSeite; j++) if ((treffer >> j & 1) != 0) z[davor + j]++;
            return treffer;
        }
        static int[] Nummern(int treffer) => [.. Enumerable.Range(0, SuchProfil.JeSeite).Where(j => (treffer >> j & 1) != 0)];
        while (true)
        {
            var betrag = Math.Min(start * p.P.Teil, geld);
            var g = gebuehr(betrag);
            var kann = betrag >= 25 && betrag > 10 * g;
            var verkaufen = false;
            if (menge == 0)
            {
                if (!kann) break;
                while (i < f.Bis && _ts[i] < frei) i++;
                if (i >= f.Bis || (i = Naechstes(p.Rein, i)) >= f.Bis) break;
            }
            else if (!p.AmKauf)
            {
                var weg = Naechstes(raus, i);
                if (kann)
                {
                    var j = i;
                    while (j < f.Bis && _ts[j] < frei) j++;
                    i = j < f.Bis ? Math.Min(weg, Naechstes(p.Rein, j)) : weg;
                }
                else i = weg;
                if (i >= f.Bis) break;
                verkaufen = i == weg;
            }
            else
            {
                for (; i < f.Bis; i++)
                {
                    var c = _zu[i];
                    var fehlt = ab - (c >= ziel ? 1 : 0) - (c <= stopp ? 1 : 0) - (_ts[i] - seit >= p.Dauer ? 1 : 0);
                    if (verkaufen = fehlt <= 0 || Bit(p.Raus[fehlt], i)) break;
                    if (kann && Bit(p.Rein, i) && _ts[i] >= frei) break;
                }
                if (i >= f.Bis) break;
            }
            var (t, o, treffer) = (_ts[i + 1], _auf[i + 1], 0);
            if (verkaufen)
            {
                for (var j = 0; j < SuchProfil.JeSeite; j++)
                    if (p.Verkauf[j] is { } v ? Bit(v, i) : p.P.Verkauf[j].Art switch { "gewinn" => _zu[i] >= ziel, "verlust" => _zu[i] <= stopp, _ => _ts[i] - seit >= p.Dauer }) treffer |= 1 << j;
                treffer = Merken(treffer, ab, SuchProfil.JeSeite, genutzt);
                var wert = menge * o;
                geld += wert - gebuehr(wert);
                zeit -= einsatz * (ende - t);
                buch?.Add(new(t, o, wert, false, Nummern(treffer)));
                (menge, einsatz, frei) = (0, 0, t + pause);
            }
            else
            {
                for (var j = 0; j < SuchProfil.JeSeite; j++) if (Bit(p.Kauf[j], i)) treffer |= 1 << j;
                treffer = Merken(treffer, p.P.KaufAb, 0, genutzt);
                if (menge == 0) seit = t;
                menge += (betrag - g) / o;
                geld -= betrag;
                einsatz += betrag;
                zeit += betrag * (ende - t);
                frei = t + pause;
                (ziel, stopp) = (p.Gewinn == double.MaxValue ? double.MaxValue : einsatz / menge * (1 + p.Gewinn), p.Verlust == double.MaxValue ? 0 : einsatz / menge * (1 - p.Verlust));
                buch?.Add(new(t, o, betrag, true, Nummern(treffer)));
            }
            i++;
        }
        return ((geld + menge * _zu[f.Bis]) / start - 1, _zu[f.Bis] / _auf[f.Von + 1] - 1, zeit / start / (ende - _ts[f.Von]));
    }

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    /// <summary>Ein Satz in Worten, ohne „Kaufen, wenn“ davor.</summary>
    public static string Text(SuchBedingung b)
    {
        var (p, t) = (b.Zahl.ToString("0.#", De), b.Tage == 1 ? "an einem Tag" : $"in {b.Tage} Tagen");
        return b.Art switch
        {
            "fall" => $"der Kurs {t} um mindestens {p} % gefallen ist",
            "stieg" => $"der Kurs {t} um mindestens {p} % gestiegen ist",
            "unter" => b.Zahl == 0 ? $"der Kurs unter seinem {b.Tage}-Tage-Schnitt liegt" : $"der Kurs mindestens {p} % unter seinem {b.Tage}-Tage-Schnitt liegt",
            "ueber" => b.Zahl == 0 ? $"der Kurs über seinem {b.Tage}-Tage-Schnitt liegt" : $"der Kurs mindestens {p} % über seinem {b.Tage}-Tage-Schnitt liegt",
            "hoch" => $"der Kurs mindestens {p} % unter dem Hoch der letzten {b.Tage} Tage liegt",
            "tief" => $"der Kurs mindestens {p} % über dem Tief der letzten {b.Tage} Tage liegt",
            "ausbruch" => $"der Kurs den höchsten Stand seit {b.Tage} Tagen erreicht",
            "boden" => $"der Kurs den tiefsten Stand seit {b.Tage} Tagen erreicht",
            "serieab" => $"der Kurs {p} Tage in Folge gefallen ist",
            "serieauf" => $"der Kurs {p} Tage in Folge gestiegen ist",
            "gewinn" => $"der Kurs {p} % über dem Kaufpreis liegt",
            "verlust" => $"der Kurs {p} % unter dem Kaufpreis liegt",
            _ => $"seit dem ersten Kauf {b.Tage} Tage vergangen sind",
        };
    }
    /// <summary>Was an einer Stelle des Pakets steht (Stellen wie in SuchProfil). Bei „zwei Sätze zugleich“ die beiden, in denen es sich von <paramref name="gegen"/> unterscheidet.</summary>
    public static string Text(SuchPaket s, int stelle, SuchPaket gegen) => stelle switch
    {
        < SuchProfil.Betrag => Text(SuchProfil.Satz(s, stelle)),
        SuchProfil.Betrag => $"{(s.Teil * 100).ToString("0", De)} % des Startgeldes",
        SuchProfil.PauseStelle => $"{s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")}",
        SuchProfil.KaufRegel => Regel(s.KaufAb),
        SuchProfil.VerkaufRegel => Regel(s.VerkaufAb),
        _ => string.Join(" + ", Enumerable.Range(0, SuchProfil.Betrag).Where(i => SuchProfil.Satz(s, i) != SuchProfil.Satz(gegen, i)).Select(i => Text(SuchProfil.Satz(s, i)))),
    };
    private static string Regel(int ab) => ab switch { 1 => "einer der drei Sätze genügt", 2 => "mindestens zwei der drei Sätze", _ => "alle drei Sätze zusammen" };
    public static string Betrag(SuchPaket s) => $"Je Kauf {(s.Teil * 100).ToString("0", De)} % des Startgeldes, nach jedem Handel {s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")} Pause. Verkauft wird immer alles.";
}
