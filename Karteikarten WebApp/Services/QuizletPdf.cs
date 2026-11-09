using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Liest ein von Quizlet als PDF gedrucktes Set (zweispaltig: Begriff | Definition)
/// ohne KI aus. Die Spalten werden über die x-Position der Wörter getrennt.
/// </summary>
public static class QuizletPdf
{
    public sealed record Ergebnis(string Titel, List<(string Vorne, string Hinten)> Karten);

    private const double SpaltenGrenze = 268;   // Begriffe beginnen bei ~60, Definitionen bei ~274
    private const double KopfFuss = 22;         // Kopf-/Fußzeile des Browser-Drucks
    private const double ZeilenToleranz = 4;
    private const double NeuerEintragAbstand = 30; // Zeilenumbruch ~19, nächster Eintrag ~44

    public static Ergebnis Lesen(Stream pdf)
    {
        using var dok = PdfDocument.Open(pdf);
        var karten = new List<(string, string)>();
        var titel = "";
        var startGefunden = false;

        foreach (var seite in dok.GetPages())
        {
            var woerter = seite.GetWords()
                .Select(w => (W: w, Y: seite.Height - w.BoundingBox.Top))
                .Where(x => x.Y > KopfFuss && x.Y < seite.Height - KopfFuss)
                .ToList();

            var zeilen = ZeilenBilden(woerter);

            if (seite.Number == 1 || !startGefunden)
            {
                var idx = zeilen.FindIndex(z => z.Text.StartsWith("Terms in this set", StringComparison.OrdinalIgnoreCase)
                    || z.Text.StartsWith("Begriffe in diesem Set", StringComparison.OrdinalIgnoreCase));
                if (seite.Number == 1)
                    titel = TitelErmitteln(zeilen, idx);
                if (idx < 0)
                    continue;
                startGefunden = true;
                zeilen = zeilen.Skip(idx + 1).ToList();
            }

            double letzteY = double.NegativeInfinity;
            var links = new List<string>();
            var rechts = new List<string>();

            void Abschliessen()
            {
                var v = string.Join(" ", links).Trim();
                var h = string.Join(" ", rechts).Trim();
                if (v.Length > 0 || h.Length > 0)
                    karten.Add((v, h));
                links.Clear();
                rechts.Clear();
            }

            foreach (var z in zeilen)
            {
                if (z.Y - letzteY > NeuerEintragAbstand)
                    Abschliessen();
                letzteY = z.Y;
                var l = string.Join(" ", z.Woerter.Where(w => w.BoundingBox.Left < SpaltenGrenze).Select(w => w.Text));
                var r = string.Join(" ", z.Woerter.Where(w => w.BoundingBox.Left >= SpaltenGrenze).Select(w => w.Text));
                if (l.Length > 0) links.Add(l);
                if (r.Length > 0) rechts.Add(r);
            }
            Abschliessen();
        }

        return new Ergebnis(titel, karten.Where(k => k.Item1.Length > 0 && k.Item2.Length > 0).ToList());
    }

    private sealed record Zeile(double Y, List<Word> Woerter)
    {
        public string Text => string.Join(" ", Woerter.Select(w => w.Text));
    }

    private static List<Zeile> ZeilenBilden(List<(Word W, double Y)> woerter)
    {
        var zeilen = new List<Zeile>();
        foreach (var (w, y) in woerter.OrderBy(x => x.Y).ThenBy(x => x.W.BoundingBox.Left))
        {
            var z = zeilen.Count > 0 ? zeilen[^1] : null;
            if (z is not null && Math.Abs(z.Y - y) <= ZeilenToleranz)
                z.Woerter.Add(w);
            else
                zeilen.Add(new Zeile(y, new List<Word> { w }));
        }
        foreach (var z in zeilen)
            z.Woerter.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        return zeilen;
    }

    // Der Titel steht auf Seite 1 groß unter den Aktionsknöpfen, vor „studiers recently“.
    private static string TitelErmitteln(List<Zeile> zeilen, int start)
    {
        var ende = zeilen.FindIndex(z => z.Text.Contains("studiers", StringComparison.OrdinalIgnoreCase)
            || z.Text.Contains("reviews", StringComparison.OrdinalIgnoreCase));
        if (ende < 0) ende = start > 0 ? start : zeilen.Count;
        var teile = zeilen.Take(ende)
            .Where(z => z.Y > 95 && z.Woerter.Count > 0 && z.Woerter[0].BoundingBox.Left < 60)
            .Select(z => z.Text);
        return string.Join(" ", teile).Trim();
    }
}
