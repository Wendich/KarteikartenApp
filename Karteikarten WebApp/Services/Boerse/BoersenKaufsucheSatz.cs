using System.Globalization;
using System.Text.Json.Serialization;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Eine Bedingung eines Kaufsatzes. Die Zahl ist ein runder Prozentwert, bei „serieab“ und „serieauf“ die Zahl der Tage in Folge.</summary>
public sealed record SuchBedingung(string Art, double Zahl, int Tage);

/// <summary>Ein Kaufsatz der Dauersuche: eine oder zwei Bedingungen, der Kaufbetrag und die Pause danach. Verkauft wird nie.
/// Hat nichts mit den Kaufsätzen des Trainings zu tun (BoersenKaufSatz).</summary>
public sealed record SuchSatz(SuchBedingung[] Wenn, double Teil, double Pause)
{
    /// <summary>Welche Arten von Bedingungen vorkommen. Die Bestenliste behält je Mischung nur den besten Satz, sonst stünde dort zwölfmal fast derselbe.</summary>
    [JsonIgnore] public string Mischung => string.Join('+', Wenn.Select(b => b.Art).Order());
}

/// <summary>
/// Ein Profil der Dauersuche: welche Bedingungen es mischen darf und wonach es den besten Satz aussucht. Mindestens eine Bedingung muss aus dem Kern sein.
/// <para><b>Absichtlich grob:</b> Bis zum 29.12.2026 gab es drei Bedingungen, krumme Prozentzahlen und Schwankungsregeln. Heraus kamen Sätze, die nur zu wenigen alten
/// Tagen passten. Jetzt höchstens zwei Bedingungen, nur runde Zahlen, und jeder Satz muss in mindestens der Hälfte aller Zeiträume kaufen.</para>
/// </summary>
internal sealed record SuchProfil(string Name, string Info, string[] Kern, string[] Dazu, double[] Teile, double MinImMarkt, bool Vorsicht)
{
    private static readonly string[] Alle = ["fall", "stieg", "unter", "ueber", "hoch", "tief", "ausbruch", "boden", "serieab", "serieauf"];
    public static readonly SuchProfil[] Liste =
    [
        new("Vorsichtig", "Kleine Käufe. Es zählt das schlechteste Viertel aller Zeiträume.", Alle, [], [0.1, 0.2], 0.15, true),
        new("Rücksetzer", "Kauft nur, wenn der Kurs gefallen ist.", ["fall", "unter", "hoch", "boden", "serieab"], ["ueber"], [0.2, 0.25, 0.5], 0.2, false),
        new("Ausgewogen", "Darf alles mischen, mit mittleren Beträgen.", Alle, [], [0.2, 0.25], 0.25, false),
        new("Trend", "Kauft nur, wenn der Kurs steigt.", ["stieg", "ueber", "tief", "ausbruch", "serieauf"], [], [0.2, 0.25, 0.5], 0.2, false),
        new("Mutig", "Große Käufe, das Geld ist schnell angelegt.", Alle, [], [0.5, 1], 0.4, false),
    ];
    private static readonly double[] Pausen = [1, 3, 7, 14, 30];
    private static readonly double[] Prozente = [1, 2, 3, 5, 7, 10, 15, 20, 25, 30, 40, 50];
    private static readonly double[] Folge = [2, 3, 4, 5];
    /// <summary>„Vom Hoch aus einem Tag“ oder „Schnitt aus drei Tagen“ sagt nichts: Diese Arten gibt es erst ab einer Woche.</summary>
    private static readonly int[] Lang = [.. SuchMarkt.TageListe.Where(t => t >= 7)];
    private readonly string[] _arten = [.. Kern, .. Dazu];

    private static double[] Zahlen(string art) => art switch { "serieab" or "serieauf" => Folge, "ausbruch" or "boden" => [0], "unter" or "ueber" => [0, .. Prozente], _ => Prozente };
    private static int[] TageVon(string art) => art switch { "serieab" or "serieauf" => [1], "fall" or "stieg" => SuchMarkt.TageListe, _ => Lang };
    private static readonly Dictionary<string, (double[] Zahlen, int[] Tage)> Auswahl = Alle.ToDictionary(a => a, a => (Zahlen(a), TageVon(a)));

    public bool Passt(SuchSatz s) => s.Wenn.Any(b => Kern.Contains(b.Art));

