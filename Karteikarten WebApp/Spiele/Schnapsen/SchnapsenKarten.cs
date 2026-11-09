namespace Karteikarten_WebApp.Spiele.Schnapsen;

public enum Farbe { Eichel, Gras, Herz, Schellen }

/// <summary>Ränge von niedrig nach hoch; der Wert entspricht der Stärke im Stich.</summary>
public enum Rang { Unter, Ober, Koenig, Zehn, Ass }

/// <summary>Eine Karte des 20er Blatts (deutsche Farben).</summary>
public readonly record struct Karte(Farbe Farbe, Rang Rang)
{
    public int Augen => Rang switch { Rang.Ass => 11, Rang.Zehn => 10, Rang.Koenig => 4, Rang.Ober => 3, _ => 2 };

    /// <summary>Eindeutige Kennung, zugleich Dateiname der Kartengrafik (z. B. „herz-ober“).</summary>
    public string Id => FarbKey(Farbe) + "-" + RangKey(Rang);

    public int Index => (int)Farbe * 5 + (int)Rang;

    public string Text => FarbName(Farbe) + " " + RangName(Rang);

    public static Karte VonIndex(int index) => new((Farbe)(index / 5), (Rang)(index % 5));

    public static string FarbKey(Farbe f) => f.ToString().ToLowerInvariant();

    public static string RangKey(Rang r) => r switch { Rang.Koenig => "koenig", _ => r.ToString().ToLowerInvariant() };

    public static string FarbName(Farbe f) => f.ToString();

    public static string RangName(Rang r) => r switch { Rang.Koenig => "König", _ => r.ToString() };
}

public static class SchnapsenStapel
{
    public static readonly Farbe[] Farben = { Farbe.Eichel, Farbe.Gras, Farbe.Herz, Farbe.Schellen };

    public static List<Karte> NeuGemischt(Random zufall)
    {
        var deck = Enumerable.Range(0, 20).Select(Karte.VonIndex).ToList();
        for (var i = deck.Count - 1; i > 0; i--)
        {
            var j = zufall.Next(i + 1);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }
        return deck;
    }
}
