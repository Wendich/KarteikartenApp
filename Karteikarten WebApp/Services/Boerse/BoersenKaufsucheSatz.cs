using System.Collections.Concurrent;
using System.Globalization;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Ein Satz: „Kaufen (oder verkaufen), wenn …“. Die Zahl ist ein runder Prozentwert, bei „serieab“ und „serieauf“ die Zahl der Tage in Folge.
/// „gewinn“, „verlust“ (gegen den eigenen Kaufpreis) und „dauer“ (Tage seit dem ersten Kauf) gibt es nur beim Verkaufen.</summary>
public sealed record SuchBedingung(string Art, double Zahl, int Tage);

/// <summary>Ein Versuch der Dauersuche: drei Kaufsätze und drei Verkaufssätze. Trifft einer davon zu, wird gekauft oder alles verkauft; Verkaufen geht vor.
/// Hat nichts mit den Kaufsätzen des Trainings zu tun (BoersenKaufSatz).</summary>
public sealed record SuchPaket(SuchBedingung[] Kauf, SuchBedingung[] Verkauf, double Teil, double Pause);

/// <summary>
/// Ein Profil der Dauersuche: welche Kaufsätze es mischen darf, wie viel es je Kauf ausgibt und wonach es das beste Paket aussucht. Verkaufen dürfen alle gleich.
/// <para><b>Absichtlich grob:</b> immer genau drei Kauf- und drei Verkaufssätze mit je einer Bedingung und runden Zahlen (Wunsch vom 29.12.2026). Vorher gab es viele
/// einzelne Sätze, davor krumme Zahlen mit bis zu drei Bedingungen; die passten nur zu wenigen alten Tagen.</para>
/// </summary>
internal sealed record SuchProfil(string Name, string Info, string[] Kern, double[] Teile, double MinImMarkt, bool Vorsicht)
{
    public const int JeSeite = 3;
    private static readonly string[] Alle = ["fall", "stieg", "unter", "ueber", "hoch", "tief", "ausbruch", "boden", "serieab", "serieauf"];
    private static readonly string[] Raus = ["gewinn", "verlust", "dauer", "fall", "stieg", "unter", "ueber", "hoch", "ausbruch", "boden"];
    public static readonly SuchProfil[] Liste =
    [
        new("Vorsichtig", "Kleine Käufe. Es zählt das schlechteste Viertel aller Zeiträume.", Alle, [0.1, 0.2], 0.1, true),
        new("Rücksetzer", "Kauft nur, wenn der Kurs gefallen ist.", ["fall", "unter", "hoch", "boden", "serieab"], [0.2, 0.25, 0.5], 0.15, false),
        new("Ausgewogen", "Darf alles mischen, mit mittleren Beträgen.", Alle, [0.2, 0.25], 0.2, false),
        new("Trend", "Kauft nur, wenn der Kurs steigt.", ["stieg", "ueber", "tief", "ausbruch", "serieauf"], [0.2, 0.25, 0.5], 0.15, false),
        new("Mutig", "Große Käufe, das Geld ist schnell angelegt.", Alle, [0.5, 1], 0.3, false),
    ];
    private static readonly double[] Pausen = [1, 3, 7, 14];
    private static readonly double[] Prozente = [3, 5, 10, 15, 20, 30];
    private static readonly double[] Folge = [2, 3, 4, 5];
    /// <summary>„Vom Hoch aus einem Tag“ oder „Schnitt aus drei Tagen“ sagt nichts: Diese Arten gibt es erst ab einer Woche.</summary>
    private static readonly int[] Lang = [.. SuchMarkt.TageListe.Where(t => t >= 7)];
    private static readonly Dictionary<string, (double[] Zahlen, int[] Tage)> Auswahl = Alle.Union(Raus).ToDictionary(a => a, a => a switch
    {
        "serieab" or "serieauf" => (Folge, new[] { 1 }),
        "gewinn" or "verlust" => (Prozente, new[] { 1 }),
        "dauer" => (new double[] { 0 }, new[] { 7, 14, 30 }),
        "ausbruch" or "boden" => (new double[] { 0 }, Lang),
        "unter" or "ueber" => (new double[] { 0, 5, 10 }, Lang),
        "fall" or "stieg" => (Prozente, SuchMarkt.TageListe),
        _ => (Prozente, Lang),
    });

