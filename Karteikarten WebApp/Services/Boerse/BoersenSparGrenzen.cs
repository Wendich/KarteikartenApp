namespace Karteikarten_WebApp.Services.Boerse;

// Grenzen für Sparpläne: Die Rate wird nur investiert, wenn der Kurs zu den gewählten Durchschnitten,
// Höchst- oder Tiefstpunkten passt. Sonst wird sie angespart und später auf einmal gekauft.
// Reiner Rechenkern; der laufende Sparplan (BoersenSpiel.cs), Rückblick und Suche (BoersenSpielSparplan.cs)
// benutzen dieselben Regeln von hier. Gemessen in benchmarks/09-sparplan-grenzen.
//
// Entschieden wird einmal am Tag auf der letzten FERTIGEN Tageskerze, gekauft zum nächsten Kurs.

/// <summary>Eine Grenze. Zeiträume sind Kalendertage, damit sie bei Aktien und Krypto dasselbe heißen.</summary>
public sealed class BoersenSparGrenze
{
    /// <summary>„unter“/„ueber“ (Durchschnitt), „tief“ (nah am tiefsten Punkt) oder „hoch“ (unter dem höchsten Punkt).</summary>
    public string Art { get; set; } = "unter";
    public int Tage { get; set; } = 180;
    /// <summary>Abstand in Prozent, nie negativ.</summary>
    public double Abstand { get; set; }
}

public static class BoersenSparGrenzen
{
    /// <summary>Kosten je Order: Provision (Anteil, mindestens Mindest) plus Spanne und Währungstausch.</summary>
    public readonly record struct Kosten(double Anteil, double Mindest, double Spanne)
    {
        public double Fuer(double betrag) => betrag <= 0 ? 0 : Math.Max(Mindest, betrag * Anteil) + betrag * Spanne;
    }

    public static readonly string[] Arten = ["unter", "ueber", "tief", "hoch"];
    public const int MaxGrenzen = 4, MinTage = 5, MaxTage = 730;
    private const double Tag = 86400, Monat = 30.44 * Tag;

    /// <summary>Die Bezugslinie je Kerze: Durchschnitt, Tief oder Hoch der letzten Tage. NaN ohne genug Vorgeschichte.</summary>
    public static double[] Linie(IReadOnlyList<Kerze> k, string art, int tage)
    {
        var aus = new double[k.Count];
        var ab = 0;
        for (var i = 0; i < k.Count; i++)
        {
            var grenze = k[i].Ts - tage * Tag;
            while (k[ab].Ts <= grenze) ab++;
            // Reicht die Reihe nicht (bis auf ein langes Wochenende) so weit zurück, gibt es keinen Wert
            if (k[0].Ts > grenze + 5 * Tag) { aus[i] = double.NaN; continue; }
            var w = art == "tief" ? double.MaxValue : 0.0;
            for (var j = ab; j <= i; j++)
                w = art switch { "tief" => Math.Min(w, k[j].Low), "hoch" => Math.Max(w, k[j].High), _ => w + k[j].Close };
            aus[i] = art is "tief" or "hoch" ? w : w / (i - ab + 1);
        }
        return aus;
    }

    /// <summary>Der Kurs, ab dem die Grenze passt; bei „ueber“ muss er darüber liegen, sonst darunter.</summary>
    public static double Schwelle(string art, double linie, double abstand) =>
        linie * (1 + (art is "ueber" or "tief" ? abstand : -abstand) / 100);

    /// <summary>Passt die Grenze? Ohne genug Vorgeschichte: nein.</summary>
    public static bool Passt(string art, double kurs, double linie, double abstand) =>
        !double.IsNaN(linie) && (art == "ueber" ? kurs >= Schwelle(art, linie, abstand) : kurs <= Schwelle(art, linie, abstand));

    public static bool[] Passend(IReadOnlyList<Kerze> k, BoersenSparGrenze g, double[]? linie = null)
    {
        linie ??= Linie(k, g.Art, g.Tage);
        var aus = new bool[k.Count];
        for (var i = 0; i < aus.Length; i++) aus[i] = Passt(g.Art, k[i].Close, linie[i], g.Abstand);
        return aus;
    }

