using Karteikarten_WebApp.Services.Boerse;

/// Das neue Verfahren „Zielbestand“. ALLE Zahlen hier wurden vor dem ersten Lauf festgelegt und
/// danach nicht mehr angefasst – sonst wäre der Vergleich nichts wert.
///   modell      gemeinsames Ridge-Modell über alle Papiere sagt die Rendite der nächsten 20 Tage
///               voraus; Bestand = halbe Kelly-Größe (Erwartung / (2 × Schwankung²)), 0 bis 100 %
///   regel       kein Lernen: Anteil der positiven Trends (60/120/250 Tage) × Schwankungsdeckel
///   schwankung  nur der Schwankungsdeckel: min(1, 25 % / Jahresschwankung) – die Gegenprobe
sealed class Papier(string sym, List<Kerze> k, BoersenMeta meta, int jahr)
{
    public string Sym => sym; public List<Kerze> K => k; public BoersenMeta Meta => meta; public int Jahr => jahr;
    public double[] Sig = [];        // Tagesschwankung, nur aus Vergangenem
    public double[]?[] X = [];       // Merkmale je Tag
    public const int Weit = 20, Vor = 251;

    public void Vorbereiten(Papier? markt)
    {
        var n = k.Count; Sig = new double[n]; X = new double[]?[n];
        double kurz = 0, lang = 0; var ak = 1 - Math.Pow(.5, 1 / 20.0); var al = 1 - Math.Pow(.5, 1 / 180.0);
        for (var i = 1; i < n; i++)
        {
            var r = Math.Clamp(Math.Log(k[i].Close / k[i - 1].Close), -.35, .35); var q = r * r;
            if (i == 1) kurz = lang = q; else { kurz += ak * (q - kurz); lang += al * (q - lang); }
            Sig[i] = Math.Max(Math.Sqrt(.7 * kurz + .3 * lang), .08 / Math.Sqrt(jahr));
        }
        var mi = 0;
        for (var i = Vor; i < n; i++)
        {
            double T(int w) => Math.Clamp(Math.Log(k[i].Close / k[i - w].Close) / (Sig[i] * Math.Sqrt(w)), -3, 3);
            double hoch = 0; for (var j = i - 250; j <= i; j++) hoch = Math.Max(hoch, k[j].Close);
            double m60 = 0, m250 = 0, mv = 0;
            if (markt != null)
            {
                // Letzte Marktkerze, die nicht nach dieser Kerze liegt
                while (mi + 1 < markt.K.Count && markt.K[mi + 1].Ts <= k[i].Ts) mi++;
                if (mi >= Vor)
                {
                    double M(int w) => Math.Clamp(Math.Log(markt.K[mi].Close / markt.K[mi - w].Close) / (markt.Sig[mi] * Math.Sqrt(w)), -3, 3);
                    m60 = M(60); m250 = M(250); mv = Math.Log(markt.Sig[mi] * Math.Sqrt(jahr) / .2);
                }
            }
            X[i] = [T(5), T(20), T(60), T(120), T(250),
                Math.Clamp(Math.Log(k[i].Close / hoch) / (Sig[i] * Math.Sqrt(250)), -3, 0),
                Math.Log(Sig[i] * Math.Sqrt(jahr) / .3), m60, m250, mv];
        }
    }
    public double Trend(int i) => (new[] { 60, 120, 250 }).Count(w => k[i].Close > k[i - w].Close) / 3.0;
}

