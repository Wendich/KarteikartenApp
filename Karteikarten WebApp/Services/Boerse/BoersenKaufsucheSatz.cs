using System.Globalization;
using System.Text.Json.Serialization;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Eine Bedingung eines Kaufsatzes. Die Stärke ist ein Vielfaches der üblichen Bewegung der Aktie, bei „ruhig“ und „unruhig“ der üblichen Schwankung.</summary>
public sealed record SuchBedingung(string Art, double Staerke, int Tage);

/// <summary>Ein Kaufsatz der Dauersuche: ein bis drei Bedingungen, die alle zutreffen müssen, der Kaufbetrag und die Pause danach. Verkauft wird nie.
/// Hat nichts mit den Kaufsätzen des Trainings zu tun (BoersenKaufSatz).</summary>
public sealed record SuchSatz(SuchBedingung[] Wenn, double Teil, double Pause)
{
    /// <summary>Welche Arten von Bedingungen vorkommen. Die Bestenliste behält je Mischung nur den besten Satz, sonst stünde dort zwölfmal fast derselbe.</summary>
    [JsonIgnore] public string Mischung => string.Join('+', Wenn.Select(b => b.Art).Order());
}

/// <summary>Ein Profil der Dauersuche: welche Bedingungen es mischen darf und wonach es den besten Satz aussucht.</summary>
internal sealed record SuchProfil(string Name, string Info, string[] Arten, double TeilVon, double TeilBis, double MinImMarkt, bool Vorsicht)
{
    private static readonly string[] Alle = ["fall", "stieg", "unter", "ueber", "hoch", "tief", "ausbruch", "boden", "ruhig", "unruhig"];
    public static readonly SuchProfil[] Liste =
    [
        new("Vorsichtig", "Kleine Käufe. Es zählt das schlechteste Viertel aller Zeiträume.", Alle, 0.05, 0.2, 0.15, true),
        new("Rücksetzer", "Kauft nur, wenn der Kurs gefallen ist.", ["fall", "unter", "hoch", "boden", "ruhig", "unruhig"], 0.1, 0.5, 0.2, false),
        new("Ausgewogen", "Darf alles mischen, mit mittleren Beträgen.", Alle, 0.1, 0.4, 0.3, false),
        new("Trend", "Kauft nur, wenn der Kurs steigt.", ["stieg", "ueber", "tief", "ausbruch", "ruhig", "unruhig"], 0.1, 0.5, 0.2, false),
        new("Mutig", "Große Käufe, das Geld ist schnell angelegt.", Alle, 0.5, 1, 0.45, false),
    ];
    private static readonly double[] Pausen = [0, 0.5, 1, 2, 3, 5, 7, 10, 14, 21];

    public SuchSatz Wuerfeln(Random z)
    {
        var n = z.Next(10) switch { < 3 => 1, < 7 => 2, _ => 3 };
        return new([.. Enumerable.Range(0, n).Select(_ => Eine(z)).DistinctBy(b => b.Art)], Teil(z), Pausen[z.Next(Pausen.Length)]);
    }

    /// <summary>Ein Nachbar eines guten Satzes: eine oder zwei Stellen verändert.</summary>
    public SuchSatz Abwandeln(SuchSatz s, Random z)
    {
        for (var n = z.Next(1, 3); n > 0; n--)
        {
            var i = z.Next(s.Wenn.Length);
            SuchBedingung[] Mit(SuchBedingung b) => [.. s.Wenn.Select((x, j) => j == i ? b : x)];
            s = z.Next(7) switch
            {
                0 or 1 => s with { Wenn = Mit(s.Wenn[i] with { Staerke = Stufe(s.Wenn[i].Staerke + z.NextDouble() - 0.5) }) },
                2 => s with { Wenn = Mit(s.Wenn[i] with { Tage = SuchMarkt.TageListe[z.Next(SuchMarkt.TageListe.Length)] }) },
                3 => s with { Teil = Teil(z) },
                4 => s with { Pause = Pausen[z.Next(Pausen.Length)] },
                5 when s.Wenn.Length > 1 => s with { Wenn = [.. s.Wenn.Where((_, j) => j != i)] },
                _ => Eine(z) is var b && s.Wenn.Length < 3 && s.Wenn.All(x => x.Art != b.Art) ? s with { Wenn = [.. s.Wenn, b] } : s,
            };
        }
        return s;
    }

    private SuchBedingung Eine(Random z) => new(Arten[z.Next(Arten.Length)], Stufe(z.NextDouble() * 3), SuchMarkt.TageListe[z.Next(SuchMarkt.TageListe.Length)]);
    private double Teil(Random z) => Math.Round(TeilVon + z.NextDouble() * (TeilBis - TeilVon), 2);
    private static double Stufe(double x) => Math.Clamp(Math.Round(x, 1), 0.1, 4);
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
    public static readonly int[] TageListe = [1, 2, 3, 5, 7, 10, 14, 21, 30, 45, 60, 90, 120, 200, 365];