    /// <summary>Alle Grenzen zusammen: jede muss passen oder (<paramref name="alle"/> = false) mindestens eine.</summary>
    public static bool[] Zusammen(IReadOnlyList<Kerze> k, IReadOnlyList<BoersenSparGrenze> g, bool alle)
    {
        var je = g.Select(x => Passend(k, x)).ToArray();
        var aus = new bool[k.Count];
        for (var i = 0; i < aus.Length; i++) aus[i] = alle ? je.All(x => x[i]) : je.Any(x => x[i]);
        return aus;
    }

    public readonly record struct Lauf(double Endwert, double Eingezahlt, double Stueck, int Kaeufe, double Gebuehren, double Wartegeld, double LaengsteWartezeit, double Punkte)
    {
        public double Kaufkurs => Stueck > 0 ? (Eingezahlt - Rest) / Stueck : 0;
        public double Rest { get; init; }
    }

    /// <summary>
    /// Spielt einen Sparplan durch. <paramref name="passt"/> = null ist der normale Sparplan, der immer sofort kauft.
    /// </summary>
    /// <param name="faellig">Zahl der Sparraten, die mit dieser Kerze fällig werden.</param>
    /// <param name="geduld">Nach so vielen Monaten wird auch ohne passende Grenze gekauft; 0 = nie.</param>
    /// <param name="vergleich">Endwerte des normalen Sparplans je Kerze; daraus entstehen die Punkte.</param>
    public static Lauf Spielen(IReadOnlyList<Kerze> k, int[] faellig, bool[]? passt, int von, int bis, double rate, double geduld,
        Kosten kosten, double[]? vergleich = null, double[]? werte = null)
    {
        double bar = 0, stueck = 0, ein = 0, geb = 0, wartegeld = 0, laengste = 0, seit = 0, vor = 0, summe = 0, quadrat = 0;
        int kaeufe = 0, teil = 1;
        for (var i = von; i < bis; i++)
        {
            if (faellig[i] > 0)
            {
                if (bar <= 0) seit = k[i].Ts;
                bar += faellig[i] * rate; ein += faellig[i] * rate;
            }
            if (werte is not null) werte[i] = bar + stueck * k[i].Close;
            if (vergleich is not null && i + 1 >= von + (long)(bis - von) * teil / 4)
            {
                var d = vergleich[i] > 0 ? Math.Log((bar + stueck * k[i].Close) / vergleich[i]) : 0;
                summe += d - vor; quadrat += (d - vor) * (d - vor);
                vor = d; teil++;
            }
            if (ein > 0) wartegeld += bar / ein;
            if (bar <= 0 || i + 1 >= bis) continue;
            var gewartet = (k[i].Ts - seit) / Monat;
            laengste = Math.Max(laengste, gewartet);
            if (passt is not null && !passt[i] && !(geduld > 0 && gewartet >= geduld)) continue;
            // Bei einem Takt unter einem Tag kauft der laufende Plan mehrmals am Tag: das Angesparte mit der
            // ersten Rate, die übrigen einzeln – und jeder Kauf kostet Gebühr.
            var n = Math.Max(1, faellig[i]);
            var g = kosten.Fuer(bar - (n - 1) * rate) + (n - 1) * kosten.Fuer(rate);
            if (g >= bar) continue;
            stueck += (bar - g) / k[i + 1].Open;
            geb += g; bar = 0; kaeufe += n;
        }
        var m = summe / 4;
        return new(bar + stueck * k[bis - 1].Close, ein, stueck, kaeufe, geb, 100 * wartegeld / Math.Max(1, bis - von), laengste,
            m - .5 * Math.Sqrt(Math.Max(0, quadrat / 4 - m * m))) { Rest = bar };
    }

    // ───────────────────────────── Auto: Grenzen suchen ─────────────────────────────

    public static readonly int[] SuchTage = [30, 90, 180, 365];
    public static readonly double[] SuchAbstand = [0, 5, 10];

