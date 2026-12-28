using System.Globalization;
using System.Text.Json.Serialization;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Ein Kaufsatz der Depot-Prognose: wann vom freien Geld gekauft wird, wie viel auf einmal und wie lange danach Pause ist. Verkauft wird nie.
/// Die Stärke ist ein Vielfaches der üblichen Bewegung des Papiers in dieser Zeit. Hat nichts mit den Kaufsätzen des Trainings zu tun (BoersenKaufSatz).
/// </summary>
public sealed record PrognoseSatz(string Art, double Staerke, int Tage, string? Art2, double Staerke2, int Tage2, double Teil, int Pause)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static string Bedingung(string art, double staerke, int tage)
    {
        var f = staerke.ToString("0.0", De);
        return art switch
        {
            "hoch" => $"der Kurs mindestens das {f}-Fache einer üblichen Monatsbewegung unter seinem 52-Wochen-Hoch liegt",
            "fall" => $"der Kurs in {tage} Tagen um mindestens das {f}-Fache seiner üblichen Bewegung gefallen ist",
            "stieg" => $"der Kurs in {tage} Tagen um mindestens das {f}-Fache seiner üblichen Bewegung gestiegen ist",
            "ueber" => $"der Kurs klar über seinem {tage}-Tage-Schnitt liegt ({f}-fache übliche Bewegung)",
            _ => $"der Kurs klar unter seinem {tage}-Tage-Schnitt liegt ({f}-fache übliche Bewegung)",
        };
    }

    [JsonIgnore]
    public string Text => $"Kaufen, wenn {Bedingung(Art, Staerke, Tage)}{(Art2 is null ? "" : $" und {Bedingung(Art2, Staerke2, Tage2)}")}. "
        + $"Je Kauf {(Teil * 100).ToString("0", De)} % des freien Geldes, danach bei diesem Wert {Pause} {(Pause == 1 ? "Tag" : "Tage")} Pause.";
}

/// <summary>Ein Profil der Depot-Prognose: welche Kaufsätze es probieren darf und wonach es den besten aussucht.</summary>
internal sealed record PrognoseProfil(string Id, string Name, string Info, string[] Arten, double TeilVon, double TeilBis, double MinImMarkt, bool Vorsicht)
{
    private static readonly string[] Alle = ["hoch", "fall", "stieg", "ueber", "unter"];
    public static readonly PrognoseProfil[] Liste =
    [
        new("vorsicht", "Vorsichtig", "Kleine Käufe. Gewinnt der Satz, dessen schlechtestes Viertel am wenigsten verliert.", Alle, 0.03, 0.1, 0.15, true),
        new("ruecksetzer", "Rücksetzer", "Kauft nur, wenn ein Kurs gefallen ist.", ["hoch", "fall", "unter"], 0.05, 0.3, 0.25, false),
        new("ausgewogen", "Ausgewogen", "Darf jede Art von Kaufsatz probieren, mit mittleren Beträgen.", Alle, 0.08, 0.25, 0.3, false),
        new("trend", "Trend", "Kauft nur, was gerade steigt.", ["stieg", "ueber"], 0.05, 0.3, 0.25, false),
        new("mutig", "Mutig", "Große Käufe, das freie Geld ist schnell angelegt.", Alle, 0.25, 0.6, 0.5, false),
    ];
    private static readonly int[] Tage = [2, 3, 5, 7, 10, 14, 21, 30, 45, 60, 90];

    public PrognoseSatz Wuerfeln(Random z)
    {
        var (a, s, t) = Teil(z);
        var zwei = z.NextDouble() < 0.4;
        var (a2, s2, t2) = Teil(z);
        return new(a, s, t, zwei ? a2 : null, zwei ? s2 : 0, zwei ? t2 : 0, Runden(TeilVon + z.NextDouble() * (TeilBis - TeilVon)), z.Next(1, 16));
    }

    /// <summary>Ein Nachbar eines guten Satzes: eine oder zwei Stellen verändert.</summary>
    public PrognoseSatz Abwandeln(PrognoseSatz s, Random z)
    {
        for (var n = z.Next(1, 3); n > 0; n--)
            s = z.Next(6) switch
            {
                0 => s with { Staerke = Stufe(s.Staerke + z.NextDouble() - 0.5) },
                1 => s with { Tage = Tage[z.Next(Tage.Length)] },
                2 => s with { Teil = Runden(Math.Clamp(s.Teil * (0.7 + 0.6 * z.NextDouble()), TeilVon, TeilBis)) },
                3 => s with { Pause = Math.Clamp(s.Pause + z.Next(-3, 4), 1, 15) },
                4 when s.Art2 is not null => s with { Staerke2 = Stufe(s.Staerke2 + z.NextDouble() - 0.5) },
                4 or 5 when s.Art2 is not null => s with { Art2 = null, Staerke2 = 0, Tage2 = 0 },
                _ => Teil(z) is var (a, st, t) ? s with { Art2 = a, Staerke2 = st, Tage2 = t } : s,
            };
        return s;
    }

