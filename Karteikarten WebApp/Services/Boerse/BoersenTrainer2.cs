namespace Karteikarten_WebApp.Services.Boerse;

// Rechenkern des Tiefentrainings (hieß bis zum 26.12.2026 „Schnelltrainer 2“, dann „Faster“; daher die
// Dateinamen). Ohne Netz und ohne Spielstand; Abruf und Ausgabe stehen in BoersenSpielTrainer2.cs, die
// Rechenthreads in BoersenTiefKerne.cs, gemessen wird in benchmarks/08-trainer2.
//
// ───── Wie es entscheidet ─────
//  • Vier Fragen teilen jeden Moment in eines von 5 × 4 × 5 × 2 = 200 KURSBILDERN: Was tat der Kurs
//    zuletzt? Wie unruhig ist er? Wo steht er in seiner Spanne? Wohin zeigt der große Trend? Die Grenzen
//    der Stufen liegen so, dass bei diesem Papier jede Stufe gleich oft vorkommt.
//  • Je Takt lernt es eine eigene Tabelle: Was tat der Kurs nach diesem Bild im Schnitt einen Takt lang,
//    verglichen mit seinem üblichen Verlauf? Gekauft wird bei überdurchschnittlichen Bildern.
//  • 200 Bilder haben oft nur wenige Beispiele. Ein seltenes Bild lehnt sich deshalb an seine Nachbarn an
//    (Bilder mit gleichen Antworten auf einzelne Fragen); wie stark, sagt die „Vorsicht“.
//  • Benotet wird nie auf den Kursen, aus denen gelernt wurde: Der Lernteil hat vier Abschnitte, und jeder
//    wird mit einer Tabelle gehandelt, die nur die drei anderen kennt.
//  • 8 Rückblicke × 4 Vorsichten × 3 Schwellen × 4 Verlustgrenzen = 384 Vergleiche je Takt.
//    Fragen, Stufen und Raster standen vor der ersten Messung fest.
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
    /// <summary>Die vier Fragen und ihre Antworten; „schwach“ und „stark“ immer im Vergleich zum Üblichen dieses Papiers.</summary>
    public static readonly string[][] Antworten = [
        ["zuletzt sehr schwach", "zuletzt schwach", "zuletzt normal", "zuletzt stark", "zuletzt sehr stark"],
        ["sehr ruhig", "ruhig", "unruhig", "sehr unruhig"],
        ["ganz unten in der Spanne", "unten in der Spanne", "mitten in der Spanne", "oben in der Spanne", "ganz oben in der Spanne"],
        ["großer Trend abwärts", "großer Trend aufwärts"]];
    public const int Bilder = 200;
    private const int RueckZahl = 8;
    /// <summary>
    /// Acht Rückblicke in Kerzen (Stundenkerzen; bei Takten unter einer Stunde Viertelstundenkerzen). Der
    /// letzte Wert ist die Länge des großen Trends und zugleich der Vorlauf.
    /// </summary>
    public static readonly int[] RueckStunde = [8, 12, 20, 35, 60, 100, 180, 320, 640];
    public static readonly int[] RueckFein = [6, 8, 12, 16, 24, 32, 44, 60, 100];
    /// <summary>Für Zeiträume über zwei Jahre: Dort gibt es nur Tageskerzen.</summary>
    public static readonly int[] RueckTag = [5, 8, 12, 20, 30, 50, 80, 120, 200];
    /// <summary>So viele eigene Beispiele braucht ein Bild, um so viel zu zählen wie seine Nachbarn.</summary>
    public static readonly int[] Vorsichten = [1, 4, 16, 64];
    /// <summary>Wie deutlich ein Bild über (Kauf) oder unter (Verkauf) dem Schnitt liegen muss, in Standardabweichungen.</summary>
    public static readonly double[] Schwellen = [0, .5, 1];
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

    public readonly record struct Einstellung(int Vorsicht, int Rueck, double Schwelle, double Stopp, double Takt);

    /// <summary>Kosten je Order: Provision (Anteil, mindestens Mindest) plus Spanne und Währungstausch.</summary>
    public readonly record struct Kosten(double Anteil, double Mindest, double Spanne)
    {
        public double Fuer(double betrag) => betrag <= 0 ? 0 : Math.Max(Mindest, betrag * Anteil) + betrag * Spanne;
    }

    /// <summary>
    /// Wiederverwendete Felder eines Rechenthreads. Nötig, weil die Threads auf der zweiten CPU liegen, .NET
    /// seine Speicherablagen aber nur für die erste anlegt: Ständig neue Felder machten alles siebenmal langsamer.
    /// </summary>
    private sealed class Werkbank
    {
        [ThreadStatic] private static Werkbank? _meine;
        public static Werkbank Meine => _meine ??= new();
        public double[]? Sig, S1, Q1, Wert, Sort, X, A, C;
        public short[]? Basis;
        public readonly short[]?[] Bild = new short[RueckZahl][];
        public readonly double[] Noten = new double[Bilder];
        public readonly Erfahrung Wissen = new();
        public static T[] Feld<T>(ref T[]? f, int n) => f is not null && f.Length == n ? f : f = new T[n];
    }

    /// <summary>Kursreihe mit fertig eingeteilten Kursbildern.</summary>
    public sealed class Reihe
    {
        public required double[] Auf, Zu;
        /// <summary>Schwankung je Kerze (Standardabweichung), nur aus der Vergangenheit.</summary>
        public required double[] Sigma;
        /// <summary>[Rückblick][Kerze]: Nummer des Kursbilds, -1 im Vorlauf.</summary>
        public required short[][] Bild;
        public required double KerzenJahr;
    }

    /// <summary>Teilt jede Kerze ein. Die Stufengrenzen kommen nur aus dem Lernteil <paramref name="von"/> bis vor <paramref name="grenze"/>.</summary>
    public static Reihe Vorbereiten(double[] auf, double[] zu, int[] rueck, double kerzenJahr, int von, int grenze)
        => Vorbereiten(auf, zu, rueck, kerzenJahr, von, grenze, new Werkbank());

    /// <summary>Rechnet in den Feldern von <paramref name="w"/>; das Ergebnis gilt nur bis zum nächsten Aufruf damit.</summary>
    private static Reihe Vorbereiten(double[] auf, double[] zu, int[] rueck, double kerzenJahr, int von, int grenze, Werkbank w)
    {
        const int kurz = 20;
        int n = zu.Length, lang = rueck[^1];
        var sig = Werkbank.Feld(ref w.Sig, n);
        double[] s1 = Werkbank.Feld(ref w.S1, n + 1), q1 = Werkbank.Feld(ref w.Q1, n + 1);
        double v = 0, a = 1 - Math.Pow(.5, 1 / 160.0);
        for (var i = 0; i < n; i++)
        {
            var r = i == 0 ? 0 : Math.Clamp(Math.Log(zu[i] / zu[i - 1]), -.2, .2);
            if (i > 0) { v += Math.Max(a, 1.0 / i) * (r * r - v); sig[i] = Math.Max(1e-5, Math.Sqrt(v)); }
            s1[i + 1] = s1[i] + zu[i] / zu[0]; q1[i + 1] = q1[i] + r * r;
        }
        var wert = Werkbank.Feld(ref w.Wert, n);
        var basis = Werkbank.Feld(ref w.Basis, n);
        var sort = Werkbank.Feld(ref w.Sort, grenze - von);
        // Fragen 2 und 4 hängen nicht am Rückblick
        for (var i = lang; i < n; i++) wert[i] = Math.Sqrt((q1[i + 1] - q1[i + 1 - kurz]) / kurz) / sig[i];
        var g = Stufen(wert, sort, von, Antworten[1].Length);
        for (var i = lang; i < n; i++)
            basis[i] = (short)(Stufe(wert[i], g) * 10 + (zu[i] / zu[0] > (s1[i + 1] - s1[i + 1 - lang]) / lang ? 1 : 0));
        var bild = new short[RueckZahl][];
        for (var j = 0; j < RueckZahl; j++)
        {
            var b = bild[j] = Werkbank.Feld(ref w.Bild[j], n);
            Array.Fill(b, (short)-1, 0, lang);
            int l = rueck[j], m = Math.Max(2, l / 5);
            for (var i = lang; i < n; i++) wert[i] = Math.Log(zu[i] / zu[i - m]) / (sig[i] * Math.Sqrt(m));
            g = Stufen(wert, sort, von, Antworten[0].Length);
            for (var i = lang; i < n; i++) b[i] = (short)(Stufe(wert[i], g) * 40 + basis[i]);
            for (var i = lang; i < n; i++)
            {
                double hoch = zu[i], tief = zu[i];
                for (var k = i - l + 1; k < i; k++) { if (zu[k] > hoch) hoch = zu[k]; if (zu[k] < tief) tief = zu[k]; }
                wert[i] = hoch > tief ? (zu[i] - tief) / (hoch - tief) : .5;
            }
            g = Stufen(wert, sort, von, Antworten[2].Length);
            for (var i = lang; i < n; i++) b[i] += (short)(Stufe(wert[i], g) * 2);
        }
        return new Reihe { Auf = auf, Zu = zu, Sigma = sig, Bild = bild, KerzenJahr = kerzenJahr };
    }

    private static double[] Stufen(double[] x, double[] y, int von, int zahl)
    {
        Array.Copy(x, von, y, 0, y.Length);
        Array.Sort(y);
        return [.. Enumerable.Range(1, zahl - 1).Select(i => y[y.Length * i / zahl])];
    }

    private static int Stufe(double x, double[] grenzen)
    {
        var s = 0;
        foreach (var g in grenzen) if (x > g) s++;
        return s;
    }

    /// <summary>Die Antworten eines Kursbilds: zuletzt, Unruhe, Lage, großer Trend.</summary>
    public static int[] Zerlegen(int bild) => [bild / 40, bild / 10 % 4, bild / 2 % 5, bild % 2];

    /// <summary>Was nach jedem Kursbild geschah, je Abschnitt des Lernteils.</summary>
    private sealed class Erfahrung
    {
        public int Weite;                                               // Kerzen von Kauf bis Bewertung = ein Takt
        public readonly double[][] Summe = Neu(), Zahl = Neu();         // [Abschnitt][Bild]; Bewegung in üblichen Schwankungen
        public readonly double[] Roh = new double[Bilder];              // dieselbe Bewegung als Logarithmus, für die Anzeige
        public void Leeren()
        {
            for (var t = 0; t < Abschnitte; t++) { Array.Clear(Summe[t]); Array.Clear(Zahl[t]); }
            Array.Clear(Roh);
        }
        private static double[][] Neu() => [.. Enumerable.Range(0, Abschnitte).Select(_ => new double[Bilder])];
    }

    private static int Beginn(int von, int bis, int teil) => von + (int)((long)(bis - von) * teil / Abschnitte);

    /// <summary>Zählt den Lernteil aus. Beispiele, deren Ausgang in den nächsten Abschnitt reicht, fallen weg.</summary>
    private static Erfahrung Lernen(Reihe r, int rueck, double takt, int von, int bis, double jeStunde, Erfahrung? alt = null)
    {
        var e = alt ?? new Erfahrung();
        e.Leeren();
        e.Weite = Math.Clamp((int)Math.Round(takt * jeStunde), 1, Math.Max(1, (bis - von) / Abschnitte / 4));
        var bild = r.Bild[rueck];
        var w = Math.Sqrt(e.Weite);
        for (var t = 0; t < Abschnitte; t++)
        {
            var ende = Beginn(von, bis, t + 1);
            for (var i = Beginn(von, bis, t); i + 1 + e.Weite < ende; i++)
            {
                var y = Math.Log(r.Auf[i + 1 + e.Weite] / r.Auf[i + 1]);
                e.Summe[t][bild[i]] += y / (r.Sigma[i] * w); e.Zahl[t][bild[i]]++;
                e.Roh[bild[i]] += y;
            }
        }
        return e;
    }

    /// <summary>
    /// Die Note jedes Kursbilds: wie viel besser oder schlechter als üblich es weiterging, in
    /// Standardabweichungen aller Noten. <paramref name="ohne"/> = Abschnitt, der nicht mitlernen darf, -1 = alle.
    /// </summary>
    private static void Noten(Erfahrung e, int vorsicht, int ohne, double[] noten)
    {
        Span<double> s = stackalloc double[Bilder], n = stackalloc double[Bilder], fs = stackalloc double[16], fn = stackalloc double[16];
        s.Clear(); n.Clear(); fs.Clear(); fn.Clear();
        double alleS = 0, alleN = 0;
        for (var t = 0; t < Abschnitte; t++)
            if (t != ohne)
                for (var b = 0; b < Bilder; b++) { s[b] += e.Summe[t][b]; n[b] += e.Zahl[t][b]; alleS += e.Summe[t][b]; alleN += e.Zahl[t][b]; }
        var mittel = alleN > 0 ? alleS / alleN : 0;
        for (var b = 0; b < Bilder; b++)
        {
            s[b] -= mittel * n[b];
            int f0 = b / 40, f1 = 5 + b / 10 % 4, f2 = 9 + b / 2 % 5, f3 = 14 + b % 2;
            fs[f0] += s[b]; fs[f1] += s[b]; fs[f2] += s[b]; fs[f3] += s[b];
            fn[f0] += n[b]; fn[f1] += n[b]; fn[f2] += n[b]; fn[f3] += n[b];
        }
        // Benachbarte Beispiele überlappen sich um fast einen ganzen Takt: Erst „Weite“ Kerzen sind EIN eigenes Beispiel.
        var k = (double)Vorsichten[vorsicht] * e.Weite;
        for (var f = 0; f < 16; f++) fs[f] /= fn[f] + k;
        double q = 0;
        for (var b = 0; b < Bilder; b++)
        {
            var nachbarn = fs[b / 40] + fs[5 + b / 10 % 4] + fs[9 + b / 2 % 5] + fs[14 + b % 2];
            noten[b] = (s[b] + k * nachbarn) / (n[b] + k);
            q += n[b] * noten[b] * noten[b];
        }
        var streu = alleN > 0 ? Math.Sqrt(q / alleN) : 0;
        for (var b = 0; b < Bilder; b++) noten[b] = streu > 1e-12 ? noten[b] / streu : 0;
    }

    /// <summary>
    /// Die Note jeder Kerze. Im Lernteil kommt sie aus den drei anderen Abschnitten, danach aus dem ganzen Lernteil.
    /// </summary>
    private static void Signal(Reihe r, Erfahrung e, int rueck, int vorsicht, int von, int grenze, int bis, double[] x)
    {
        var noten = Werkbank.Meine.Noten;
        var bild = r.Bild[rueck];
        for (var t = 0; t <= Abschnitte; t++)
        {
            int ab = t < Abschnitte ? Beginn(von, grenze, t) : grenze, ende = t < Abschnitte ? Beginn(von, grenze, t + 1) : bis;
            if (ab >= ende) continue;
            Noten(e, vorsicht, t < Abschnitte ? t : -1, noten);
            for (var i = ab; i < ende; i++) x[i] = noten[bild[i]];
        }
    }

    public readonly record struct Lauf(double Ertrag, double Einbruch, int Handel, double Gebuehren, double Investiert, double Punkte);

    /// <summary>Ein Durchlauf von <paramref name="von"/> bis vor <paramref name="bis"/>.</summary>
    /// <param name="x">Note jeder Kerze (<see cref="Signal"/>).</param>
    /// <param name="genau">Einbruch auf jeder Kerze messen statt nur an den Entscheidungen.</param>
    /// <param name="bestand">Wenn angegeben: der investierte Anteil je Kerze (für die Zeitpunktprobe).</param>
    public static Lauf Spielen(Reihe r, double[] x, Einstellung e, int von, int bis, double kerzenJeStunde,
        double topf, double einbruch, Kosten kosten, bool genau = false, double[]? bestand = null)
    {
        double ein = e.Schwelle, aus = -e.Schwelle;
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

    /// <summary>Alle 384 Einstellungen eines Taktes; die beste und ihre Punkte. Der Bereich ist hier der ganze Lernteil.</summary>
    public static (Einstellung E, double Punkte) Beste(Reihe r, double takt, int von, int bis,
        double kerzenJeStunde, double topf, double einbruch, Kosten kosten)
    {
        (Einstellung E, double Punkte) best = (default, double.NegativeInfinity);
        var w = Werkbank.Meine;
        var x = Werkbank.Feld(ref w.X, bis);
        for (var l = 0; l < RueckZahl; l++)
        {
            var wissen = Lernen(r, l, takt, von, bis, kerzenJeStunde, w.Wissen);
            for (var g = 0; g < Vorsichten.Length; g++)
            {
                Signal(r, wissen, l, g, von, bis, bis, x);
                foreach (var h in Schwellen)
                    foreach (var st in Stopps)
                    {
                        var e = new Einstellung(g, l, h, st, takt);
                        var p = Spielen(r, x, e, von, bis, kerzenJeStunde, topf, einbruch, kosten).Punkte;
                        if (p > best.Punkte) best = (e, p);
                    }
            }
        }
        return best;
    }

    /// <summary>
    /// Dieselben Kursbewegungen in Blöcken von einem Tag neu gemischt: Gesamtanstieg und übliche
    /// Schwankung bleiben, jede längere Ordnung ist weg.
    /// </summary>
    /// <remarks>Die Felder gehören dem Thread und gelten nur bis zum nächsten Aufruf.</remarks>
    private static (double[] Auf, double[] Zu) Mischen(double[] auf, double[] zu, int bis, int block, Random z)
    {
        var folge = Enumerable.Range(0, (bis - 1) / block).ToArray();
        z.Shuffle(folge);
        var n = folge.Length * block + 1;
        double[] a = Werkbank.Feld(ref Werkbank.Meine.A, n), c = Werkbank.Feld(ref Werkbank.Meine.C, n);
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
    /// <summary>Ein Kursbild der fertigen Tabelle: Note, wie viele Kerzen es zeigten, mittlere Bewegung danach in Prozent.</summary>
    public readonly record struct BildNote(int Bild, double Note, int Kerzen, double Danach);

    /// <param name="Tabelle">Alle 200 Kursbilder der besten Einstellung, gelernt aus dem ganzen Lernteil.</param>
    /// <param name="Jetzt">Das Kursbild der jüngsten Kerze.</param>
    public sealed record Ergebnis(BildNote[] Tabelle, int Jetzt, Einstellung E, double Punkte, IReadOnlyList<TaktErgebnis> Takte, double Glueck, int Proben,
        int Vergleiche, Lauf Lernen, Lauf Pruefen, double HaltenErtrag, double HaltenEinbruch, double GleichErtrag,
        double Zeitpunkte, int Von, int Grenze, int Bis);

    /// <summary>
    /// Die ganze Suche: beste Einstellung auf dem Lernteil (zwei Drittel), Glücksprobe ebenfalls nur
    /// dort, danach genau EIN Lauf auf dem Prüfteil. Der Takt wird allein nach dem Lernteil gewählt.
    /// </summary>
    /// <param name="rueck">Die Rückblicke in Kerzen; der längste ist zugleich der Vorlauf am Anfang der Reihe.</param>
    /// <param name="jeStunde">Kerzen je Börsenstunde: 1, bei Viertelstunden 4, bei Tageskerzen etwa 1/9.</param>
    public static Ergebnis Suchen(double[] auf, double[] zu, double[] takte, int[] rueck, double jeStunde, double kerzenJahr, double kerzenJeTag,
        double topf, double einbruch, Kosten kosten, int proben, int faeden, Action<string>? schritt = null, TaskScheduler? planer = null)
    {
        int von = rueck[^1] + 1, bis = zu.Length, grenze = von + (bis - von) * 2 / 3;
        if (grenze - von < 400) throw new BoersenFehler("Für dieses Wertpapier gibt es in diesem Zeitraum zu wenige Kurse zum Trainieren – einen längeren wählen");
        var opt = new ParallelOptions { MaxDegreeOfParallelism = faeden, TaskScheduler = planer ?? TaskScheduler.Default };
        var r = Vorbereiten(auf, zu, rueck, kerzenJahr, von, grenze);
        var je = new TaktErgebnis[takte.Length];
        Parallel.For(0, takte.Length, opt, t =>
        {
            var (e, p) = Beste(r, takte[t], von, grenze, jeStunde, topf, einbruch, kosten);
            var x = new double[grenze];
            Signal(r, Lernen(r, e.Rueck, takte[t], von, grenze, jeStunde), e.Rueck, e.Vorsicht, von, grenze, grenze, x);
            je[t] = new(takte[t], e, p, Spielen(r, x, e, von, grenze, jeStunde, topf, einbruch, kosten, genau: true));
            schritt?.Invoke($"{JeTakt} Vergleiche im Takt {takte[t]:0.##} h gerechnet");
        });
        var sieger = je.MaxBy(x => x.Punkte)!;

        var besser = 0;
        var block = Math.Max(4, (int)Math.Round(kerzenJeTag));
        Parallel.For(0, proben, opt, k =>
        {
            var (a, c) = Mischen(auf, zu, grenze, block, new Random(4711 + k));
            var q = Vorbereiten(a, c, rueck, kerzenJahr, von, c.Length, Werkbank.Meine);
            foreach (var t in takte)
                if (Beste(q, t, von, c.Length, jeStunde, topf, einbruch, kosten).Punkte >= sieger.Punkte)
                {
                    Interlocked.Increment(ref besser);
                    break;
                }
            schritt?.Invoke("Glücksprobe: dieselbe Suche auf gemischten Kursen");
        });

        var bestand = new double[bis - grenze];
        var wissen = Lernen(r, sieger.E.Rueck, sieger.Takt, von, grenze, jeStunde);
        var signal = new double[bis];
        Signal(r, wissen, sieger.E.Rueck, sieger.E.Vorsicht, von, grenze, bis, signal);
        var noten = new double[Bilder];
        Noten(wissen, sieger.E.Vorsicht, -1, noten);
        var tabelle = noten.Select((x, b) =>
        {
            var z = wissen.Zahl.Sum(t => t[b]);
            return new BildNote(b, x, (int)z, z > 0 ? 100 * wissen.Roh[b] / z : 0);
        }).ToArray();
        var pruefen = Spielen(r, signal, sieger.E, grenze, bis, jeStunde, topf, einbruch, kosten, true, bestand);
        double spitze = 0, dd = 0;
        for (var i = grenze; i < bis; i++) { spitze = Math.Max(spitze, zu[i]); dd = Math.Max(dd, 1 - zu[i] / spitze); }
        var halten = 100 * (zu[bis - 1] / zu[grenze] - 1) - 100 * kosten.Fuer(topf) / topf;
        return new(tabelle, r.Bild[sieger.E.Rueck][bis - 1], sieger.E, sieger.Punkte, je, (besser + 1.0) / (proben + 1), proben, takte.Length * JeTakt, sieger.Lernen,
            pruefen, halten, 100 * dd, halten * pruefen.Investiert / 100, Zeitpunktprobe(zu, grenze, bestand), von, grenze, bis);
    }
}
