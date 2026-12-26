namespace Karteikarten_WebApp.Services.Boerse;

// Rechenkern von „Faster“ (hieß bis zum 26.12.2026 „Schnelltrainer 2“, daher die Dateinamen). Ohne Netz und ohne Spielstand; Abruf und Ausgabe stehen in
// BoersenSpielTrainer2.cs, gemessen wird er in benchmarks/08-trainer2.
//
// ───── Was er anders macht als das alte Training ─────
//  • Kein Lerner mit Gedächtnistabelle, sondern vier einfache, nachlesbare Kaufregeln.
//    4 Regeln × 8 Rückblicke × 3 Schwellen × 4 Verlustgrenzen = 384 Vergleiche je Takt, viermal so
//    viele wie die 96 der alten Automatik. Im Auto-Modus dieselben 384 auf jedem der 16 bis 50 Takte.
//  • Der Takt ist eine Kommazahl in BÖRSENSTUNDEN und bestimmt nur, wie oft nachgesehen wird. Es
//    wird nichts gebündelt: 2,5 Stunden heißt abwechselnd nach zwei und nach drei Stundenkerzen.
//    Dadurch haben alle Takte ab einer Stunde dieselben zwei Jahre Kurse und sind vergleichbar.
//  • Entschieden wird am Schluss einer Kerze, gehandelt zum Beginn der NÄCHSTEN.
//  • Bewertet wird das Können, nicht die Hausse: Ertrag minus dem, was bloßes Halten mit demselben
//    durchschnittlichen Bestand gebracht hätte. Wie viel gehalten wird, kommt aus dem Risiko.
//  • Je mehr Vergleiche, desto sicherer sieht einer davon zufällig gut aus. Darum die Glücksprobe:
//    Dieselbe ganze Suche läuft auf durchgemischten Kursen; wie oft findet sie dort ebenso Gutes?
public static class BoersenTrainer2
{
    public static readonly string[] Regeln = ["Trend", "Schwung", "Ausbruch", "Rücksetzer"];
    /// <summary>Rückblicke in Kerzen: Stundenkerzen, bei Takten unter einer Stunde Viertelstundenkerzen.</summary>
    public static readonly int[] RueckStunde = [5, 10, 20, 40, 80, 160, 320, 640];
    public static readonly int[] RueckFein = [4, 6, 10, 16, 26, 40, 64, 100];
    /// <summary>Für Zeiträume über zwei Jahre: Dort gibt es nur Tageskerzen.</summary>
    public static readonly int[] RueckTag = [3, 5, 10, 20, 40, 80, 120, 200];
    public static readonly double[] Schwellen = [0, .25, .5];
    /// <summary>Verlustgrenze ab Einstieg; 0 = keine.</summary>
    public static readonly double[] Stopps = [0, .05, .10, .20];
    public const int MinTakte = 16, MaxTakte = 50;

    /// <summary>
    /// So viele Takte zwischen <paramref name="von"/> und <paramref name="bis"/> (Stunden, beide dabei), alle
    /// im selben Abstand – so gewünscht vom Nutzer. Auf ganze Minuten gerundet, keiner doppelt.
    /// </summary>
    public static double[] Leiter(int anzahl, double von, double bis)
    {
        int a = (int)Math.Round(von * 60), b = (int)Math.Round(bis * 60);
        if (b <= a) throw new BoersenFehler("Der größte Takt muss über dem kleinsten liegen");
        if (b - a + 1 < anzahl)
            throw new BoersenFehler($"In diese Spanne passen nur {b - a + 1} Takte von je einer Minute Abstand – Spanne größer oder Anzahl kleiner wählen");
        var m = new int[anzahl];
        for (var i = 0; i < anzahl; i++) m[i] = (int)Math.Round(a + (double)(b - a) * i / (anzahl - 1));
        return [.. m.Select(x => x / 60.0)];
    }
    public const int JeTakt = 384;
    private const int Abschnitte = 4;

    public readonly record struct Einstellung(int Regel, int Rueck, double Schwelle, double Stopp, double Takt);

    /// <summary>Kosten je Order: Provision (Anteil, mindestens Mindest) plus Spanne und Währungstausch.</summary>
    public readonly record struct Kosten(double Anteil, double Mindest, double Spanne)
    {
        public double Fuer(double betrag) => betrag <= 0 ? 0 : Math.Max(Mindest, betrag * Anteil) + betrag * Spanne;
    }