    public SuchSatz Wuerfeln(Random z)
    {
        var b = Eine(z, Kern);
        SuchBedingung[] wenn = z.Next(2) == 0 && Eine(z, _arten) is var c && c.Art != b.Art ? [b, c] : [b];
        return new(wenn, Teile[z.Next(Teile.Length)], Pausen[z.Next(Pausen.Length)]);
    }

    /// <summary>Ein Nachbar eines guten Satzes: eine oder zwei Stellen eine Stufe verändert.</summary>
    public SuchSatz Abwandeln(SuchSatz s, Random z)
    {
        var vorher = s;
        for (var n = z.Next(1, 3); n > 0; n--)
        {
            var i = z.Next(s.Wenn.Length);
            var b = s.Wenn[i];
            SuchBedingung[] Mit(SuchBedingung neu) => [.. s.Wenn.Select((x, j) => j == i ? neu : x)];
            s = z.Next(6) switch
            {
                0 or 1 => s with { Wenn = Mit(b with { Zahl = Daneben(Auswahl[b.Art].Zahlen, b.Zahl, z) }) },
                2 => s with { Wenn = Mit(b with { Tage = Daneben(Auswahl[b.Art].Tage, b.Tage, z) }) },
                3 => s with { Teil = Teile[z.Next(Teile.Length)] },
                4 => s with { Pause = Daneben(Pausen, s.Pause, z) },
                _ => s.Wenn.Length > 1 ? s with { Wenn = [s.Wenn[1 - i]] } : Eine(z, _arten) is var c && c.Art != b.Art ? s with { Wenn = [b, c] } : s,
            };
        }
        return Passt(s) ? s : vorher;
    }

    private static T Daneben<T>(T[] liste, T wert, Random z) => liste[Math.Clamp(Array.IndexOf(liste, wert) + (z.Next(2) == 0 ? -1 : 1), 0, liste.Length - 1)];
    private static SuchBedingung Eine(Random z, string[] arten)
    {
        var art = arten[z.Next(arten.Length)];
        var (zahlen, tage) = Auswahl[art];
        return new(art, zahlen[z.Next(zahlen.Length)], tage[z.Next(tage.Length)]);
    }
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
            var (ab, schnitt, hoch, tief, f, tage) = (_ab[t], _schnitt[t], _hoch[t], _tief[t], b.Zahl / 100, (int)b.Zahl);
            switch (b.Art)
            {
                case "fall": for (var i = 0; i < n; i++) ja[i] &= ab[i] >= 0 && K[i].Close <= K[ab[i]].Close * (1 - f); break;
                case "stieg": for (var i = 0; i < n; i++) ja[i] &= ab[i] >= 0 && K[i].Close >= K[ab[i]].Close * (1 + f); break;
                case "unter": for (var i = 0; i < n; i++) ja[i] &= K[i].Close <= schnitt[i] * (1 - f); break;
                case "ueber": for (var i = 0; i < n; i++) ja[i] &= K[i].Close >= schnitt[i] * (1 + f); break;
                case "hoch": for (var i = 0; i < n; i++) ja[i] &= K[i].Close <= hoch[i] * (1 - f); break;
                case "tief": for (var i = 0; i < n; i++) ja[i] &= K[i].Close >= tief[i] * (1 + f); break;
                case "ausbruch": for (var i = 0; i < n; i++) ja[i] &= K[i].Close >= hoch[i]; break;
                case "boden": for (var i = 0; i < n; i++) ja[i] &= K[i].Close <= tief[i]; break;
                case "serieab": for (var i = 0; i < n; i++) ja[i] &= _serie[i] <= -tage; break;
                default: for (var i = 0; i < n; i++) ja[i] &= _serie[i] >= tage; break;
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
    /// <summary>Der Satz in Worten.</summary>
    public static string Text(SuchSatz s)
    {
        static string Eine(SuchBedingung b)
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
                _ => $"der Kurs {p} Tage in Folge gestiegen ist",
            };
        }
        return $"Kaufen, wenn {string.Join(" und ", s.Wenn.Select(Eine))}. Je Kauf {(s.Teil * 100).ToString("0", De)} % des Startgeldes, danach {s.Pause.ToString("0", De)} {(s.Pause == 1 ? "Tag" : "Tage")} Pause.";
    }
}
