namespace Karteikarten_WebApp.Services.Boerse;

// Lern-Agent: der Teil des KI-Agenten, der aus dem bisherigen Kursverlauf selbst eine Einschätzung
// bildet, statt nur feste Sätze abzuarbeiten.
//
// ───── Was er tut ─────
// Aus den Kerzen bis zum jetzigen Takt werden sechs Merkmale berechnet (Rendite über 1, 5 und 20
// Takte, Schwankungsbreite, Lage in der Spanne der letzten 60 Takte, Abstand zum Durchschnitt).
// Gelernt wird an der eigenen Vergangenheit: „Wie oft ist der Kurs nach so einer Lage innerhalb der
// nächsten <Horizont> Takte um <Ziel> Prozent gestiegen?“ Heraus kommt eine Zahl zwischen 0 und 100:
// die ZUVERSICHT. Mit ihr schreibt der Nutzer wieder gewöhnliche Sätze:
//
//     „Kaufen, wenn die Zuversicht über 60 Prozent liegt“
//     „Verkaufen, wenn die Zuversicht unter 40 Prozent liegt“
//
// ───── Warum er nichts von der Zukunft weiß ─────
// Gelernt wird ausschließlich an Proben, deren Ausgang zum Entscheidungszeitpunkt schon feststand:
// Das Lernfenster endet <Horizont> Takte VOR dem jetzigen Takt. Alles danach ist für das Modell
// unsichtbar. Das Modell wird dabei immer wieder neu gelernt und mitgeschoben (rollendes Lernen),
// nie einmal auf der ganzen Reihe – denn ein Modell, das die Prüfzeit schon gesehen hat, sagt im
// Rückblick alles richtig und draußen nichts.
//
// ───── Was man davon erwarten darf ─────
// Wenig. Tageskurse sind zum allergrößten Teil Zufall; ein Modell, das auf einem einzigen Kurs
// lernt, findet fast immer Muster, die es nur in diesen Daten gibt. Deshalb sind die Verfahren hier
// bewusst klein gehalten (logistische Regression mit sechs Merkmalen, oder schlicht die ähnlichsten
// Lagen von früher), und der Probelauf stellt dem Ergebnis immer „nur halten“ und die Grundrate
// gegenüber: Wie oft wäre das Ziel auch ohne jedes Modell erreicht worden?

/// <summary>Ein gelerntes Modell. Liegt nur im Arbeitsspeicher, nie im Spielstand.</summary>
public sealed class BoersenLernModell
{
    /// <summary>„regression“ oder „nachbarn“.</summary>
    public string Verfahren { get; init; } = "regression";
    public double[] Mittel { get; init; } = [];
    public double[] Streuung { get; init; } = [];
    /// <summary>Regression: ein Gewicht je Merkmal.</summary>
    public double[] Gewichte { get; init; } = [];
    public double Achsenabschnitt { get; init; }
    /// <summary>Nachbarn: die genormten Proben mit ihrem Ausgang.</summary>
    public List<(double[] X, int Y)> Proben { get; init; } = [];
    public int Nachbarn { get; init; } = 25;

    public int Anzahl { get; init; }
    /// <summary>Anteil der Proben im Lernfenster, bei denen das Ziel erreicht wurde (Grundrate).</summary>
    public double Grundrate { get; init; }
    /// <summary>Wie oft das Modell im eigenen Lernfenster richtig lag – NICHT die Güte draußen.</summary>
    public double Treffgenauigkeit { get; init; }
    public double Gelernt { get; init; }
}

public static class BoersenLernAgent
{
    /// <summary>So viele Takte Vorlauf braucht das älteste Merkmal.</summary>
    public const int Vorlauf = 61;

    public static readonly string[] MerkmalNamen =
        ["Rendite letzter Takt", "Rendite 5 Takte", "Rendite 20 Takte", "Schwankungsbreite",
         "Lage in der Spanne (60)", "Abstand zum Schnitt (20)"];

    /// <summary>
    /// Die sechs Merkmale des Takts <paramref name="i"/> – ausschließlich aus Kerzen bis
    /// einschließlich <paramref name="i"/>. null, wenn davor zu wenig Verlauf liegt.
    /// </summary>
    public static double[]? Merkmale(IReadOnlyList<Kerze> k, int i)
    {
        if (i < Vorlauf || i >= k.Count) return null;
        var c = k[i].Close;
        if (c <= 0) return null;

        double Rendite(int n)
        {
            var alt = k[i - n].Close;
            return alt > 0 ? (c - alt) / alt * 100 : 0;
        }

        var renditen = new double[20];
        var mittel = 0.0;
        for (var j = 0; j < 20; j++)
        {
            var alt = k[i - j - 1].Close;
            renditen[j] = alt > 0 ? (k[i - j].Close - alt) / alt * 100 : 0;
            mittel += renditen[j];
        }
        mittel /= 20;
        var quadrate = 0.0;
        foreach (var r in renditen) quadrate += (r - mittel) * (r - mittel);
        var schwankung = Math.Sqrt(quadrate / 20);

        double hoch = double.MinValue, tief = double.MaxValue, summe = 0;
        for (var j = 0; j < 60; j++)
        {
            hoch = Math.Max(hoch, k[i - j].High);
            tief = Math.Min(tief, k[i - j].Low);
            if (j < 20) summe += k[i - j].Close;
        }
        var lage = hoch > tief ? (c - tief) / (hoch - tief) * 100 : 50;
        var schnitt = summe / 20;
        var abstand = schnitt > 0 ? (c - schnitt) / schnitt * 100 : 0;

        return [Rendite(1), Rendite(5), Rendite(20), schwankung, lage, abstand];
    }