    /// <summary>Kursreihe mit fertig gerechneten Signalen.</summary>
    public sealed class Reihe
    {
        public required double[] Auf, Zu;
        /// <summary>Schwankung je Kerze (Standardabweichung), nur aus der Vergangenheit.</summary>
        public required double[] Sigma;
        /// <summary>[Regel * Rückblicke + Rückblick][Kerze]; NaN, solange die Vorgeschichte fehlt.</summary>
        public required double[][] Signal;
        public required double KerzenJahr;
    }

    public static Reihe Vorbereiten(double[] auf, double[] zu, int[] rueck, double kerzenJahr)
    {
        int n = zu.Length;
        var sig = new double[n];
        double v = 0, a = 1 - Math.Pow(.5, 1 / 160.0);
        for (var i = 1; i < n; i++)
        {
            var r = Math.Clamp(Math.Log(zu[i] / zu[i - 1]), -.2, .2);
            v += Math.Max(a, 1.0 / i) * (r * r - v);
            sig[i] = Math.Max(1e-5, Math.Sqrt(v));
        }
        double[] s1 = new double[n + 1], s2 = new double[n + 1];
        for (var i = 0; i < n; i++)
        {
            var y = zu[i] / zu[0];
            s1[i + 1] = s1[i] + y; s2[i + 1] = s2[i] + y * y;
        }
        var m = rueck.Length;
        var signal = new double[Regeln.Length * m][];
        for (var j = 0; j < signal.Length; j++) { signal[j] = new double[n]; Array.Fill(signal[j], double.NaN); }
        for (var j = 0; j < m; j++)
        {
            var l = rueck[j];
            var w = Math.Sqrt(l);
            for (var i = l; i < n; i++)
            {
                double y = zu[i] / zu[0], mittel = (s1[i + 1] - s1[i + 1 - l]) / l;
                var sd = Math.Sqrt(Math.Max(1e-12, (s2[i + 1] - s2[i + 1 - l]) / l - mittel * mittel));
                double hoch = zu[i], tief = zu[i];
                for (var k = i - l + 1; k < i; k++) { if (zu[k] > hoch) hoch = zu[k]; if (zu[k] < tief) tief = zu[k]; }
                signal[j][i] = (y / mittel - 1) / (sig[i] * w);
                signal[m + j][i] = Math.Log(zu[i] / zu[i - l]) / (sig[i] * w);
                signal[2 * m + j][i] = hoch > tief ? 2 * (zu[i] - tief) / (hoch - tief) - 1 : 0;
                signal[3 * m + j][i] = -(y - mittel) / sd;
            }
        }
        return new Reihe { Auf = auf, Zu = zu, Sigma = sig, Signal = signal, KerzenJahr = kerzenJahr };
    }

    /// <summary>Ein- und Ausstiegswert des Signals je Regel und Schwelle.</summary>
    public static (double Ein, double Aus) Grenzen(int regel, double schwelle) => regel switch
    {
        2 => (.5 + .9 * schwelle, -schwelle),        // Lage zwischen Tief (-1) und Hoch (+1)
        3 => (1 + 2 * schwelle, 0),                  // Standardabweichungen unter dem Mittel
        _ => (schwelle, -schwelle),
    };

    public readonly record struct Lauf(double Ertrag, double Einbruch, int Handel, double Gebuehren, double Investiert, double Punkte);

