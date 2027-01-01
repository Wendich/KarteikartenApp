namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Schreibt mit, wann ein Training wie viel gekauft und verkauft hat, für das Kursdiagramm mit den senkrechten Linien
/// (wwwroot/boerse/spiel/handelsbild.js). Mitgeschrieben wird nur beim gewählten Sieger, nie in der Suche: Dort laufen
/// Hunderttausende Durchgänge, und jeder Eintrag kostete Zeit.
/// </summary>
internal sealed class BoersenHandelsBuch
{
    private readonly List<(int Papier, int Takt, bool Kauf, double Kurs, double Betrag, double Anteil, string Grund)> _liste = [];

    public int Zahl => _liste.Count;
    public IEnumerable<(int Takt, bool Kauf, double Kurs, string Grund)> Liste => _liste.Select(x => (x.Takt, x.Kauf, x.Kurs, x.Grund));

    /// <param name="papier">Nummer im Korb, bei einem einzelnen Papier 0.</param>
    /// <param name="betrag">Der gehandelte Wert ohne Gebühr.</param>
    public void Kauf(int papier, int takt, double kurs, double betrag, string grund = "") => _liste.Add((papier, takt, true, kurs, betrag, 0, grund));

    /// <param name="anteil">Wie viel Prozent des Bestands weggingen.</param>
    public void Verkauf(int papier, int takt, double kurs, double betrag, double anteil, string grund) => _liste.Add((papier, takt, false, kurs, betrag, anteil, grund));

    /// <summary>Kurse und Handel eines Abschnitts, so wie die Seite sie zeichnet.</summary>
    /// <param name="grenze">Der erste Takt des Prüfteils. Dort beginnt jeder Lauf neu mit dem Startguthaben.</param>
    public object Zeigen(IReadOnlyList<(string Symbol, string Name, IReadOnlyList<Kerze> Kerzen)> papiere, int von, int grenze) => new
    {
        grenze = papiere[0].Kerzen[Math.Min(grenze, papiere[0].Kerzen.Count - 1)].Ts,
        papiere = papiere.Select((p, nr) => new
        {
            symbol = p.Symbol, name = p.Name,
            kurse = Enumerable.Range(von, Math.Max(0, p.Kerzen.Count - von)).Where(i => p.Kerzen[i].Close > 0).Select(i => new[] { p.Kerzen[i].Ts, Math.Round(p.Kerzen[i].Close, 6) }).ToArray(),
            handel = _liste.Where(x => x.Papier == nr).OrderBy(x => x.Takt).Select(x => new
            {
                ts = p.Kerzen[x.Takt].Ts, kauf = x.Kauf, kurs = Math.Round(x.Kurs, 6), betrag = Math.Round(x.Betrag, 2),
                anteil = Math.Round(x.Anteil, 1), grund = x.Grund, pruef = x.Takt >= grenze,
            }).ToArray(),
        }).ToArray(),
    };
}