    private (string, double, int) Teil(Random z) => (Arten[z.Next(Arten.Length)], Stufe(z.NextDouble() * 3), Tage[z.Next(Tage.Length)]);
    private static double Stufe(double x) => Math.Clamp(Math.Round(x, 1), 0.1, 4);
    private static double Runden(double x) => Math.Round(x, 2);
}

/// <summary>
/// Tageskurse aller Werte eines Depots in der Währung des Spiels, je Kalendertag ein Platz, der letzte ist heute. An geschlossenen Tagen gilt der
/// letzte Kurs weiter, gekauft wird dort nicht. Vor dem ersten Kurs steht NaN: Jeder Vergleich damit ist falsch, es wird also auch nicht gekauft.
/// </summary>
internal sealed class PrognoseMarkt
{
    /// <summary>So lang ist die Prognose, und so weit zurück liegen die Tage, an denen sie durchgespielt wird.</summary>
    public const int Laenge = 30, Jahr = 365;
    /// <summary>Die letzten Tage dienen nur zur Gegenprobe. Kein Zeitraum, nach dem ausgesucht wird, reicht hinein.</summary>
    public const int Gegenprobe = 90;
    public const int Tage = 2 * Jahr + 10;

    public required string[] Symbole { get; init; }
    public required int Heute { get; init; }
    public required double[][] Kurs { get; init; }
    public required bool[][] Frisch { get; init; }
    private double[][] _summe = [], _hoch = [], _bewegung = [];
    public int Letzter => Tage - 1;
    /// <summary>Alle Starttage eines Jahres; die vor <see cref="LernBis"/> zählen beim Aussuchen, die ab <see cref="ProbeAb"/> nur bei der Gegenprobe.</summary>
    public int Ab => Letzter - Jahr;
    public int Bis => Letzter - Laenge;
    public int LernBis => Letzter - Gegenprobe - Laenge;
    public int ProbeAb => Letzter - Gegenprobe;

    public static PrognoseMarkt Bauen(IReadOnlyList<(string Symbol, IReadOnlyList<Kerze> Kerzen, IReadOnlyList<Kerze>? Fx)> werte, int heute)
    {
        double[] Reihe(IReadOnlyList<Kerze> k, bool[]? frisch)
        {
            var aus = new double[Tage];
            Array.Fill(aus, double.NaN);
            foreach (var x in k)
            {
                var t = (int)Math.Floor(x.Ts / 86400) - heute + Tage - 1;
                if (t is < 0 or >= Tage || !(x.Close > 0)) continue;
                aus[t] = x.Close;
                frisch?[t] = true;
            }
            for (var i = 1; i < Tage; i++) if (double.IsNaN(aus[i])) aus[i] = aus[i - 1];
            return aus;
        }
        var kurs = new double[werte.Count][];
        var frisch = new bool[werte.Count][];
        for (var j = 0; j < werte.Count; j++)
        {
            kurs[j] = Reihe(werte[j].Kerzen, frisch[j] = new bool[Tage]);
            if (werte[j].Fx is not { } f) continue;
            var fx = Reihe(f, null);
            for (var i = 0; i < Tage; i++) kurs[j][i] *= fx[i];
        }
        var m = new PrognoseMarkt { Symbole = [.. werte.Select(x => x.Symbol)], Heute = heute, Kurs = kurs, Frisch = frisch };
        m.Vorrechnen();
        return m;
    }

    private void Vorrechnen()
    {
        _summe = new double[Symbole.Length][]; _hoch = new double[Symbole.Length][]; _bewegung = new double[Symbole.Length][];
        for (var j = 0; j < Symbole.Length; j++)
        {
            var k = Kurs[j];
            var (summe, hoch, bewegung) = (new double[Tage + 1], new double[Tage], new double[Tage]);
            for (var i = 0; i < Tage; i++) summe[i + 1] = summe[i] + (double.IsNaN(k[i]) ? 0 : k[i]);
            for (var i = 0; i < Tage; i++)
            {
                hoch[i] = double.NaN; bewegung[i] = double.NaN;
                if (i < Ab || double.IsNaN(k[i])) continue;
                hoch[i] = k[i];
                for (var h = Math.Max(0, i - Jahr); h < i; h++) if (k[h] > hoch[i]) hoch[i] = k[h];
                if (double.IsNaN(k[i - 90])) continue;
                double q = 0;
                for (var h = i - 89; h <= i; h++) { var r = Math.Log(k[h] / k[h - 1]); q += r * r; }
                bewegung[i] = Math.Sqrt(q / 90);
            }
            (_summe[j], _hoch[j], _bewegung[j]) = (summe, hoch, bewegung);
        }
    }