    /// <summary>Ein Durchlauf von <paramref name="von"/> bis vor <paramref name="bis"/>.</summary>
    /// <param name="genau">Einbruch auf jeder Kerze messen statt nur an den Entscheidungen.</param>
    /// <param name="bestand">Wenn angegeben: der investierte Anteil je Kerze (für die Zeitpunktprobe).</param>
    public static Lauf Spielen(Reihe r, int rueckZahl, Einstellung e, int von, int bis, double kerzenJeStunde,
        double topf, double einbruch, Kosten kosten, bool genau = false, double[]? bestand = null)
    {
        var x = r.Signal[e.Regel * rueckZahl + e.Rueck];
        var (ein, aus) = Grenzen(e.Regel, e.Schwelle);
        double schritt = e.Takt * kerzenJeStunde, naechste = von;
        double geld = topf, menge = 0, einstieg = 0, geb = 0, spitze = topf, dd = 0, zeit = 0, zeitTeil = 0;
        int handel = 0, letzte = von, teilAb = von, teil = 1;
        double teilWert = topf, summe = 0, quadrat = 0;
        var gesperrt = false;
        var jahr = Math.Sqrt(r.KerzenJahr);
        while (true)
        {
            var i = Math.Min((int)Math.Round(naechste), bis - 1);
            if (genau || bestand is not null)
                for (var k = letzte + 1; k <= i; k++)
                {
                    var w = geld + menge * r.Zu[k];
                    if (w > spitze) spitze = w;
                    dd = Math.Max(dd, 1 - w / spitze);
                    if (bestand is not null) bestand[k - von] = menge * r.Zu[k] / w;
                }
            var kurs = r.Zu[i];
            var wert = geld + menge * kurs;
            var anteil = menge * kurs / wert * (i - letzte);
            zeit += anteil; zeitTeil += anteil;
            letzte = i;
            if (i >= von + (long)(bis - von) * teil / Abschnitte || i >= bis - 1)
            {
                // Können dieses Abschnitts: eigener Ertrag minus Halten mit gleichem Durchschnittsbestand
                var p = Math.Log(Math.Max(1e-9, wert / teilWert))
                    - zeitTeil / Math.Max(1, i - teilAb) * Math.Log(kurs / r.Zu[teilAb]);
                summe += p; quadrat += p * p;
                teil++; teilWert = wert; teilAb = i; zeitTeil = 0;
            }
            if (i >= bis - 1)
            {
                var mittel = summe / Abschnitte;
                var streu = Math.Sqrt(Math.Max(0, quadrat / Abschnitte - mittel * mittel));
                return new(100 * (wert / topf - 1), 100 * dd, handel, geb, 100 * zeit / Math.Max(1, bis - 1 - von),
                    handel == 0 ? 0 : mittel - .5 * streu);
            }
            var s = x[i];
            if (!double.IsNaN(s))
            {
                var preis = r.Auf[i + 1];
                if (menge > 0)
                {
                    var stopp = e.Stopp > 0 && kurs < einstieg * (1 - e.Stopp);
                    if (stopp || s < aus)
                    {
                        var erloes = menge * preis;
                        var g = kosten.Fuer(erloes);
                        geld += erloes - g; geb += g; menge = 0; handel++;
                        gesperrt = stopp && s >= aus;       // erst wieder, wenn das Signal einmal weg war
                    }
                }
                else if (gesperrt) gesperrt = s >= aus;
                else if (s > ein)
                {
                    var betrag = geld * Math.Clamp(einbruch / (BoersenRisiko.Faktor * r.Sigma[i] * jahr), 0, 1);
                    var g = kosten.Fuer(betrag);
                    if (g < betrag * .05)
                    {
                        menge = (betrag - g) / preis; geld -= betrag; geb += g; einstieg = preis; handel++;
                    }
                }
            }
            naechste = Math.Max(naechste + schritt, i + 1);
        }
    }

    public static IEnumerable<Einstellung> Raster(int rueckZahl, double takt)
    {
        for (var g = 0; g < Regeln.Length; g++)
            for (var l = 0; l < rueckZahl; l++)
                foreach (var h in Schwellen)
                    foreach (var st in Stopps)
                        yield return new(g, l, h, st, takt);
    }

    /// <summary>Alle Einstellungen eines Taktes; die beste und ihre Punkte.</summary>
    public static (Einstellung E, double Punkte) Beste(Reihe r, int rueckZahl, double takt, int von, int bis,
        double kerzenJeStunde, double topf, double einbruch, Kosten kosten)
    {
        (Einstellung E, double Punkte) best = (default, double.NegativeInfinity);
        foreach (var e in Raster(rueckZahl, takt))
        {
            var p = Spielen(r, rueckZahl, e, von, bis, kerzenJeStunde, topf, einbruch, kosten).Punkte;
            if (p > best.Punkte) best = (e, p);
        }
        return best;
    }

    /// <summary>
    /// Dieselben Kursbewegungen in Blöcken von einem Tag neu gemischt: Gesamtanstieg und übliche
    /// Schwankung bleiben, jede längere Ordnung ist weg.
    /// </summary>
    public static (double[] Auf, double[] Zu) Mischen(double[] auf, double[] zu, int bis, int block, Random z)
    {
        var folge = Enumerable.Range(0, (bis - 1) / block).ToArray();
        z.Shuffle(folge);
        var n = folge.Length * block + 1;
        double[] a = new double[n], c = new double[n];
        a[0] = auf[0]; c[0] = zu[0];
        var i = 1;
        foreach (var f in folge)
            for (var k = f * block + 1; k <= (f + 1) * block; k++, i++)
            {
                a[i] = c[i - 1] * (auf[k] / zu[k - 1]);
                c[i] = c[i - 1] * (zu[k] / zu[k - 1]);
            }
        return (a, c);
    }