    /// <summary>Drei und drei, jede Art nur einmal: Ein Paket, das bei derselben Sache kauft und verkauft, widerspräche sich.</summary>
    public bool Passt(SuchPaket s) => s.Kauf.Length == JeSeite && s.Verkauf.Length == JeSeite && s.Kauf.All(b => Kern.Contains(b.Art)) && s.Kauf.Concat(s.Verkauf).DistinctBy(b => b.Art).Count() == 2 * JeSeite;

    public SuchPaket Wuerfeln(Random z)
    {
        var kauf = Kern.ToArray();
        z.Shuffle(kauf);
        var raus = Raus.Where(a => !kauf.AsSpan(0, JeSeite).Contains(a)).ToArray();
        z.Shuffle(raus);
        return new([.. kauf.Take(JeSeite).Select(a => Eine(a, z))], [.. raus.Take(JeSeite).Select(a => Eine(a, z))], Teile[z.Next(Teile.Length)], Pausen[z.Next(Pausen.Length)]);
    }

    /// <summary>Die Stellen eines Pakets, an denen sich etwas ändern lässt: 0–2 Kaufsätze, 3–5 Verkaufssätze, 6 Betrag je Kauf, 7 Pause.</summary>
    public const int Stellen = 2 * JeSeite + 2;

    /// <summary>Alle Abwandlungen an einer Stelle, der Reihe nach: erst derselbe Satz mit anderen Zahlen und Tagen, dann jeder andere Satz, der dort stehen darf.</summary>
    public List<SuchPaket> Reihe(SuchPaket s, int stelle)
    {
        if (stelle == 2 * JeSeite) return [.. Teile.Where(t => t != s.Teil).Select(t => s with { Teil = t })];
        if (stelle > 2 * JeSeite) return [.. Pausen.Where(x => x != s.Pause).Select(x => s with { Pause = x })];
        var (kaufen, i) = (stelle < JeSeite, stelle % JeSeite);
        var alt = (kaufen ? s.Kauf : s.Verkauf)[i];
        var belegt = s.Kauf.Concat(s.Verkauf).Select(b => b.Art).ToHashSet();
        var aus = new List<SuchPaket>();
        foreach (var art in (kaufen ? Kern : Raus).Where(a => !belegt.Contains(a)).Prepend(alt.Art))
            foreach (var zahl in Auswahl[art].Zahlen)
                foreach (var tage in Auswahl[art].Tage)
                    if (new SuchBedingung(art, zahl, tage) is var neu && neu != alt) aus.Add(Mit(s, stelle, neu));
        return aus;
    }

