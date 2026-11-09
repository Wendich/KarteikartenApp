namespace Karteikarten_WebApp.Spiele.Uno;

/// <summary>
/// Eine Spielkarte. Art: "zahl", "aktion" oder "joker". Farben: rot, gelb, gruen, blau (Joker haben keine).
/// Werte: "0"–"9", "plus2", "richtung", "aussetzen", "farbwahl", "plus4".
/// </summary>
public sealed record Karte(string Art, string? Farbe, string Wert)
{
    public bool IstJoker => Art == "joker";
    public bool IstZiehKarte => Wert is "plus2" or "plus4";

    public static string FarbName(string? farbe) => farbe switch
    {
        "rot" => "Rot",
        "gelb" => "Gelb",
        "gruen" => "Grün",
        "blau" => "Blau",
        _ => "",
    };

    public string Text => Wert switch
    {
        "plus2" => $"{FarbName(Farbe)} +2",
        "richtung" => $"{FarbName(Farbe)} Richtungswechsel",
        "aussetzen" => $"{FarbName(Farbe)} Aussetzen",
        "farbwahl" => "Farbwahl",
        "plus4" => "Farbwahl +4",
        _ => $"{FarbName(Farbe)} {Wert}",
    };
}

/// <summary>Das Kartendeck (108 Karten) und das Mischen.</summary>
public static class UnoStapel
{
    public static readonly string[] Farben = { "rot", "gelb", "gruen", "blau" };

    public static List<Karte> NeuGemischt()
    {
        var deck = new List<Karte>(108);
        foreach (var farbe in Farben)
        {
            deck.Add(new Karte("zahl", farbe, "0"));
            for (var zahl = 1; zahl <= 9; zahl++)
            {
                deck.Add(new Karte("zahl", farbe, zahl.ToString()));
                deck.Add(new Karte("zahl", farbe, zahl.ToString()));
            }
            foreach (var aktion in new[] { "plus2", "richtung", "aussetzen" })
            {
                deck.Add(new Karte("aktion", farbe, aktion));
                deck.Add(new Karte("aktion", farbe, aktion));
            }
        }
        for (var i = 0; i < 4; i++)
        {
            deck.Add(new Karte("joker", null, "farbwahl"));
            deck.Add(new Karte("joker", null, "plus4"));
        }
        Mischen(deck);
        return deck;
    }

    public static void Mischen<T>(IList<T> liste)
    {
        for (var i = liste.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (liste[i], liste[j]) = (liste[j], liste[i]);
        }
    }
}