sealed class Modell
{
    double[] _m = [], _s = [], _b = []; double _a;
    public int Proben;
    /// Lernt nur aus Proben, deren Ausgang vor <paramref name="abTs"/> feststand.
    public static Modell Lernen(IEnumerable<Papier> ps, double abTs)
    {
        var xs = new List<double[]>(); var ys = new List<double>();
        foreach (var p in ps)
            for (var i = Papier.Vor; i + Papier.Weit < p.K.Count && p.K[i + Papier.Weit].Ts < abTs; i += 5)
            {
                xs.Add(p.X[i]!);
                ys.Add(Math.Clamp(Math.Log(p.K[i + Papier.Weit].Close / p.K[i].Close) / (p.Sig[i] * Math.Sqrt(Papier.Weit)), -4, 4));
            }
        int n = xs.Count, d = xs[0].Length;
        var o = new Modell { Proben = n, _m = new double[d], _s = new double[d], _a = ys.Average() };
        for (var j = 0; j < d; j++) { o._m[j] = xs.Average(x => x[j]); o._s[j] = Math.Max(1e-9, Math.Sqrt(xs.Average(x => (x[j] - o._m[j]) * (x[j] - o._m[j])))); }
        var a = new double[d, d + 1];
        for (var r = 0; r < n; r++)
            for (var i = 0; i < d; i++)
            {
                var zi = (xs[r][i] - o._m[i]) / o._s[i]; a[i, d] += zi * (ys[r] - o._a);
                for (var j = 0; j < d; j++) a[i, j] += zi * (xs[r][j] - o._m[j]) / o._s[j];
            }
        for (var i = 0; i < d; i++) a[i, i] += .5 * n;   // starke Dämpfung, fest gewählt
        for (var c = 0; c < d; c++)
            for (var r = 0; r < d; r++)
            {
                if (r == c) continue; var f = a[r, c] / a[c, c];
                for (var j = c; j <= d; j++) a[r, j] -= f * a[c, j];
            }
        o._b = Enumerable.Range(0, d).Select(i => a[i, d] / a[i, i]).ToArray();
        return o;
    }
    public double Sagen(double[] x) { var y = _a; for (var j = 0; j < x.Length; j++) y += _b[j] * (x[j] - _m[j]) / _s[j]; return y; }
    public override string ToString() => $"Mittel {_a:0.000}; " + string.Join(" ", _b.Select(b => b.ToString("0.000")));
}

readonly record struct Lauf(double Ertrag, double Einbruch, double Handel, double Gebuehr, double Marktzeit);

static class Neu
{
    public static Lauf Spielen(Papier p, int von, Func<int, double> ziel, double start = 10000)
    {
        double geld = start, menge = 0, spitze = start, dd = 0, geb = 0, zeit = 0; var handel = 0;
        for (var i = von; i < p.K.Count; i++)
        {
            var kurs = p.K[i].Close; var wert = geld + menge * kurs; var ist = menge * kurs / wert; var soll = ziel(i);
            if (soll < .05) soll = 0;
            var weg = soll == 0 && menge > 0;
            var betrag = Math.Abs(soll - ist) * wert;
            // Erst ab 20 Prozentpunkten Abstand, und nur Aufträge, bei denen 5 € höchstens 0,5 % sind
            if (weg || (Math.Abs(soll - ist) >= .2 && betrag >= 1000))
            {
                geld -= 5; geb += 5; handel++;
                if (weg) { geld += menge * kurs; menge = 0; }
                else if (soll > ist) { var b = Math.Min(betrag, geld); menge += b / kurs; geld -= b; }
                else { menge -= betrag / kurs; geld += betrag; }
            }
            wert = geld + menge * kurs; zeit += menge * kurs / wert;
            spitze = Math.Max(spitze, wert); dd = Math.Max(dd, 1 - wert / spitze);
        }
        return new((geld + menge * p.K[^1].Close) / start * 100 - 100, dd * 100, handel, geb / start * 100, zeit / (p.K.Count - von) * 100);
    }
    public static Dictionary<string, Lauf> Alle(Papier p, int von, Modell m)
    {
        var w = Math.Sqrt(p.Jahr);
        double Deckel(int i) => Math.Min(1, .25 / (p.Sig[i] * w));
        return new()
        {
            ["halten"] = Halten(p, von, 1), ["halb halten"] = Halten(p, von, .5),
            ["modell"] = Spielen(p, von, i => Math.Clamp(m.Sagen(p.X[i]!) / (2 * p.Sig[i] * Math.Sqrt(Papier.Weit)), 0, 1)),
            ["regel"] = Spielen(p, von, i => p.Trend(i) * Deckel(i)),
            ["schwankung"] = Spielen(p, von, Deckel),
        };
    }
    static Lauf Halten(Papier p, int von, double teil)
    {
        double start = 10000, geld = start * (1 - teil), menge = (start * teil - 5) / p.K[von].Close, sp = start, dd = 0;
        for (var i = von; i < p.K.Count; i++) { var w = geld + menge * p.K[i].Close; sp = Math.Max(sp, w); dd = Math.Max(dd, 1 - w / sp); }
        return new((geld + menge * p.K[^1].Close) / start * 100 - 100, dd * 100, 1, .05, teil * 100);
    }
}
