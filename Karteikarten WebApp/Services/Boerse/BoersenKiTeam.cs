using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Was deploy/boerse/kitraining/team.py für den Reiter „KI-Team“ ablegt: Kurse und Entscheidungen der 24 Netze. Hier wird daraus für eine beliebige Auswahl von Aktien,
/// einen beliebigen Zeitraum und beliebige Ein- und Auszahlungen ein Depot gerechnet. Dieselbe Rechnung wie <c>fuehren</c> in team.py: Wer dort etwas ändert, ändert es auch hier.
/// </summary>
public static class BoersenKiTeam
{
    public const double Kosten = .0025, Schwelle = .5, Hoechstens = .05;
    public static readonly string[] Teams = ["fest", "lernend"];

    /// <summary>Eine Region: Handelstage und je Tag, wie stark jede Aktie seit dem Vortag wuchs (1 = unverändert).</summary>
    public sealed class Region
    {
        public required string Name { get; init; }
        public required string[] Symbole { get; init; }
        public required Dictionary<string, int> Nr { get; init; }
        public required List<int> Tage { get; init; }
        public required List<float[]> Wuchs { get; init; }
        /// <summary>Je Team die Entscheidungen, aufsteigend: Abend und Geld je Aktie (1 = üblich, 0 oder weniger = nicht dabei).</summary>
        public required Dictionary<string, List<(int Tag, float[] Wunsch)>> Beschluesse { get; init; }
    }

    private sealed record Kopf(string Region, string[] Symbole, int[] Tage, string[] Arten);
    private sealed record Beschluss(string Region, int Tag, double Ts, Dictionary<string, float> Wunsch);
    private static readonly JsonSerializerOptions Klein = new() { PropertyNameCaseInsensitive = true };
    private static readonly Lock Schloss = new();
    private static (DateTime Stand, Region[] Regionen)? _geladen;

    private static string Pfad(string name) => Path.Combine(KiTraining.Ordner, "team", name);
    /// <summary>Wechselt, sobald es neue Kurse oder Entscheidungen gibt. anzeige.json schreibt team.py als Letztes.</summary>
    public static DateTime Stand => File.GetLastWriteTimeUtc(Pfad("anzeige.json"));
    public static bool Bereit => File.Exists(Pfad("anzeige.json")) && File.Exists(Pfad("kurse-US.bin")) && File.Exists(Pfad("kurse-EU.bin"));
    public static bool VerlaufDa => File.Exists(Pfad("verlauf-US.bin")) && File.Exists(Pfad("verlauf-EU.bin"));

    public static Region[] Regionen()
    {
        lock (Schloss)
        {
            if (_geladen is { } g && g.Stand == Stand) return g.Regionen;
            if (!Bereit) throw new BoersenFehler("Das KI-Team hat noch keine Kurse. Versuch es in ein paar Minuten noch einmal.");
            var stand = Stand;
            var alle = Teams.ToDictionary(t => t, t => File.Exists(Pfad(t == "fest" ? "beschluesse.json" : "beschluesse-lernend.json"))
                ? JsonSerializer.Deserialize<Beschluss[]>(File.ReadAllBytes(Pfad(t == "fest" ? "beschluesse.json" : "beschluesse-lernend.json")), Klein)! : []);
            Region[] neu = [.. new[] { "US", "EU" }.Select(r => Laden(r, alle))];
            _geladen = (stand, neu);
            return neu;
        }
    }

    private static (Kopf K, float[][][] Tafeln) Lesen(string name)
    {
        var roh = File.ReadAllBytes(Pfad(name));
        var ende = Array.IndexOf(roh, (byte)'\n');
        var k = JsonSerializer.Deserialize<Kopf>(roh.AsSpan(0, ende), Klein)!;
        var zahlen = MemoryMarshal.Cast<byte, float>(roh.AsSpan(ende + 1));
        var n = k.Symbole.Length;
        var tafeln = new float[k.Arten.Length][][];
        for (var a = 0; a < tafeln.Length; a++)
        {
            tafeln[a] = new float[k.Tage.Length][];
            for (var i = 0; i < k.Tage.Length; i++) tafeln[a][i] = zahlen.Slice((a * k.Tage.Length + i) * n, n).ToArray();
        }
        return (k, tafeln);
    }