    /// <summary>
    /// Wie oft wären verschobene Zeitpunkte mindestens so gut gewesen? Schiebt das gefundene Muster aus
    /// Kaufen und Verkaufen reihum über den Prüfteil (ohne Kosten, auf beiden Seiten).
    /// </summary>
    public static double Zeitpunktprobe(double[] zu, int von, double[] bestand)
    {
        var n = bestand.Length - 1;
        if (n < 40) return 1;
        var r = new double[n];
        for (var i = 0; i < n; i++) r[i] = zu[von + i + 1] / zu[von + i] - 1;
        double Summe(int um) { double s = 0; for (var i = 0; i < n; i++) s += bestand[(i + um) % n] * r[i]; return s; }
        var echt = Summe(0);
        int gut = 0, zahl = 0;
        for (var um = 1; um < n; um += Math.Max(1, n / 1000)) { zahl++; if (Summe(um) >= echt) gut++; }
        return (gut + 1.0) / (zahl + 1);
    }

    public sealed record TaktErgebnis(double Takt, Einstellung E, double Punkte, Lauf Lernen);
    public sealed record Ergebnis(Einstellung E, double Punkte, IReadOnlyList<TaktErgebnis> Takte, double Glueck, int Proben,
        int Vergleiche, Lauf Lernen, Lauf Pruefen, double HaltenErtrag, double HaltenEinbruch, double GleichErtrag,
        double Zeitpunkte, int Von, int Grenze, int Bis);

    /// <summary>
    /// Die ganze Suche: beste Einstellung auf dem Lernteil (zwei Drittel), Glücksprobe ebenfalls nur
    /// dort, danach genau EIN Lauf auf dem Prüfteil. Der Takt wird allein nach dem Lernteil gewählt.
    /// </summary>
    /// <param name="rueck">Die Rückblicke in Kerzen; der längste ist zugleich der Vorlauf am Anfang der Reihe.</param>
    /// <param name="jeStunde">Kerzen je Börsenstunde: 1, bei Viertelstunden 4, bei Tageskerzen etwa 1/9.</param>
    public static Ergebnis Suchen(double[] auf, double[] zu, double[] takte, int[] rueck, double jeStunde, double kerzenJahr, double kerzenJeTag,
        double topf, double einbruch, Kosten kosten, int proben, int faeden, Action<string>? schritt = null, CancellationToken ab = default)
    {
        int von = rueck[^1] + 1, bis = zu.Length, grenze = von + (bis - von) * 2 / 3;
        if (grenze - von < 400) throw new BoersenFehler("Für dieses Wertpapier gibt es in diesem Zeitraum zu wenige Kurse zum Trainieren – einen längeren wählen");
        var opt = new ParallelOptions { MaxDegreeOfParallelism = faeden, CancellationToken = ab };
        var r = Vorbereiten(auf, zu, rueck, kerzenJahr);
        var je = new TaktErgebnis[takte.Length];
        Parallel.For(0, takte.Length, opt, t =>
        {
            var (e, p) = Beste(r, rueck.Length, takte[t], von, grenze, jeStunde, topf, einbruch, kosten);
            je[t] = new(takte[t], e, p, Spielen(r, rueck.Length, e, von, grenze, jeStunde, topf, einbruch, kosten, genau: true));
            schritt?.Invoke($"{JeTakt} Vergleiche im Takt {takte[t]:0.##} h gerechnet");
        });
        var sieger = je.MaxBy(x => x.Punkte)!;

        var besser = 0;
        var block = Math.Max(4, (int)Math.Round(kerzenJeTag));
        Parallel.For(0, proben, opt, k =>
        {
            var (a, c) = Mischen(auf, zu, grenze, block, new Random(4711 + k));
            var q = Vorbereiten(a, c, rueck, kerzenJahr);
            foreach (var t in takte)
                if (Beste(q, rueck.Length, t, von, c.Length, jeStunde, topf, einbruch, kosten).Punkte >= sieger.Punkte)
                {
                    Interlocked.Increment(ref besser);
                    break;
                }
            schritt?.Invoke("Glücksprobe: dieselbe Suche auf gemischten Kursen");
        });

        var bestand = new double[bis - grenze];
        var pruefen = Spielen(r, rueck.Length, sieger.E, grenze, bis, jeStunde, topf, einbruch, kosten, true, bestand);
        double spitze = 0, dd = 0;
        for (var i = grenze; i < bis; i++) { spitze = Math.Max(spitze, zu[i]); dd = Math.Max(dd, 1 - zu[i] / spitze); }
        var halten = 100 * (zu[bis - 1] / zu[grenze] - 1) - 100 * kosten.Fuer(topf) / topf;
        return new(sieger.E, sieger.Punkte, je, (besser + 1.0) / (proben + 1), proben, takte.Length * JeTakt, sieger.Lernen,
            pruefen, halten, 100 * dd, halten * pruefen.Investiert / 100, Zeitpunktprobe(zu, grenze, bestand), von, grenze, bis);
    }
}