    /// <summary>
    /// Der Ausgang einer Probe: Ist der Kurs innerhalb der nächsten <paramref name="horizont"/>
    /// Takte irgendwann um <paramref name="zielPct"/> Prozent über den Schlusskurs gestiegen?
    /// Gibt null, wenn der Ausgang noch nicht feststeht – solche Proben werden nie gelernt.
    /// </summary>
    public static int? Ausgang(IReadOnlyList<Kerze> k, int i, int horizont, double zielPct)
    {
        if (i + horizont >= k.Count) return null;
        var c = k[i].Close;
        if (c <= 0) return null;
        var marke = c * (1 + zielPct / 100);
        for (var j = i + 1; j <= i + horizont; j++)
            if (k[j].High >= marke) return 1;
        return 0;
    }

    /// <summary>
    /// Lernt ein Modell für den Entscheidungstakt <paramref name="jetzt"/>. Das Lernfenster endet
    /// <paramref name="horizont"/> Takte davor – damit kennt das Modell nur Proben, deren Ausgang
    /// zum Entscheidungszeitpunkt bereits bekannt war. null heißt: zu wenig Verlauf zum Lernen.
    /// </summary>
    /// <param name="schnell">
    /// Die Treffgenauigkeit im eigenen Lernfenster weglassen. Sie ist reine Anzeige – aber bei
    /// „ähnlichste Lagen“ kostet sie ein Vielfaches des Lernens selbst, weil dafür jede Probe gegen
    /// alle anderen verglichen wird. Der Mischer braucht sie nicht.
    /// </param>
    public static BoersenLernModell? Lernen(IReadOnlyList<Kerze> k, int jetzt, BoersenLernen e, double zeit,
        bool schnell = false)
    {
        var horizont = Math.Clamp(e.Horizont, 1, 60);
        var letzte = jetzt - horizont - 1;              // letzte Probe mit bekanntem Ausgang
        var erste = Math.Max(Vorlauf, letzte - Math.Clamp(e.Lernfenster, 60, 4000) + 1);
        if (letzte - erste < 40) return null;           // unter 40 Proben lohnt kein Modell

        var xs = new List<double[]>();
        var ys = new List<int>();
        for (var i = erste; i <= letzte; i++)
        {
            if (Merkmale(k, i) is not double[] m) continue;
            if (Ausgang(k, i, horizont, e.Ziel) is not int y) continue;
            xs.Add(m);
            ys.Add(y);
        }
        if (xs.Count < 40) return null;

        var anzahl = xs[0].Length;
        var mittel = new double[anzahl];
        var streuung = new double[anzahl];
        for (var f = 0; f < anzahl; f++)
        {
            foreach (var x in xs) mittel[f] += x[f];
            mittel[f] /= xs.Count;
            foreach (var x in xs) streuung[f] += (x[f] - mittel[f]) * (x[f] - mittel[f]);
            streuung[f] = Math.Sqrt(streuung[f] / xs.Count);
            if (streuung[f] < 1e-9) streuung[f] = 1;
        }
        var genormt = xs.Select(x => Normen(x, mittel, streuung)).ToList();
        var grundrate = ys.Average() * 100;

        if (e.Verfahren == "nachbarn")
        {
            var nachbarn = Math.Clamp(e.Nachbarn, 3, 100);
            var proben = genormt.Zip(ys).Select(p => (p.First, p.Second)).ToList();
            var modell = new BoersenLernModell
            {
                Verfahren = "nachbarn", Mittel = mittel, Streuung = streuung, Proben = proben,
                Nachbarn = nachbarn, Anzahl = proben.Count, Grundrate = grundrate, Gelernt = zeit,
            };
            if (schnell) return modell;
            // Treffgenauigkeit im eigenen Lernfenster – die eigene Probe wird dabei übersprungen.
            var richtig = 0;
            for (var i = 0; i < proben.Count; i++)
                if ((NachbarnSchaetzen(modell, proben[i].Item1, i) >= 0.5 ? 1 : 0) == proben[i].Item2) richtig++;
            return Mit(modell, richtig * 100.0 / proben.Count);
        }

        // Logistische Regression mit Gradientenabstieg, klein gehalten und leicht gebremst (L2).
        var gewichte = new double[anzahl];
        var achse = 0.0;
        const double schritt = 0.1, bremse = 0.01;
        for (var runde = 0; runde < 400; runde++)
        {
            var gg = new double[anzahl];
            var ga = 0.0;
            for (var i = 0; i < genormt.Count; i++)
            {
                var p = Sigmoid(Skalar(gewichte, genormt[i]) + achse);
                var fehler = p - ys[i];
                for (var f = 0; f < anzahl; f++) gg[f] += fehler * genormt[i][f];
                ga += fehler;
            }
            for (var f = 0; f < anzahl; f++)
                gewichte[f] -= schritt * (gg[f] / genormt.Count + bremse * gewichte[f]);
            achse -= schritt * ga / genormt.Count;
        }
        var treffer = 0;
        if (!schnell)
            for (var i = 0; i < genormt.Count; i++)
                if ((Sigmoid(Skalar(gewichte, genormt[i]) + achse) >= 0.5 ? 1 : 0) == ys[i]) treffer++;

        return new BoersenLernModell
        {
            Verfahren = "regression", Mittel = mittel, Streuung = streuung, Gewichte = gewichte,
            Achsenabschnitt = achse, Anzahl = genormt.Count, Grundrate = grundrate,
            Treffgenauigkeit = treffer * 100.0 / genormt.Count, Gelernt = zeit,
        };
    }