    public Kerze[] K { get; }
    public int FeinAb { get; }
    /// <summary>Anfang und Ende der Zeiträume, aus denen gelernt wird.</summary>
    public (int Von, int Bis)[] Fenster { get; }
    public (int Von, int Bis) Pruefung { get; }
    private readonly double[] _bewegung;
    private readonly int[][] _ab;
    private readonly double[][] _schnitt, _hoch, _tief, _unruhe;

    public SuchMarkt(IReadOnlyList<Kerze> tage, IReadOnlyList<Kerze> stunden)
    {
        var fein = Vierstunden(stunden);
        // An dem Tag, an dem die Stundenkurse beginnen, wäre der Tageskurs doppelt.
        var grenze = fein.Count > 0 ? Math.Floor(fein[0].Ts / Tag) * Tag : double.MaxValue;
        var grob = tage.Where(k => k.Close > 0 && k.Open > 0 && k.Ts < grenze).OrderBy(k => k.Ts).ToArray();
        K = [.. grob, .. fein];
        FeinAb = grob.Length;
        var n = K.Length;
        var summe = new double[n + 1]; var quadrat = new double[n + 1];
        for (var i = 0; i < n; i++)
        {
            summe[i + 1] = summe[i] + K[i].Close;
            var r = i > 0 ? Math.Log(K[i].Close / K[i - 1].Close) : 0;
            quadrat[i + 1] = quadrat[i] + r * r;
        }
        var m = TageListe.Length;
        (_ab, _schnitt, _hoch, _tief, _unruhe) = (new int[m][], new double[m][], new double[m][], new double[m][], new double[m][]);
        for (var t = 0; t < m; t++)
        {
            var (ab, schnitt, hoch, tief, unruhe) = (new int[n], new double[n], new double[n], new double[n], new double[n]);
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
                unruhe[i] = fehlt ? double.NaN : Math.Sqrt((quadrat[i + 1] - quadrat[a + 1]) / ((K[i].Ts - K[a].Ts) / Tag));
            }
            (_ab[t], _schnitt[t], _hoch[t], _tief[t], _unruhe[t]) = (ab, schnitt, hoch, tief, unruhe);
        }
        _bewegung = _unruhe[Array.IndexOf(TageListe, 90)];