    private bool Trifft(int j, int i, string art, double staerke, int tage)
    {
        var k = Kurs[j];
        var p = staerke * _bewegung[j][i] * Math.Sqrt(art == "hoch" ? 30 : tage);
        if (double.IsNaN(p)) return false;
        double Schnitt() => (_summe[j][i + 1] - _summe[j][i + 1 - tage]) / tage;
        return art switch
        {
            "hoch" => k[i] <= _hoch[j][i] * (1 - p),
            "fall" => k[i] <= k[i - tage] * (1 - p),
            "stieg" => k[i] >= k[i - tage] * (1 + p),
            "ueber" => k[i] >= Schnitt() * (1 + p),
            _ => k[i] <= Schnitt() * (1 - p),
        };
    }

    /// <summary>An welchen Tagen der Satz bei welchem Wert zutrifft, jeder Tag nur aus Kursen bis dahin.</summary>
    public bool[][] Signale(PrognoseSatz s)
    {
        var aus = new bool[Symbole.Length][];
        for (var j = 0; j < aus.Length; j++)
        {
            aus[j] = new bool[Tage];
            for (var i = Ab; i < Tage; i++)
                aus[j][i] = Trifft(j, i, s.Art, s.Staerke, s.Tage) && (s.Art2 is null || Trifft(j, i, s.Art2, s.Staerke2, s.Tage2));
        }
        return aus;
    }

    /// <summary>
    /// Spielt das freie Geld ab einem Starttag durch. Trifft der Satz am Abend zu, wird zum Schluss des <b>nächsten</b> Handelstages gekauft.
    /// Gibt das Geld am Ende zurück (Käufe zum Kurs, Rest bar) und wie viel davon im Mittel angelegt war.
    /// </summary>
    public (double Ende, double ImMarkt) Spielen(PrognoseSatz s, bool[][] signal, int start, int laenge, double frei, bool[] erlaubt, Func<double, double> gebuehr, double[]? weg = null)
    {
        var n = Symbole.Length;
        Span<double> menge = stackalloc double[n];
        Span<int> pause = stackalloc int[n];
        Span<bool> vorgemerkt = stackalloc bool[n];
        menge.Clear(); pause.Clear(); vorgemerkt.Clear();
        double geld = frei, angelegt = 0;
        weg?[0] = frei;
        for (var d = 0; d <= laenge; d++)
        {
            var i = start + d;
            // Reicht das Geld nicht für alle, soll nicht immer derselbe Wert zuerst drankommen.
            for (var x = 0; x < n; x++)
            {
                var j = (x + start) % n;
                if (d > 0 && vorgemerkt[j] && Frisch[j][i])
                {
                    vorgemerkt[j] = false;
                    var betrag = Math.Min(frei * s.Teil, geld);
                    var g = gebuehr(betrag);
                    if (betrag >= 25 && betrag > 20 * g)
                    {
                        menge[j] += (betrag - g) / Kurs[j][i];
                        geld -= betrag;
                        pause[j] = d + s.Pause;
                    }
                }
                if (erlaubt[j] && !vorgemerkt[j] && d >= pause[j] && signal[j][i]) vorgemerkt[j] = true;
            }
            if (d == 0) continue;
            angelegt += 1 - geld / frei;
            if (weg is not null) weg[d] = geld + Wert(menge, i);
        }
        return (geld + Wert(menge, start + laenge), angelegt / Math.Max(1, laenge));
    }

    private double Wert(ReadOnlySpan<double> menge, int i)
    {
        double w = 0;
        for (var j = 0; j < menge.Length; j++) if (menge[j] > 0) w += menge[j] * Kurs[j][i];
        return w;
    }

    /// <summary>Was aus den heutigen Beständen geworden wäre, hätte man sie an diesem Tag so gehabt und nur gehalten.</summary>
    public double Bestand(double[] werte, int start, int d)
    {
        double w = 0;
        for (var j = 0; j < werte.Length; j++)
            if (werte[j] > 0) w += double.IsNaN(Kurs[j][start]) ? werte[j] : werte[j] * Kurs[j][start + d] / Kurs[j][start];
        return w;
    }

    /// <summary>Zum Vergleich: das freie Geld am ersten Tag gleichmäßig in alle Werte, ohne Gebühren.</summary>
    public double SofortGekauft(bool[] erlaubt, int start)
    {
        double summe = 0; var n = 0;
        for (var j = 0; j < erlaubt.Length; j++)
            if (erlaubt[j] && !double.IsNaN(Kurs[j][start])) { summe += Kurs[j][start + Laenge] / Kurs[j][start] - 1; n++; }
        return n > 0 ? summe / n : 0;
    }
}