    private static Region Laden(string name, Dictionary<string, Beschluss[]> alle)
    {
        var (neu, neuTafeln) = Lesen($"kurse-{name}.bin");
        var alt = VerlaufDa ? Lesen($"verlauf-{name}.bin") : ((Kopf K, float[][][] Tafeln)?)null;
        string[] symbole = [.. neu.Symbole.Union(alt?.K.Symbole ?? [])];
        var nr = symbole.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i);
        float[] Umlegen(float[] zeile, string[] von, float leer)
        {
            var aus = new float[symbole.Length];
            Array.Fill(aus, leer);
            for (var j = 0; j < von.Length; j++) aus[nr[von[j]]] = zeile[j];
            return aus;
        }
        List<int> tage = [];
        List<float[]> wuchs = [];
        List<(int, float[])> fest = [];
        // Bis zu ihrem letzten Tag gilt die lange Datei, danach die frische: Der frischen fehlen Aktien, die früher selten gehandelt wurden, und die stünden sonst ab 2024 still.
        var grenze = alt?.K.Tage[^1] ?? 0;
        if (alt is { } a)
            for (var i = 0; i < a.K.Tage.Length; i++)
            {
                tage.Add(a.K.Tage[i]); wuchs.Add(Umlegen(a.Tafeln[0][i], a.K.Symbole, 1));
                if (a.Tafeln[1][i][0] >= 0) fest.Add((a.K.Tage[i], Umlegen(a.Tafeln[1][i], a.K.Symbole, 0)));
            }
        for (var i = 0; i < neu.Tage.Length; i++) if (neu.Tage[i] > grenze) { tage.Add(neu.Tage[i]); wuchs.Add(Umlegen(neuTafeln[0][i], neu.Symbole, 1)); }
        var beschluesse = Teams.ToDictionary(t => t, t =>
        {
            var echt = alle[t].Where(b => b.Region == name).OrderBy(b => b.Tag).Select(b =>
            {
                var w = new float[symbole.Length];
                foreach (var (s, x) in b.Wunsch) if (nr.TryGetValue(s, out var j)) w[j] = x;
                return (b.Tag, w);
            }).ToList();
            // Nachgerechnete Wochen nur bis zur ersten echten Entscheidung: Was wirklich gespeichert wurde, geht vor.
            return t == "fest" ? [.. fest.Where(f => echt.Count == 0 || f.Item1 < echt[0].Tag), .. echt] : echt;
        });
        return new Region { Name = name, Symbole = symbole, Nr = nr, Tage = tage, Wuchs = wuchs, Beschluesse = beschluesse };
    }

    /// <summary>Betrag über 0 zahlt ein. Sonst wird der Anteil (0 bis 1) des Depots verkauft und ausgezahlt. Gilt am ersten Handelstag nach <paramref name="Tag"/>.</summary>
    public readonly record struct Buchung(int Tag, double Betrag, double Anteil = 0);

    public sealed class Lauf
    {
        public required Region Region { get; init; }
        /// <summary>Stellen der ausgewählten Aktien in <see cref="Region.Symbole"/>; alle Listen hier laufen in derselben Reihenfolge.</summary>
        public required int[] Wahl { get; init; }
        public required double[] Geld, GeldHalten, Einstand, Gewinn, GewinnHalten, Kurs, Ueber, Wunsch;
        /// <summary>Tag, Gewinn der KI, Gewinn beim Halten, beides nach Gebühren.</summary>
        public List<(int Tag, double Ki, double Halten)> Kurve { get; } = [];
        /// <summary>Je Buchung der Tag der Ausführung (0 = wartet noch) und was ausgezahlt wurde.</summary>
        public required (int Tag, double Betrag, double Halten)[] Ausgefuehrt { get; init; }
        /// <summary>Die letzte Umschichtung: je Aktie gekauft (über 0) oder verkauft (unter 0).</summary>
        public double[]? Wechsel { get; set; }
        public int WechselTag { get; set; }
        public double Gebuehren { get; set; }
        public int Handel { get; set; }
        public int TageDabei { get; set; }
        public double Wert => Geld.Sum() + Bar;
        public double WertHalten => GeldHalten.Sum();
        public double Bar { get; set; }
    }

    /// <summary>Der Wunsch des Teams für diese Auswahl: im Schnitt 1, keine Aktie über 5 %. In kleinen Listen darf eine bis zum Dreifachen des Üblichen bekommen.</summary>
    public static double[] Zuschneiden(float[] wunsch, int[] wahl)
    {
        var w = new double[wahl.Length];
        for (var j = 0; j < w.Length; j++) w[j] = Math.Max(0, wunsch[wahl[j]]);
        var n = w.Count(x => x > 0);
        if (n == 0) return w;
        var grenze = Math.Max(Hoechstens, 3.0 / n) * n;
        for (var runde = 0; runde < 21; runde++)
        {
            var schnitt = w.Sum() / n;
            for (var j = 0; j < w.Length; j++) w[j] = runde < 20 ? Math.Min(w[j] / schnitt, grenze) : w[j] / schnitt;
        }
        return w;
    }

    /// <summary>Buchungen nach Tag aufsteigend, die erste ist eine Einzahlung. <paramref name="bis"/>: letzter Tag, der noch zählt.
    /// <paramref name="gleich"/>: zum Vergleich ohne KI, jede Aktie gleich viel, auch solche, die erst später dazukommen.</summary>
    public static Lauf Fuehren(Region r, int[] wahl, string team, IReadOnlyList<Buchung> buchungen, int bis = int.MaxValue, bool gleich = false)
    {
        var n = wahl.Length;
        double[] Neu() => new double[n];
        var l = new Lauf
        {
            Region = r, Wahl = wahl, Geld = Neu(), GeldHalten = Neu(), Einstand = Neu(), Gewinn = Neu(), GewinnHalten = Neu(), Kurs = [.. Enumerable.Repeat(1.0, n)], Ueber = Neu(), Wunsch = Neu(),
            Ausgefuehrt = new (int, double, double)[buchungen.Count],
        };
        var (h, b) = (l.Geld, l.GeldHalten);
        var beschluesse = r.Beschluesse[team];
        double ein = 0, aus = 0, ausHalten = 0;
        int dran = -1, offen = 0;
        if (buchungen.Count == 0 || beschluesse.Count == 0) return l;
        var start = r.Tage.BinarySearch(buchungen[0].Tag);
        for (var i = start >= 0 ? start + 1 : ~start; i < r.Tage.Count && r.Tage[i] <= bis; i++)
        {
            var (tag, wuchs) = (r.Tage[i], r.Wuchs[i]);
            if (l.TageDabei > 0)
                for (var j = 0; j < n; j++)
                {
                    var g = (double)wuchs[wahl[j]];
                    l.Gewinn[j] += h[j] * (g - 1); l.GewinnHalten[j] += b[j] * (g - 1);
                    h[j] *= g; b[j] *= g; l.Kurs[j] *= g;
                }
            var vorher = dran;
            while (dran + 1 < beschluesse.Count && beschluesse[dran + 1].Tag < tag) dran++;
            if (dran < 0) continue;   // noch keine Entscheidung: Das Geld wartet
            var neuerBeschluss = dran != vorher;
            if (neuerBeschluss) l.Wunsch = gleich ? [.. wahl.Select(j => beschluesse[dran].Wunsch[j] > 0 ? 1.0 : 0)] : Zuschneiden(beschluesse[dran].Wunsch, wahl);
            var w = l.Wunsch;
            var dabei = w.Count(x => x > 0);
            if (dabei == 0) continue;
            for (; offen < buchungen.Count && buchungen[offen].Tag < tag; offen++)
            {
                var x = buchungen[offen];
                if (x.Betrag > 0)
                {
                    ein += x.Betrag; l.Ausgefuehrt[offen] = (tag, 0, 0);
                    for (var j = 0; j < n; j++)
                    {
                        if (w[j] <= 0) continue;
                        var je = x.Betrag / dabei / (1 + Kosten);
                        b[j] += je; l.GewinnHalten[j] -= je * Kosten;
                        if (neuerBeschluss) continue;      // dann verteilt gleich die Umschichtung unten
                        var kauf = je * w[j];
                        h[j] += kauf; l.Einstand[j] += kauf; l.Gewinn[j] -= kauf * Kosten; l.Gebuehren += kauf * Kosten; l.Handel++;
                    }
                    if (neuerBeschluss) l.Bar += x.Betrag;
                }
                else
                {
                    double weg = 0, wegHalten = 0;
                    for (var j = 0; j < n; j++)
                    {
                        var (v, vb) = (h[j] * x.Anteil, b[j] * x.Anteil);
                        weg += v; wegHalten += vb; h[j] -= v; b[j] -= vb; l.Einstand[j] *= 1 - x.Anteil;
                        l.Gewinn[j] -= v * Kosten; l.GewinnHalten[j] -= vb * Kosten; l.Gebuehren += v * Kosten;
                        if (v > 0) l.Handel++;
                    }
                    var betrag = weg * (1 - Kosten) + l.Bar * x.Anteil;
                    l.Bar *= 1 - x.Anteil; aus += betrag; ausHalten += wegHalten * (1 - Kosten);
                    l.Ausgefuehrt[offen] = (tag, betrag, wegHalten * (1 - Kosten));
                }
            }
            if (neuerBeschluss) Umschichten(l, w, dabei, tag);
            l.TageDabei++;
            var (wert, wertHalten) = (l.Wert, l.WertHalten);
            for (var j = 0; j < n; j++) if (w[j] > 0 && h[j] * dabei > wert) l.Ueber[j]++;
            l.Kurve.Add((tag, wert + aus - ein, wertHalten + ausHalten - ein));
        }
        return l;
    }

    private static void Umschichten(Lauf l, double[] w, int dabei, int tag)
    {
        var h = l.Geld;
        var einheit = l.Wert / dabei;
        if (einheit <= 0) return;
        var d = new double[h.Length];
        double dazu = 0;
        for (var j = 0; j < h.Length; j++)
        {
            d[j] = w[j] * einheit - h[j];
            if (Math.Abs(d[j]) <= Schwelle * einheit && h[j] > 0 && w[j] > 0) d[j] = 0;
            if (d[j] < 0) l.Bar -= d[j] * (1 - Kosten); else dazu += d[j];
        }
        var passt = Math.Min(1, l.Bar / (1 + Kosten) / Math.Max(dazu, 1e-9));
        for (var j = 0; j < h.Length; j++)
        {
            if (d[j] == 0) continue;
            if (d[j] > 0) { d[j] *= passt; l.Bar -= d[j] * (1 + Kosten); l.Einstand[j] += d[j]; }
            else l.Einstand[j] *= 1 + d[j] / h[j];
            h[j] += d[j];
            if (h[j] < 1e-9) h[j] = 0;
            var k = Math.Abs(d[j]) * Kosten;
            l.Gewinn[j] -= k; l.Gebuehren += k; l.Handel++;
        }
        (l.Wechsel, l.WechselTag) = (d, tag);
    }

    /// <summary>Kurven beider Regionen auf gemeinsamen Tagen; wo eine Feiertag hat, gilt ihr letzter Stand.</summary>
    public static List<double[]> Zusammen(IReadOnlyCollection<Lauf> laeufe)
    {
        var aus = new List<double[]>();
        var k = laeufe.Where(x => x.Kurve.Count > 0).Select(x => x.Kurve).ToArray();
        var wo = new int[k.Length];
        foreach (var tag in k.SelectMany(x => x.Select(y => y.Tag)).Distinct().Order())
        {
            double ki = 0, halten = 0;
            for (var i = 0; i < k.Length; i++)
            {
                while (wo[i] < k[i].Count && k[i][wo[i]].Tag <= tag) wo[i]++;
                if (wo[i] > 0) { ki += k[i][wo[i] - 1].Ki; halten += k[i][wo[i] - 1].Halten; }
            }
            aus.Add([tag, ki, halten]);
        }
        return aus;
    }

    /// <summary>Welche Aktien einer Liste das Team kennt und wie sich das Geld auf die Regionen verteilt: je zur Hälfte, in kleinen Listen nach Zahl der Aktien.</summary>
    public static (Region R, int[] Wahl, double Teil)[] Aufteilen(IEnumerable<string>? symbole, int amTag, string team)
    {
        var menge = symbole?.ToHashSet();
        var l = Regionen().Select(r =>
        {
            int[] wahl = [.. r.Symbole.Select((s, j) => (s, j)).Where(x => menge is null || menge.Contains(x.s)).Select(x => x.j)];
            var b = r.Beschluesse[team];
            var i = b.FindLastIndex(x => x.Tag <= amTag);
            var da = b.Count == 0 ? 0 : wahl.Count(j => b[Math.Max(i, 0)].Wunsch[j] > 0);
            return (R: r, Wahl: wahl, Da: da);
        }).Where(x => x.Da > 0).ToArray();
        var summe = l.Sum(x => x.Da);
        if (summe < 5) throw new BoersenFehler($"Aus dieser Liste kennt das KI-Team zu dieser Zeit nur {summe} Aktien. Es braucht mindestens 5, sonst gibt es nichts auszuwählen. " + KiTraining.Kennt);
        return [.. l.Select(x => (x.R, x.Wahl, l.Length == 1 ? 1 : l.All(y => y.Da >= 20) ? .5 : (double)x.Da / summe))];
    }

    private static (DateTime Zeit, Dictionary<string, string> Namen) _namen;
    public static string NameVon(string symbol)
    {
        var pfad = Path.Combine(KiTraining.Ordner, "kurse", "kurse.json");
        var zeit = File.GetLastWriteTimeUtc(pfad);
        if (_namen.Namen is null || _namen.Zeit != zeit)
            try { _namen = (zeit, JsonDocument.Parse(File.ReadAllBytes(pfad)).RootElement.GetProperty("namen").Deserialize<Dictionary<string, string>>()!); }
            catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException) { return symbol; }
        return _namen.Namen!.GetValueOrDefault(symbol, symbol);
    }
}