    /// <summary>Derselbe Satz eine Stufe daneben: die nächstkleinere und nächstgrößere Zahl, ebenso bei den Tagen.</summary>
    public static IEnumerable<SuchBedingung> Daneben(SuchBedingung b)
    {
        var (zahlen, tage) = Auswahl[b.Art];
        var (z, t) = (Array.IndexOf(zahlen, b.Zahl), Array.IndexOf(tage, b.Tage));
        if (z > 0) yield return b with { Zahl = zahlen[z - 1] };
        if (z + 1 < zahlen.Length) yield return b with { Zahl = zahlen[z + 1] };
        if (t > 0) yield return b with { Tage = tage[t - 1] };
        if (t + 1 < tage.Length) yield return b with { Tage = tage[t + 1] };
    }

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
            if (Reihe(s, z.Next(2 * JeSeite)) is { Count: > 0 } r) s = r[z.Next(r.Count)];
        return s;
    }

    private static SuchBedingung Eine(string art, Random z) => Auswahl[art] is var (zahlen, tage) ? new(art, zahlen[z.Next(zahlen.Length)], tage[z.Next(tage.Length)]) : null!;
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
    public static readonly int[] TageListe = [1, 3, 7, 14, 30, 50, 100, 200, 365];

    public Kerze[] K { get; }
    public int FeinAb { get; }
    /// <summary>Anfang und Ende der Zeiträume, aus denen gelernt wird.</summary>
    public (int Von, int Bis)[] Fenster { get; }
    public (int Von, int Bis) Pruefung { get; }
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

    /// <summary>Wo ein Satz zutrifft, je Kerze und nur aus Kursen bis zu ihr. Es gibt nur ein paar hundert verschiedene Sätze, deshalb wird jeder einmal gerechnet.
    /// null bei „gewinn“, „verlust“ und „dauer“: Die hängen am eigenen Kauf.</summary>
    public bool[]? Trifft(SuchBedingung b) => b.Art is "gewinn" or "verlust" or "dauer" ? null : _trifft.GetOrAdd(b, Rechnen);
    private readonly ConcurrentDictionary<SuchBedingung, bool[]> _trifft = new();
    private bool[] Rechnen(SuchBedingung b)
    {
        var ja = new bool[K.Length];
        var t = Array.IndexOf(TageListe, b.Tage);
        var (ab, schnitt, hoch, tief, f, tage) = (_ab[t], _schnitt[t], _hoch[t], _tief[t], b.Zahl / 100, (int)b.Zahl);
        for (var i = 0; i < ja.Length; i++)
        {
            var c = K[i].Close;
            ja[i] = b.Art switch
            {
                "fall" => ab[i] >= 0 && c <= K[ab[i]].Close * (1 - f),
                "stieg" => ab[i] >= 0 && c >= K[ab[i]].Close * (1 + f),
                "unter" => c <= schnitt[i] * (1 - f),
                "ueber" => c >= schnitt[i] * (1 + f),
                "hoch" => c <= hoch[i] * (1 - f),
                "tief" => c >= tief[i] * (1 + f),
                "ausbruch" => c >= hoch[i],
                "boden" => c <= tief[i],
                "serieab" => _serie[i] <= -tage,
                "serieauf" => _serie[i] >= tage,
                _ => throw new ArgumentException(b.Art),
            };
        }
        return ja;
    }

    /// <summary>Ein Paket, fertig zum Spielen: je Kerze, ob ein Verkaufssatz zutrifft, und die nächste, an der gekauft würde.</summary>
    public sealed class Plan(int n)
    {
        public SuchPaket P = null!;
        public readonly bool[] Raus = new bool[n];
        /// <summary>Gekauft wird nur, wenn nicht zugleich ein Verkaufssatz zutrifft: Sonst ginge es sofort wieder hinaus.</summary>
        public readonly int[] Rein = new int[n + 1];
        public bool[][] Kauf = [];
        public bool[]?[] Verkauf = [];
        public double Gewinn, Verlust, Dauer;
    }
    public Plan Planen(SuchPaket p, Plan? platz = null)
    {
        var n = K.Length;
        var x = platz is { } a && a.Raus.Length == n ? a : new Plan(n);
        (x.P, x.Kauf, x.Verkauf) = (p, [.. p.Kauf.Select(b => Trifft(b)!)], [.. p.Verkauf.Select(Trifft)]);
        (x.Gewinn, x.Verlust, x.Dauer) = (double.MaxValue, double.MaxValue, double.MaxValue);
        foreach (var b in p.Verkauf)
            if (b.Art == "gewinn") x.Gewinn = b.Zahl / 100; else if (b.Art == "verlust") x.Verlust = b.Zahl / 100; else if (b.Art == "dauer") x.Dauer = b.Tage * Tag;
        Array.Clear(x.Raus);
        foreach (var v in x.Verkauf)
            if (v is not null) for (var i = 0; i < n; i++) x.Raus[i] |= v[i];
        x.Rein[n] = n;
        for (var i = n - 1; i >= 0; i--)
        {
            var ja = false;
            if (!x.Raus[i]) foreach (var k in x.Kauf) ja |= k[i];
            x.Rein[i] = ja ? i : x.Rein[i + 1];
        }
        return x;
    }

    /// <summary>Ein Kauf oder Verkauf. Satz = Nummer des Satzes, der ihn ausgelöst hat (treffen mehrere zu, der erste).</summary>
    public sealed record Handel(double Ts, double Kurs, double Betrag, bool Kauf, int Satz);

    /// <summary>
    /// Ein Zeitraum mit Startgeld: Trifft ein Satz am Ende einer Kerze zu, wird zur Eröffnung der <b>nächsten</b> gehandelt. Verkauft wird immer alles. Gibt Ertrag,
    /// „sofort alles gekauft“ und den mittleren Anteil des Startgeldes in der Aktie zurück, alles als Bruchteil. <paramref name="genutzt"/> zählt je Satz seine Einsätze.
    /// </summary>
    public (double Ertrag, double Halten, double ImMarkt) Spielen(Plan p, (int Von, int Bis) f, double start, Func<double, double> gebuehr, Span<int> genutzt, List<Handel>? buch = null)
    {
        double geld = start, menge = 0, einsatz = 0, zeit = 0, frei = 0, seit = 0, ziel = 0, stopp = 0, ende = K[f.Bis].Ts;
        for (var i = f.Von; i < f.Bis; i++)
        {
            if (menge == 0)
            {
                while (i < f.Bis && K[i].Ts < frei) i++;
                if (i >= f.Bis || (i = p.Rein[i]) >= f.Bis) break;
            }
            else
            {
                var c = K[i].Close;
                if (p.Raus[i] || c >= ziel || c <= stopp || K[i].Ts - seit >= p.Dauer)
                {
                    var welcher = 0;
                    for (; welcher < p.Verkauf.Length - 1; welcher++)
                        if (p.Verkauf[welcher] is { } v ? v[i] : p.P.Verkauf[welcher].Art switch { "gewinn" => c >= ziel, "verlust" => c <= stopp, _ => K[i].Ts - seit >= p.Dauer }) break;
                    genutzt[p.Kauf.Length + welcher]++;
                    var (o, wert) = (K[i + 1], menge * K[i + 1].Open);
                    geld += wert - gebuehr(wert);
                    zeit -= einsatz * (ende - o.Ts);
                    buch?.Add(new(o.Ts, o.Open, wert, false, welcher));
                    (menge, einsatz, frei) = (0, 0, o.Ts + p.P.Pause * Tag);
                    continue;
                }
                if (K[i].Ts < frei || p.Rein[i] != i) continue;
            }
            var betrag = Math.Min(start * p.P.Teil, geld);
            var g = gebuehr(betrag);
            if (betrag < 25 || betrag <= 10 * g) { if (menge == 0) break; continue; }
            var k = K[i + 1];
            var satz = 0;
            while (satz < p.Kauf.Length - 1 && !p.Kauf[satz][i]) satz++;
            genutzt[satz]++;
            if (menge == 0) seit = k.Ts;
            menge += (betrag - g) / k.Open;
            geld -= betrag;
            einsatz += betrag;
            zeit += betrag * (ende - k.Ts);
            frei = k.Ts + p.P.Pause * Tag;
            (ziel, stopp) = (p.Gewinn == double.MaxValue ? double.MaxValue : einsatz / menge * (1 + p.Gewinn), p.Verlust == double.MaxValue ? 0 : einsatz / menge * (1 - p.Verlust));
            buch?.Add(new(k.Ts, k.Open, betrag, true, satz));
        }
        return ((geld + menge * K[f.Bis].Close) / start - 1, K[f.Bis].Close / K[f.Von + 1].Open - 1, zeit / start / (ende - K[f.Von].Ts));
    }

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    /// <summary>Ein Satz in Worten, ohne „Kaufen, wenn“ davor.</summary>
    public static string Text(SuchBedingung b)
    {
        var (p, t) = (b.Zahl.ToString("0", De), b.Tage == 1 ? "an einem Tag" : $"in {b.Tage} Tagen");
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
    /// <summary>Was an einer Stelle des Pakets steht (Stellen wie in SuchProfil.Reihe).</summary>
    public static string Text(SuchPaket s, int stelle) => stelle < SuchProfil.JeSeite ? Text(s.Kauf[stelle]) : stelle < 2 * SuchProfil.JeSeite ? Text(s.Verkauf[stelle - SuchProfil.JeSeite])
        : stelle == 2 * SuchProfil.JeSeite ? $"{(s.Teil * 100).ToString("0", De)} % des Startgeldes" : $"{s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")}";
    public static string Betrag(SuchPaket s) => $"Je Kauf {(s.Teil * 100).ToString("0", De)} % des Startgeldes, nach jedem Handel {s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")} Pause. Verkauft wird immer alles.";
}