    private static BoersenLernModell Mit(BoersenLernModell m, double genauigkeit) => new()
    {
        Verfahren = m.Verfahren, Mittel = m.Mittel, Streuung = m.Streuung, Gewichte = m.Gewichte,
        Achsenabschnitt = m.Achsenabschnitt, Proben = m.Proben, Nachbarn = m.Nachbarn,
        Anzahl = m.Anzahl, Grundrate = m.Grundrate, Treffgenauigkeit = genauigkeit, Gelernt = m.Gelernt,
    };

    /// <summary>Die Zuversicht in Prozent für den Takt <paramref name="i"/>, oder null.</summary>
    public static double? Schaetzen(BoersenLernModell m, IReadOnlyList<Kerze> k, int i)
    {
        if (Merkmale(k, i) is not double[] roh) return null;
        var x = Normen(roh, m.Mittel, m.Streuung);
        return m.Verfahren == "nachbarn"
            ? NachbarnSchaetzen(m, x, -1) * 100
            : Sigmoid(Skalar(m.Gewichte, x) + m.Achsenabschnitt) * 100;
    }

    /// <summary>Anteil der ähnlichsten früheren Lagen, nach denen das Ziel erreicht wurde.</summary>
    private static double NachbarnSchaetzen(BoersenLernModell m, double[] x, int ohne)
    {
        var abstaende = new List<(double D, int Y)>(m.Proben.Count);
        for (var i = 0; i < m.Proben.Count; i++)
        {
            if (i == ohne) continue;
            var d = 0.0;
            var p = m.Proben[i].X;
            for (var f = 0; f < x.Length; f++) { var u = x[f] - p[f]; d += u * u; }
            abstaende.Add((d, m.Proben[i].Y));
        }
        if (abstaende.Count == 0) return 0.5;
        abstaende.Sort((a, b) => a.D.CompareTo(b.D));
        var n = Math.Min(m.Nachbarn, abstaende.Count);
        var treffer = 0;
        for (var i = 0; i < n; i++) treffer += abstaende[i].Y;
        return (double)treffer / n;
    }

    /// <summary>Ein Merkmal mit seinem Gewicht – für die Anzeige „worauf das Modell schaut“.</summary>
    public readonly record struct Gewicht(string Name, double Wert);

    /// <summary>Welches Merkmal die Entscheidung gerade trägt – nur bei der Regression ablesbar.</summary>
    public static List<Gewicht> GewichteLesen(BoersenLernModell m)
    {
        if (m.Verfahren != "regression" || m.Gewichte.Length != MerkmalNamen.Length) return [];
        return [.. MerkmalNamen
            .Select((name, i) => new Gewicht(name, Math.Round(m.Gewichte[i], 3)))
            .OrderByDescending(g => Math.Abs(g.Wert))];
    }

    private static double[] Normen(double[] x, double[] mittel, double[] streuung)
    {
        var aus = new double[x.Length];
        for (var f = 0; f < x.Length; f++) aus[f] = (x[f] - mittel[f]) / streuung[f];
        return aus;
    }

    private static double Skalar(double[] a, double[] b)
    {
        var s = 0.0;
        for (var i = 0; i < a.Length && i < b.Length; i++) s += a[i] * b[i];
        return s;
    }

    private static double Sigmoid(double z) => 1 / (1 + Math.Exp(-Math.Clamp(z, -30, 30)));
}