    /// <summary>Alle einzelnen Grenzen und alle Paare, die beide passen müssen (nicht zweimal dieselbe Linie).</summary>
    public static readonly (BoersenSparGrenze A, BoersenSparGrenze? B)[] Raster = Bauen();
    private static (BoersenSparGrenze, BoersenSparGrenze?)[] Bauen()
    {
        var e = (from a in Arten from t in SuchTage from x in SuchAbstand select new BoersenSparGrenze { Art = a, Tage = t, Abstand = x }).ToArray();
        return [.. e.Select(x => (x, (BoersenSparGrenze?)null)),
            .. from i in Enumerable.Range(0, e.Length) from j in Enumerable.Range(i + 1, e.Length - i - 1)
               where e[i].Art != e[j].Art || e[i].Tage != e[j].Tage select (e[i], (BoersenSparGrenze?)e[j])];
    }

    private static (int Nr, double Punkte) Beste(IReadOnlyList<Kerze> k, int[] faellig, int von, int bis, double rate, double geduld, Kosten kosten)
    {
        var linien = new Dictionary<(string, int), double[]>();
        foreach (var t in SuchTage)
        {
            var schnitt = Linie(k, "unter", t);
            linien[("unter", t)] = schnitt; linien[("ueber", t)] = schnitt;
            linien[("tief", t)] = Linie(k, "tief", t); linien[("hoch", t)] = Linie(k, "hoch", t);
        }
        var einzeln = new Dictionary<BoersenSparGrenze, bool[]>(ReferenceEqualityComparer.Instance);
        foreach (var (a, b) in Raster) if (b is null) einzeln[a] = Passend(k, a, linien[(a.Art, a.Tage)]);
        var werte = new double[k.Count];
        Spielen(k, faellig, null, von, bis, rate, geduld, kosten, werte: werte);
        (int, double) best = (0, double.NegativeInfinity);
        var und = new bool[k.Count];
        for (var n = 0; n < Raster.Length; n++)
        {
            var (a, b) = Raster[n];
            var p = einzeln[a];
            if (b is not null)
            {
                var q = einzeln[b];
                for (var i = von; i < bis; i++) und[i] = p[i] && q[i];
                p = und;
            }
            var punkte = Spielen(k, faellig, p, von, bis, rate, geduld, kosten, werte).Punkte;
            if (punkte > best.Item2) best = (n, punkte);
        }
        return best;
    }

    public sealed record Fund(BoersenSparGrenze[] Grenzen, double Glueck, int Vergleiche, int Proben, int Grenze);

    /// <summary>
    /// Sucht auf den ersten zwei Dritteln die besten Grenzen und prüft, wie oft dieselbe Suche auf
    /// blockweise gemischten Kursen ebenso Gutes findet. Der Rest bleibt für die Prüfung unberührt.
    /// </summary>
    public static Fund Suchen(IReadOnlyList<Kerze> k, int[] faellig, int von, double rate, double geduld, Kosten kosten,
        int proben, int faeden, Action? schritt = null)
    {
        var grenze = von + (k.Count - von) * 2 / 3;
        var (nr, punkte) = Beste(k, faellig, von, grenze, rate, geduld, kosten);
        schritt?.Invoke();
        var besser = 0;
        Parallel.For(0, proben, new ParallelOptions { MaxDegreeOfParallelism = faeden }, s =>
        {
            const int block = 5;
            var folge = Enumerable.Range(0, (grenze - 1) / block).ToArray();
            new Random(4711 + s).Shuffle(folge);
            var m = new List<Kerze>(grenze) { k[0] };
            foreach (var f in folge)
                for (var j = f * block + 1; j <= (f + 1) * block; j++)
                {
                    var faktor = m[^1].Close / k[j - 1].Close;
                    m.Add(new Kerze(k[m.Count].Ts, k[j].Open * faktor, k[j].High * faktor, k[j].Low * faktor, k[j].Close * faktor));
                }
            if (Beste(m, faellig, von, m.Count, rate, geduld, kosten).Punkte >= punkte) Interlocked.Increment(ref besser);
            schritt?.Invoke();
        });
        var (a, b) = Raster[nr];
        return new(b is null ? [a] : [a, b], (besser + 1.0) / (proben + 1), Raster.Length, proben, grenze);
    }
}