        if (n == 0) { Fenster = []; return; }
        var ende = K[^1].Ts - PruefTage * Tag;
        Pruefung = (Bei(ende), n - 1);
        var f = new List<(int, int)>();
        for (var b = ende; b - PruefTage * Tag >= ende - LernTage * Tag; b -= Schritt * Tag)
        {
            var (von, bis) = (Bei(b - PruefTage * Tag), Bei(b));
            if (von < 0 || double.IsNaN(_bewegung[von])) break;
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

    private double Prozent(SuchBedingung b, int i) => b.Staerke * _bewegung[i] * Math.Sqrt(b.Tage) * (b.Art is "unter" or "ueber" ? 0.5 : 1);
    /// <summary>Grenze für „ruhig“ (0,5 bis 1) und „unruhig“ (1 bis 2) als Vielfaches der üblichen Schwankung.</summary>
    private static double Ruhe(SuchBedingung b) => b.Art == "ruhig" ? 1 - b.Staerke / 8 : 1 + b.Staerke / 4;

    /// <summary>
    /// Je Kerze die nächste ab ihr, an der alle Bedingungen zutreffen. Jede Kerze wird nur aus Kursen bis zu ihr beurteilt.
    /// </summary>
    public int[] Naechste(SuchSatz s, int[]? platz = null)
    {
        var n = K.Length;
        var aus = platz ?? new int[n + 1];
        Span<bool> ja = n <= 16384 ? stackalloc bool[n] : new bool[n];
        ja.Fill(true);
        foreach (var b in s.Wenn)
        {
            var t = Array.IndexOf(TageListe, b.Tage);
            var (ab, schnitt, hoch, tief, unruhe, jahr) = (_ab[t], _schnitt[t], _hoch[t], _tief[t], _unruhe[t], _bewegung);
            var f = b.Staerke * Math.Sqrt(b.Tage) * (b.Art is "unter" or "ueber" ? 0.5 : 1);
            var ruhe = Ruhe(b);
            switch (b.Art)
            {
                case "fall": for (var i = 0; i < n; i++) ja[i] &= ab[i] >= 0 && K[i].Close <= K[ab[i]].Close * (1 - f * jahr[i]); break;
                case "stieg": for (var i = 0; i < n; i++) ja[i] &= ab[i] >= 0 && K[i].Close >= K[ab[i]].Close * (1 + f * jahr[i]); break;
                case "unter": for (var i = 0; i < n; i++) ja[i] &= K[i].Close <= schnitt[i] * (1 - f * jahr[i]); break;
                case "ueber": for (var i = 0; i < n; i++) ja[i] &= K[i].Close >= schnitt[i] * (1 + f * jahr[i]); break;
                case "hoch": for (var i = 0; i < n; i++) ja[i] &= K[i].Close <= hoch[i] * (1 - f * jahr[i]); break;
                case "tief": for (var i = 0; i < n; i++) ja[i] &= K[i].Close >= tief[i] * (1 + f * jahr[i]); break;
                case "ausbruch": for (var i = 0; i < n; i++) ja[i] &= K[i].Close >= hoch[i]; break;
                case "boden": for (var i = 0; i < n; i++) ja[i] &= K[i].Close <= tief[i]; break;
                case "ruhig": for (var i = 0; i < n; i++) ja[i] &= unruhe[i] <= jahr[i] * ruhe; break;
                default: for (var i = 0; i < n; i++) ja[i] &= unruhe[i] >= jahr[i] * ruhe; break;
            }
        }
        aus[n] = n;
        for (var i = n - 1; i >= 0; i--) aus[i] = ja[i] ? i : aus[i + 1];
        return aus;
    }

    public sealed record Kauf(double Ts, double Kurs, double Betrag);

    /// <summary>
    /// Ein Zeitraum mit Startgeld: Trifft der Satz am Ende einer Kerze zu, wird zur Eröffnung der <b>nächsten</b> gekauft. Gibt Ertrag, „sofort alles gekauft“
    /// und den mittleren Anteil des Geldes in der Aktie zurück, alles als Bruchteil.
    /// </summary>
    public (double Ertrag, double Halten, double ImMarkt) Spielen(SuchSatz s, int[] naechste, (int Von, int Bis) f, double start, Func<double, double> gebuehr, List<Kauf>? buch = null)
    {
        double geld = start, menge = 0, anteil = 0, dauer = K[f.Bis].Ts - K[f.Von].Ts;
        for (var i = naechste[f.Von]; i < f.Bis; i = naechste[i])
        {
            var betrag = Math.Min(start * s.Teil, geld);
            var g = gebuehr(betrag);
            if (betrag < 25 || betrag <= 10 * g) break;
            var k = K[i + 1];
            menge += (betrag - g) / k.Open;
            geld -= betrag;
            anteil += betrag / start * (K[f.Bis].Ts - k.Ts) / dauer;
            buch?.Add(new(k.Ts, k.Open, betrag));
            // Pause; mindestens bis zur Kerze des Kaufs
            i++;
            while (i < f.Bis && K[i].Ts < k.Ts + s.Pause * Tag) i++;
        }
        return ((geld + menge * K[f.Bis].Close) / start - 1, K[f.Bis].Close / K[f.Von + 1].Open - 1, anteil);
    }

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    /// <summary>Der Satz in Worten. Die Prozentzahlen gelten für heute: Sie wachsen und schrumpfen mit der Unruhe der Aktie.</summary>
    public string Text(SuchSatz s)
    {
        string Eine(SuchBedingung b)
        {
            var (p, t) = ((Prozent(b, K.Length - 1) * 100).ToString("0.0", De), b.Tage == 1 ? "am letzten Tag" : $"in den letzten {b.Tage} Tagen");
            return b.Art switch
            {
                "fall" => $"der Kurs {t} um mindestens {p} % gefallen ist",
                "stieg" => $"der Kurs {t} um mindestens {p} % gestiegen ist",
                "unter" => $"der Kurs mindestens {p} % unter seinem {b.Tage}-Tage-Schnitt liegt",
                "ueber" => $"der Kurs mindestens {p} % über seinem {b.Tage}-Tage-Schnitt liegt",
                "hoch" => $"der Kurs mindestens {p} % unter seinem höchsten Stand aus {b.Tage} {(b.Tage == 1 ? "Tag" : "Tagen")} liegt",
                "tief" => $"der Kurs mindestens {p} % über seinem tiefsten Stand aus {b.Tage} {(b.Tage == 1 ? "Tag" : "Tagen")} liegt",
                "ausbruch" => $"der Kurs so hoch steht wie {t} nicht",
                "boden" => $"der Kurs so tief steht wie {t} nicht",
                "ruhig" => $"die Aktie {t} höchstens {(Ruhe(b) * 100).ToString("0", De)} % so stark schwankte wie üblich",
                _ => $"die Aktie {t} mindestens {(Ruhe(b) * 100).ToString("0", De)} % so stark schwankte wie üblich",
            };
        }
        var pause = s.Pause == 0 ? "ohne Pause" : s.Pause < 1 ? "danach 12 Stunden Pause" : $"danach {s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")} Pause";
        return $"Kaufen, wenn {string.Join(" und ", s.Wenn.Select(Eine))}. Je Kauf {(s.Teil * 100).ToString("0", De)} % des Startgeldes, {pause}.";
    }
}
