using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Ein Satz: „Kaufen (oder verkaufen), wenn …“. Die Zahl ist ein runder Prozentwert, bei „serieab“ und „serieauf“ die Zahl der Tage in Folge.
/// Beim RSI ist sie die Schwelle, bei den Bollinger-Bändern der Abstand, bei zwei Schnitten die Tage des kurzen. „gewinn“, „verlust“ (gegen den eigenen Kaufpreis), „nachzug“ (gegen den
/// höchsten Stand seit dem Kauf) und „dauer“ (Tage seit dem ersten Kauf) gibt es nur beim Verkaufen.</summary>
public sealed record SuchBedingung(string Art, double Zahl, int Tage);

/// <summary>Ein Versuch der Dauersuche: drei Kaufsätze und drei Verkaufssätze. <c>KaufAb</c> sagt, wie die Kaufsätze zusammenhängen, <c>VerkaufAb</c> dasselbe für die
/// Verkaufssätze (Werte siehe <see cref="SuchMarkt.Gilt"/>); verkauft wird immer alles, Verkaufen geht vor.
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
    private static readonly string[] Alle = ["fall", "stieg", "unter", "ueber", "hoch", "tief", "ausbruch", "boden", "serieab", "serieauf", "rsiab", "rsiauf", "bandunten", "bandoben", "schnittauf", "schnittab", "macdauf", "macdab"];
    private static readonly string[] Raus = ["gewinn", "verlust", "nachzug", "dauer", "fall", "stieg", "unter", "ueber", "hoch", "ausbruch", "boden", "rsiauf", "rsiab", "bandoben", "bandunten", "schnittab", "macdab"];
    private static readonly double[] Mittel = [0.1, 0.15, 0.2, 0.25, 0.3, 0.35, 0.4, 0.45, 0.5];
    public static readonly SuchProfil[] Liste =
    [
        new("Vorsichtig", "Kleine Käufe. Es zählt das schlechteste Viertel aller Zeiträume.", Alle, [0.05, 0.1, 0.15, 0.2], 0.1, true),
        new("Rücksetzer", "Kauft nur, wenn der Kurs gefallen ist.", ["fall", "unter", "hoch", "boden", "serieab", "rsiab", "bandunten"], Mittel, 0.15, false),
        new("Ausgewogen", "Darf alles mischen, mit mittleren Beträgen.", Alle, [0.15, 0.2, 0.25, 0.3, 0.35], 0.2, false),
        new("Trend", "Kauft nur, wenn der Kurs steigt.", ["stieg", "ueber", "tief", "ausbruch", "serieauf", "rsiauf", "bandoben", "schnittauf", "macdauf"], Mittel, 0.15, false),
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
        "rsiab" => new Stufen([2, 5, 10, 15, 20, 25, 30, 35, 40, 45], SuchMarkt.RsiTage, [10, 20, 30, 40], [2, 5, 14]),
        "rsiauf" => new Stufen([55, 60, 65, 70, 75, 80, 85, 90, 95, 98], SuchMarkt.RsiTage, [60, 70, 80, 90], [2, 5, 14]),
        "bandunten" or "bandoben" => new Stufen([1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 3], [10, 14, 20, 25, 30, 40, 50, 70, 100], [1, 2], [20, 50]),
        "schnittauf" or "schnittab" => new Stufen([3, 5, 7, 10, 14, 20, 25, 30, 40, 50, 60, 70], [20, 25, 30, 35, 40, 45, 50, 60, 70, 80, 90, 100, 120, 150, 175, 200, 250], [5, 20, 50], [50, 100, 200]),
        "macdauf" or "macdab" => new Stufen([0], [1], [0], [1]),
        "gewinn" or "verlust" or "nachzug" => new Stufen(Prozente, [1], GrobProzente, [1]),
        "dauer" => new Stufen([0], [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 25, 30, 35, 40, 45], [0], [7, 14, 30]),
        "ausbruch" or "boden" => new Stufen([0], Lang, [0], GrobLang),
        "unter" or "ueber" => new Stufen([0, .. Prozente.Where(x => x <= 30)], Lang, [0, 5, 10], GrobLang),
        "fall" or "stieg" => new Stufen(Prozente, SuchMarkt.TageListe, GrobProzente, GrobTage),
        _ => new Stufen(Prozente, Lang, GrobProzente, GrobLang),
    });

    /// <summary>Drei und drei, auf jeder Seite jede Art nur einmal. Dieselbe Art auf beiden Seiten geht nur mit anderen Tagen („über dem 200-Tage-Schnitt kaufen, über dem
    /// 5-Tage-Schnitt verkaufen“ ist eine bekannte Regel), sonst widerspräche sich das Paket.</summary>
    public bool Passt(SuchPaket s)
    {
        if (s.Kauf.Length != JeSeite || s.Verkauf.Length != JeSeite) return false;
        foreach (var b in s.Kauf) if (!Kern.Contains(b.Art)) return false;
        return Vertraegt(s);
    }
    private static bool Vertraegt(SuchPaket s)
    {
        for (var i = 0; i < JeSeite; i++)
        {
            if (!Geht(s.Kauf[i]) || !Geht(s.Verkauf[i])) return false;
            for (var j = 0; j < i; j++) if (s.Kauf[i].Art == s.Kauf[j].Art || s.Verkauf[i].Art == s.Verkauf[j].Art) return false;
            for (var j = 0; j < JeSeite; j++) if (s.Kauf[i].Art == s.Verkauf[j].Art && s.Kauf[i].Tage == s.Verkauf[j].Tage) return false;
        }
        return true;
    }
    /// <summary>Der kurze Schnitt muss deutlich kürzer sein als der lange.</summary>
    private static bool Geht(SuchBedingung b) => b.Art is not ("schnittauf" or "schnittab") || b.Zahl * 1.5 <= b.Tage;
    /// <summary>Ein Paket von außen (Agent anlegen): nur Sätze und Stufen, die es in der Suche gibt.</summary>
    public static bool Gueltig(SuchPaket? s) => s is { Kauf.Length: JeSeite, Verkauf.Length: JeSeite, KaufAb: >= 1 and <= SuchMarkt.Regeln, VerkaufAb: >= 1 and <= SuchMarkt.Regeln } && Liste.Any(p => p.Teile.Contains(s.Teil)) && Pausen.Contains(s.Pause)
        && s.Kauf.All(b => b is not null && Alle.Contains(b.Art) && Da(b)) && s.Verkauf.All(b => b is not null && Raus.Contains(b.Art) && Da(b)) && Vertraegt(s);
    private static bool Da(SuchBedingung b) => Auswahl[b.Art] is var x && x.Zahlen.Contains(b.Zahl) && x.Tage.Contains(b.Tage);

    public SuchPaket Wuerfeln(Random z)
    {
        var (kauf, raus) = (Kern.ToArray(), Raus.ToArray());
        while (true)
        {
            z.Shuffle(kauf); z.Shuffle(raus);
            var s = new SuchPaket([.. kauf.Take(JeSeite).Select(a => Eine(a, z))], [.. raus.Take(JeSeite).Select(a => Eine(a, z))], Teile[z.Next(Teile.Length)], Pausen[z.Next(Pausen.Length)], Regel(z), Regel(z));
            if (Vertraegt(s)) return s;
        }
    }
    /// <summary>Oft genügt ein Satz: Müssten immer alle drei zutreffen, würde fast nie gehandelt.</summary>
    private static int Regel(Random z) => z.Next(3) == 0 ? 1 : z.Next(1, SuchMarkt.Regeln + 1);

    /// <summary>Eine bekannte Handelsregel, auf drei Kauf- und drei Verkaufssätze gebracht. Startpunkt für die Suche und Maßstab auf der Seite, keine feste Vorgabe.</summary>
    public sealed record Vorlage(string Name, string Info, SuchPaket Paket);
    public static readonly Vorlage[] Vorlagen =
    [
        new("Rücksetzer im Aufwärtstrend", "Nach Larry Connors: Im langen Aufwärtstrend nach einem kurzen, scharfen Rücksetzer kaufen und schnell wieder verkaufen.",
            new([new("ueber", 0, 200), new("rsiab", 10, 2), new("serieab", 3, 1)], [new("ueber", 0, 5), new("verlust", 10, 1), new("dauer", 0, 10)], 0.5, 1, 4)),
        new("Ausbruch nach oben", "Nach den „Turtles“ von Richard Dennis: Das Hoch der letzten 20 Tage kaufen, beim Tief der letzten 10 Tage raus.",
            new([new("ausbruch", 0, 20), new("ueber", 0, 100), new("stieg", 5, 50)], [new("boden", 0, 10), new("verlust", 8, 1), new("nachzug", 15, 1)], 0.5, 1, 4)),
        new("Goldenes Kreuz", "Der Klassiker unter den Trendregeln: Der 50-Tage-Schnitt liegt über dem 200-Tage-Schnitt.",
            new([new("schnittauf", 50, 200), new("ueber", 0, 20), new("macdauf", 0, 1)], [new("schnittab", 50, 200), new("unter", 5, 200), new("nachzug", 20, 1)], 0.5, 1, 4)),
        new("Bollinger-Bänder", "Nach John Bollinger: Am unteren Band kaufen, bei der Rückkehr zum Schnitt verkaufen.",
            new([new("bandunten", 2, 20), new("rsiab", 30, 14), new("ueber", 0, 200)], [new("ueber", 0, 20), new("verlust", 10, 1), new("dauer", 0, 20)], 0.5, 1, 4)),
        new("RSI 30/70", "Nach Welles Wilder: Kaufen, wenn der Kurs stark gefallen ist, verkaufen, wenn er stark gestiegen ist.",
            new([new("rsiab", 30, 14), new("unter", 5, 50), new("serieab", 3, 1)], [new("rsiauf", 70, 14), new("verlust", 10, 1), new("nachzug", 12, 1)], 0.5, 1, 7)),
        new("MACD", "Nach Gerald Appel: Kaufen, wenn der Schwung nach oben dreht, verkaufen, wenn er nachlässt.",
            new([new("macdauf", 0, 1), new("ueber", 0, 50), new("schnittauf", 20, 100)], [new("macdab", 0, 1), new("verlust", 8, 1), new("nachzug", 15, 1)], 0.5, 1, 4)),
        new("Stärke kaufen", "Nach William O’Neil: Neue Hochs im Aufwärtstrend kaufen, Verluste bei 8 % begrenzen, Gewinne bei 20 % mitnehmen.",
            new([new("ueber", 0, 200), new("ausbruch", 0, 50), new("stieg", 20, 100)], [new("verlust", 8, 1), new("gewinn", 20, 1), new("unter", 0, 50)], 0.5, 1, 4)),
        new("Jahrestrend", "Aus der Forschung zum „Zeitreihen-Momentum“: Was im letzten Jahr gestiegen ist, steigt eher weiter.",
            new([new("stieg", 5, 365), new("ueber", 0, 200), new("schnittauf", 20, 100)], [new("unter", 0, 200), new("nachzug", 20, 1), new("fall", 15, 30)], 0.5, 1, 4)),
    ];
    /// <summary>Eine Vorlage mit einem Betrag dieses Profils; null, wenn sie nicht zu ihm passt.</summary>
    public SuchPaket? Bekannt(int i, Random z) => Vorlagen[i].Paket with { Teil = Teile[z.Next(Teile.Length)] } is var s && Passt(s) ? s : null;

    /// <summary>Die Stellen eines Pakets: 0–2 Kaufsätze, 3–5 Verkaufssätze, 6 Betrag je Kauf, 7 Pause, 8 und 9 wie viele Kauf- und Verkaufssätze zutreffen müssen,
    /// 10 zwei Sätze zugleich, 11 die Verknüpfung zusammen mit einem Satz oder der Verknüpfung der anderen Seite.</summary>
    public const int Betrag = 2 * JeSeite, PauseStelle = Betrag + 1, KaufRegel = Betrag + 2, VerkaufRegel = Betrag + 3, Paar = Betrag + 4, Verbund = Betrag + 5;

    /// <summary>Ein Durchgang der Reihe nach: erst jede Stelle mit groben Stufen und allen Arten von Sätzen, dann jeder Satz fein, dann alle Paare von Sätzen und jede Verknüpfung mit einem Satz zugleich.</summary>
    public static readonly (int Stelle, bool Fein, int A, int B)[] Ablauf =
    [
        .. Enumerable.Range(0, Paar).Select(i => (i, false, 0, 0)),
        .. Enumerable.Range(0, 2 * JeSeite).Select(i => (i, true, 0, 0)),
        .. Enumerable.Range(0, 2 * JeSeite).SelectMany(a => Enumerable.Range(a + 1, 2 * JeSeite - a - 1).Select(b => (Paar, true, a, b))),
        .. Enumerable.Range(-1, 2 * JeSeite + 1).Select(a => (Verbund, true, a, 0)),
    ];

    /// <summary>Alle Abwandlungen eines Schritts im <see cref="Ablauf"/>, der Reihe nach.</summary>
    public List<SuchPaket> Reihe(SuchPaket s, int schritt)
    {
        var aus = Abwandeln(s, schritt);
        aus.RemoveAll(x => !Passt(x));
        return aus;
    }
    private List<SuchPaket> Abwandeln(SuchPaket s, int schritt)
    {
        var (stelle, fein, a, b) = Ablauf[schritt];
        switch (stelle)
        {
            case Betrag: return [.. Teile.Where(t => t != s.Teil).Select(t => s with { Teil = t })];
            case PauseStelle: return [.. Pausen.Where(x => x != s.Pause).Select(x => s with { Pause = x })];
            case KaufRegel: return [.. Enumerable.Range(1, SuchMarkt.Regeln).Where(x => x != s.KaufAb).Select(x => s with { KaufAb = x })];
            case VerkaufRegel: return [.. Enumerable.Range(1, SuchMarkt.Regeln).Where(x => x != s.VerkaufAb).Select(x => s with { VerkaufAb = x })];
            case Paar: return [.. Nahe(Satz(s, a), NahPaar).SelectMany(x => Nahe(Satz(s, b), NahPaar).Select(y => Mit(Mit(s, a, x), b, y)))];
            case Verbund when a < 0: return [.. Enumerable.Range(1, SuchMarkt.Regeln).SelectMany(k => Enumerable.Range(1, SuchMarkt.Regeln).Select(v => s with { KaufAb = k, VerkaufAb = v })).Where(x => x.KaufAb != s.KaufAb && x.VerkaufAb != s.VerkaufAb)];
            case Verbund: return [.. Enumerable.Range(1, SuchMarkt.Regeln).Where(r => r != (a < JeSeite ? s.KaufAb : s.VerkaufAb)).SelectMany(r => Nahe(Satz(s, a), NahPaar).Select(x => Mit(a < JeSeite ? s with { KaufAb = r } : s with { VerkaufAb = r }, a, x)))];
        }
        var alt = Satz(s, stelle);
        if (fein) return [.. Nahe(alt, NahFein, true).Select(x => Mit(s, stelle, x))];
        var belegt = (stelle < JeSeite ? s.Kauf : s.Verkauf).Select(x => x.Art).ToHashSet();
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
    /// <summary>Summen der Kurse und ihrer Quadrate bis zu jeder Kerze, für die Bollinger-Bänder</summary>
    private readonly double[] _summe, _quadrat;
    /// <summary>RSI nach Wilder je Tageszahl aus <see cref="RsiTage"/> und „MACD minus Signallinie“ (12, 26, 9). Gerechnet aus Tagesschlüssen, der laufende Tag zählt mit seinem jetzigen Stand.</summary>
    private readonly double[][] _rsi;
    private readonly double[] _macd;
    public static readonly int[] RsiTage = [2, 3, 4, 5, 7, 9, 10, 12, 14, 16, 20, 25];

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
        var quadrat = new double[n + 1];
        for (var i = 0; i < n; i++) (summe[i + 1], quadrat[i + 1]) = (summe[i] + K[i].Close, quadrat[i] + K[i].Close * K[i].Close);
        (_summe, _quadrat) = (summe, quadrat);
        (_rsi, _macd) = ([.. RsiTage.Select(Rsi)], Macd());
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

    /// <summary>Geht Tag für Tag vor: <paramref name="wert"/> rechnet aus dem Stand des Vortags und dem Kurs jetzt, <paramref name="fertig"/> übernimmt den letzten Kurs eines Tages.</summary>
    private double[] JeTag(Func<double, double> wert, Action<double> fertig)
    {
        var aus = new double[K.Length];
        for (var i = 0; i < K.Length; i++)
        {
            if (i > 0 && Math.Floor(K[i].Ts / Tag) != Math.Floor(K[i - 1].Ts / Tag)) fertig(K[i - 1].Close);
            aus[i] = wert(K[i].Close);
        }
        return aus;
    }
    private double[] Rsi(int p)
    {
        double auf = 0, ab = 0, davor = double.NaN;
        var tage = 0;     // so viele Tagesänderungen stecken schon im Mittel; die ersten p werden einfach gemittelt
        (double, double) Neu(double c) => (Math.Max(0, c - davor), Math.Max(0, davor - c)) is var (g, l) && tage < p ? (auf + g / p, ab + l / p) : (auf + (g - auf) / p, ab + (l - ab) / p);
        return JeTag(c => tage < p - 1 || double.IsNaN(davor) ? double.NaN : Neu(c) is var (g, l) && g + l > 0 ? 100 * g / (g + l) : 50,
            c => { if (!double.IsNaN(davor)) { (auf, ab) = Neu(c); tage++; } davor = c; });
    }
    private double[] Macd()
    {
        double kurz = double.NaN, lang = 0, signal = 0;
        var tage = 0;
        (double, double, double) Neu(double c) => double.IsNaN(kurz) ? (c, c, 0) : (kurz + (c - kurz) * 2 / 13, lang + (c - lang) * 2 / 27) is var (a, b) ? (a, b, signal + (a - b - signal) * 2 / 10) : default;
        return JeTag(c => Neu(c) is var (a, b, s) && tage >= 35 ? a - b - s : double.NaN, c => { (kurz, lang, signal) = Neu(c); tage++; });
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
    /// in wenige Megabyte. null bei „gewinn“, „verlust“, „nachzug“ und „dauer“: Die hängen am eigenen Kauf.</summary>
    public ulong[]? Trifft(SuchBedingung b) => b.Art is "gewinn" or "verlust" or "nachzug" or "dauer" ? null : _trifft.GetOrAdd(b, Rechnen);
    private readonly ConcurrentDictionary<SuchBedingung, ulong[]> _trifft = new();
    private ulong[] Rechnen(SuchBedingung b)
    {
        var ja = new ulong[(K.Length + 63) / 64];
        var t = Array.IndexOf(TageListe, b.Tage);
        var (ab, schnitt, hoch, tief, f, tage) = (_ab[t], _schnitt[t], _hoch[t], _tief[t], b.Zahl / 100, (int)b.Zahl);
        var rsi = b.Art is "rsiab" or "rsiauf" ? _rsi[Array.IndexOf(RsiTage, b.Tage)] : [];
        var kurz = b.Art is "schnittauf" or "schnittab" ? _schnitt[Array.IndexOf(TageListe, tage)] : [];
        double Streuung(int i) => (i - ab[i], _summe[i + 1] - _summe[ab[i] + 1], _quadrat[i + 1] - _quadrat[ab[i] + 1]) is var (n, s, q) ? Math.Sqrt(Math.Max(0, q / n - s / n * (s / n))) : 0;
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
                "rsiab" => rsi[i] <= b.Zahl,
                "rsiauf" => rsi[i] >= b.Zahl,
                "bandunten" => ab[i] >= 0 && c < schnitt[i] - b.Zahl * Streuung(i),
                "bandoben" => ab[i] >= 0 && c > schnitt[i] + b.Zahl * Streuung(i),
                "schnittauf" => kurz[i] > schnitt[i],
                "schnittab" => kurz[i] < schnitt[i],
                "macdauf" => _macd[i] > 0,
                "macdab" => _macd[i] < 0,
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

    /// <summary>So viele Verknüpfungen von drei Sätzen gibt es: 1 einer genügt, 2 mindestens zwei, 3 alle drei, 4 bis 6 der erste (zweite, dritte) muss zutreffen und dazu einer der
    /// anderen, 7 bis 9 der erste (zweite, dritte) genügt allein, sonst müssen die beiden anderen zusammen zutreffen. Mehr sinnvolle gibt es bei drei Sätzen nicht.</summary>
    public const int Regeln = 9;
    public static ulong Gilt(int regel, ulong a, ulong b, ulong c) => regel switch
    {
        1 => a | b | c, 2 => a & b | a & c | b & c, 3 => a & b & c,
        4 => a & (b | c), 5 => b & (a | c), 6 => c & (a | b),
        7 => a | b & c, 8 => b | a & c, _ => c | a & b,
    };
    /// <summary>Welche der zutreffenden Sätze einen Handel ausgelöst haben, als Bits. Genügt einer allein, zählt nur er.</summary>
    private static int Ausloeser(int regel, int treffer) => regel == 1 ? treffer & -treffer : regel >= 7 && (treffer >> regel - 7 & 1) != 0 ? 1 << regel - 7 : treffer;

    /// <summary>Ein Paket, fertig zum Spielen.</summary>
    public sealed class Plan(int n)
    {
        public SuchPaket P = null!;
        /// <summary>Raus[m]: Hier wird verkauft, wenn von den Sätzen, die am eigenen Kauf hängen, genau die Bits m zutreffen. Gefüllt sind nur die m, die vorkommen können.</summary>
        public readonly ulong[][] Raus = [.. Enumerable.Range(0, 8).Select(_ => new ulong[(n + 63) / 64])];
        /// <summary>Gekauft wird nur, wenn nicht zugleich verkauft würde: Sonst ginge es sofort wieder hinaus.</summary>
        public readonly ulong[] Rein = new ulong[(n + 63) / 64];
        public ulong[][] Kauf = [];
        public ulong[]?[] Verkauf = [];
        public double Gewinn, Verlust, Zug, Dauer;
        /// <summary>Welcher Verkaufssatz am eigenen Kauf hängt, als Bit; 0 = keiner</summary>
        public int GewinnBit, VerlustBit, ZugBit, DauerBit;
        public bool AmKauf;
    }
    private static readonly ulong[] Leer = new ulong[1024];
    public Plan Planen(SuchPaket p, Plan? platz = null)
    {
        var x = platz is { } alt && alt.Rein.Length == (K.Length + 63) / 64 ? alt : new Plan(K.Length);
        (x.P, x.Kauf, x.Verkauf) = (p, [.. p.Kauf.Select(b => Trifft(b)!)], [.. p.Verkauf.Select(Trifft)]);
        (x.GewinnBit, x.VerlustBit, x.ZugBit, x.DauerBit) = (0, 0, 0, 0);
        for (var j = 0; j < p.Verkauf.Length; j++)
            switch (p.Verkauf[j].Art)
            {
                case "gewinn": (x.Gewinn, x.GewinnBit) = (p.Verkauf[j].Zahl / 100, 1 << j); break;
                case "verlust": (x.Verlust, x.VerlustBit) = (p.Verkauf[j].Zahl / 100, 1 << j); break;
                case "nachzug": (x.Zug, x.ZugBit) = (p.Verkauf[j].Zahl / 100, 1 << j); break;
                case "dauer": (x.Dauer, x.DauerBit) = (p.Verkauf[j].Tage * Tag, 1 << j); break;
            }
        var eigen = x.GewinnBit | x.VerlustBit | x.ZugBit | x.DauerBit;
        x.AmKauf = eigen != 0;
        var (ka, kb, kc) = (x.Kauf[0], x.Kauf[1], x.Kauf[2]);
        var (va, vb, vc) = (x.Verkauf[0] ?? Leer, x.Verkauf[1] ?? Leer, x.Verkauf[2] ?? Leer);
        for (var m = 0; m < 8; m++)
        {
            if ((m & ~eigen) != 0) continue;
            var (ja, a, b, c) = (x.Raus[m], (m & 1) != 0 ? ulong.MaxValue : 0, (m & 2) != 0 ? ulong.MaxValue : 0, (m & 4) != 0 ? ulong.MaxValue : 0);
            for (var i = 0; i < ja.Length; i++) ja[i] = Gilt(p.VerkaufAb, va[i] | a, vb[i] | b, vc[i] | c);
        }
        for (var i = 0; i < x.Rein.Length; i++) x.Rein[i] = Gilt(p.KaufAb, ka[i], kb[i], kc[i]) & ~x.Raus[0][i];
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
        double geld = start, menge = 0, einsatz = 0, zeit = 0, frei = 0, seit = 0, ziel = 0, stopp = 0, hoch = 0, ende = _ts[f.Bis], pause = p.P.Pause * Tag;
        var raus = p.Raus[0];
        var i = f.Von;
        int eigen = 0;      // die Sätze am eigenen Kauf, die gerade zutreffen
        int Merken(int treffer, int regel, int davor, Span<int> z)
        {
            treffer = Ausloeser(regel, treffer);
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
                    if (c > hoch) hoch = c;
                    eigen = Eigen(p, c, ziel, stopp, hoch, _ts[i] - seit);
                    if (verkaufen = Bit(p.Raus[eigen], i)) break;
                    if (kann && Bit(p.Rein, i) && _ts[i] >= frei) break;
                }
                if (i >= f.Bis) break;
            }
            var (t, o, treffer) = (_ts[i + 1], _auf[i + 1], 0);
            if (verkaufen)
            {
                treffer = eigen;
                for (var j = 0; j < SuchProfil.JeSeite; j++) if (p.Verkauf[j] is { } v && Bit(v, i)) treffer |= 1 << j;
                treffer = Merken(treffer, p.P.VerkaufAb, SuchProfil.JeSeite, genutzt);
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
                if (menge == 0) (seit, hoch) = (t, o);
                menge += (betrag - g) / o;
                geld -= betrag;
                einsatz += betrag;
                zeit += betrag * (ende - t);
                frei = t + pause;
                (ziel, stopp) = (einsatz / menge * (1 + p.Gewinn), einsatz / menge * (1 - p.Verlust));
                buch?.Add(new(t, o, betrag, true, Nummern(treffer)));
            }
            i++;
        }
        return ((geld + menge * _zu[f.Bis]) / start - 1, _zu[f.Bis] / _auf[f.Von + 1] - 1, zeit / start / (ende - _ts[f.Von]));
    }

    /// <summary>Welche Sätze am eigenen Kauf zutreffen, als Bits.</summary>
    private static int Eigen(Plan p, double c, double ziel, double stopp, double hoch, double dauer) =>
        (c >= ziel ? p.GewinnBit : 0) | (c <= stopp ? p.VerlustBit : 0) | (c <= hoch * (1 - p.Zug) ? p.ZugBit : 0) | (dauer >= p.Dauer ? p.DauerBit : 0);

    // ───────────────────────────── Für echte Agenten (BoersenSpielPaket.cs) ─────────────────────────────

    /// <summary>Die letzte <b>fertige</b> Kerze: Auch die Suche entscheidet erst am Ende einer Kerze. −1, wenn es keine gibt.</summary>
    public int Fertig(double jetzt)
    {
        var i = K.Length - 1;
        while (i >= 0 && (i >= FeinAb ? Math.Floor(_ts[i] / 14400) >= Math.Floor(jetzt / 14400) : Math.Floor(_ts[i] / Tag) >= Math.Floor(jetzt / Tag))) i--;
        return i;
    }
    /// <summary>Beginn der Kerze, in die diese Zeit fällt.</summary>
    private double Anfang(double ts)
    {
        var raster = FeinAb < K.Length ? 14400 : Tag;
        var j = Bei(Math.Floor(ts / raster) * raster - 1) + 1;
        return j < K.Length ? _ts[j] : ts;
    }
    /// <summary>
    /// Was das Paket am Ende dieser Kerze tut, mit denselben Bits wie beim Spielen. −1 verkaufen, 1 kaufen, 0 nichts, dazu die Nummern der auslösenden Sätze.
    /// </summary>
    /// <param name="einstand">Eigener Einstand je Stück in der Währung der Kerzen, 0 = hält nichts</param>
    /// <param name="seit">Zeit des ersten Kaufs der laufenden Runde</param>
    /// <param name="handel">Zeit des letzten Handels, ab da läuft die Pause; 0 = noch keiner</param>
    public (int Seite, int[] Saetze) Entscheiden(Plan p, int i, double einstand, double seit, double handel)
    {
        // Gehandelt wird kurz nach Beginn einer Kerze. Gezählt wird ab ihrem Anfang, wie in der Suche.
        (seit, handel) = (Anfang(seit), Anfang(handel));
        int Nr(ulong[]?[] l, int t) { for (var j = 0; j < l.Length; j++) if (l[j] is { } b && Bit(b, i)) t |= 1 << j; return t; }
        static int[] Liste(int t) => [.. Enumerable.Range(0, SuchProfil.JeSeite).Where(j => (t >> j & 1) != 0)];
        if (einstand > 0)
        {
            // Das Hoch seit dem Kauf, ab der Kerze, in der gekauft wurde
            var von = i + 1;
            while (von > 0 && _ts[von - 1] >= seit) von--;
            if (von > i) return (0, []);      // die Kerze des Kaufs läuft noch
            var hoch = _auf[von];
            for (var j = von; j <= i; j++) hoch = Math.Max(hoch, _zu[j]);
            var eigen = Eigen(p, _zu[i], einstand * (1 + p.Gewinn), einstand * (1 - p.Verlust), hoch, _ts[i] - seit);
            if (Bit(p.Raus[eigen], i)) return (-1, Liste(Ausloeser(p.P.VerkaufAb, Nr(p.Verkauf, eigen))));
        }
        return Bit(p.Rein, i) && _ts[i] >= handel + p.P.Pause * Tag ? (1, Liste(Ausloeser(p.P.KaufAb, Nr(p.Kauf, 0)))) : (0, []);
    }

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    /// <summary>Ein Satz in Worten, ohne „Kaufen, wenn“ davor.</summary>
    public static string Text(SuchBedingung b)
    {
        var (p, t) = (b.Zahl.ToString("0.##", De), b.Tage == 1 ? "an einem Tag" : $"in {b.Tage} Tagen");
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
            "rsiab" => $"der RSI der letzten {b.Tage} Handelstage höchstens {p} beträgt",
            "rsiauf" => $"der RSI der letzten {b.Tage} Handelstage mindestens {p} beträgt",
            "bandunten" => $"der Kurs unter dem unteren Bollinger-Band liegt ({b.Tage} Tage, Abstand {p})",
            "bandoben" => $"der Kurs über dem oberen Bollinger-Band liegt ({b.Tage} Tage, Abstand {p})",
            "schnittauf" => $"der {p}-Tage-Schnitt über dem {b.Tage}-Tage-Schnitt liegt",
            "schnittab" => $"der {p}-Tage-Schnitt unter dem {b.Tage}-Tage-Schnitt liegt",
            "macdauf" => "der MACD über seiner Signallinie liegt",
            "macdab" => "der MACD unter seiner Signallinie liegt",
            "nachzug" => $"der Kurs {p} % unter seinem höchsten Stand seit dem Kauf liegt",
            "gewinn" => $"der Kurs {p} % über dem Kaufpreis liegt",
            "verlust" => $"der Kurs {p} % unter dem Kaufpreis liegt",
            _ => $"seit dem ersten Kauf {b.Tage} Tage vergangen sind",
        };
    }
    /// <summary>Was an einer Stelle des Pakets steht (Stellen wie in SuchProfil). Bei zwei Stellen zugleich die, in denen es sich von <paramref name="gegen"/> unterscheidet.</summary>
    public static string Text(SuchPaket s, int stelle, SuchPaket gegen) => stelle switch
    {
        < SuchProfil.Betrag => Text(SuchProfil.Satz(s, stelle)),
        SuchProfil.Betrag => $"{(s.Teil * 100).ToString("0", De)} % des Startgeldes",
        SuchProfil.PauseStelle => $"{s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")}",
        SuchProfil.KaufRegel => Regel(s.KaufAb),
        SuchProfil.VerkaufRegel => Regel(s.VerkaufAb),
        _ => string.Join(" + ", Enumerable.Range(0, SuchProfil.Betrag).Where(i => SuchProfil.Satz(s, i) != SuchProfil.Satz(gegen, i)).Select(i => Text(SuchProfil.Satz(s, i)))
            .Concat(s.KaufAb != gegen.KaufAb ? ["Kaufen: " + Regel(s.KaufAb)] : []).Concat(s.VerkaufAb != gegen.VerkaufAb ? ["Verkaufen: " + Regel(s.VerkaufAb)] : [])),
    };
    public static string Regel(int r) => r switch { 1 => "einer der drei Sätze genügt", 2 => "mindestens zwei der drei Sätze", 3 => "alle drei Sätze zusammen", < 7 => $"Satz {r - 3} und dazu einer der beiden anderen", _ => $"Satz {r - 6} allein oder die beiden anderen zusammen" };
    public static string Betrag(SuchPaket s) => $"Je Kauf {(s.Teil * 100).ToString("0", De)} % des Startgeldes, nach jedem Handel {s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")} Pause. Verkauft wird immer alles.";
}
