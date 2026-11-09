namespace Karteikarten_WebApp.Spiele.Uno;

/// <summary>Was ein Bot sehen darf: die eigene Hand und öffentlich bekannte Informationen, keine fremden Hände.</summary>
public sealed record BotSicht(
    IReadOnlyList<Karte> Hand,
    Karte Top,
    string AktuelleFarbe,
    int ZuZiehen,
    IReadOnlyList<int> HandgroessenReihum,
    Func<int, bool> Spielbar,
    bool NachZiehen);

public readonly record struct BotZug(bool Ziehen, int Index, string? Farbe)
{
    public static BotZug Karte(int index, string? farbe) => new(false, index, farbe);
    public static BotZug Nachziehen => new(true, -1, null);
}

/// <summary>
/// Die drei Bot-Stufen. Die Gewichte stammen aus Simulationen (je 6000 Partien mit je einem Bot jeder Stufe):
/// Leicht gewinnt rund 13 %, Mittel rund 37 %, Schwer rund 49 % der Partien (bei Gleichstand wären es 33 %).
/// <list type="bullet">
/// <item>Leicht: spielt eine zufällige passende Karte, zieht manchmal freiwillig und wählt zufällige Farben.</item>
/// <item>Mittel: bevorzugt hohe Zahlen und leicht die meistgehaltene Farbe, spart Joker auf, wählt aber Farben zufällig.</item>
/// <item>Schwer: bleibt klar bei der meistgehaltenen Farbe, wählt mit Jokern die Farbe, die er am häufigsten auf der Hand hat,
/// setzt Aktionskarten gegen Gegner mit wenigen Karten ein, kontert mit +2/+4 und behält Joker bis die Hand klein ist.</item>
/// </list>
/// Eine Gegenprobe mit „klügeren“ Regeln (Kartenzählen, Farbwahl nach den Farben, die dem Nächsten fehlen) war in der Simulation schlechter
/// und ist deshalb nicht enthalten.
/// </summary>
public static class UnoBots
{
    public static BotZug Waehle(BotStufe stufe, BotSicht sicht)
    {
        var passend = Enumerable.Range(0, sicht.Hand.Count).Where(sicht.Spielbar).ToList();
        if (passend.Count == 0)
            return BotZug.Nachziehen;

        return stufe switch
        {
            BotStufe.Leicht => Leicht(sicht, passend),
            BotStufe.Mittel => Solide(sicht, passend, aktionBonus: 0, jokerGrenze: 0, stapelBonus: 0, farbGewicht: 1, kluger: false),
            _ => Solide(sicht, passend, aktionBonus: 6, jokerGrenze: 2, stapelBonus: 4, farbGewicht: 3, kluger: true),
        };
    }

    private static string ZufallsFarbe() => UnoStapel.Farben[Random.Shared.Next(UnoStapel.Farben.Length)];

    private static BotZug Leicht(BotSicht s, List<int> passend)
    {
        if (s.ZuZiehen == 0 && !s.NachZiehen && Random.Shared.NextDouble() < 0.15)
            return BotZug.Nachziehen;
        var i = passend[Random.Shared.Next(passend.Count)];
        return BotZug.Karte(i, s.Hand[i].IstJoker ? ZufallsFarbe() : null);
    }

    private static string? MeistFarbe(IEnumerable<Karte> hand) =>
        hand.Where(k => k.Farbe is not null)
            .GroupBy(k => k.Farbe!)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

    private static BotZug Solide(BotSicht s, List<int> passend, double aktionBonus, int jokerGrenze, double stapelBonus, double farbGewicht, bool kluger)
    {
        var meist = MeistFarbe(s.Hand);
        var naechste = s.HandgroessenReihum.Count > 0 ? s.HandgroessenReihum[0] : 99;
        var ohneJoker = passend.Where(i => !s.Hand[i].IstJoker).ToList();
        // Joker nur spielen, wenn nichts anderes passt oder die Hand klein ist.
        var kandidaten = ohneJoker.Count > 0 && s.Hand.Count > jokerGrenze ? ohneJoker : passend;

        double Bewertung(int i)
        {
            var k = s.Hand[i];
            var punkte = k.Art == "zahl" ? int.Parse(k.Wert) / 10.0 : 0;
            if (k.Art == "aktion" && naechste <= 3) punkte += aktionBonus;
            if (k.Farbe is not null && k.Farbe == meist) punkte += farbGewicht;
            if (s.ZuZiehen > 0 && k.IstZiehKarte) punkte += stapelBonus;
            if (k.IstJoker) punkte -= 5;
            return punkte;
        }

        var beste = kandidaten.OrderByDescending(Bewertung).First();
        var karte = s.Hand[beste];
        return BotZug.Karte(beste, karte.IstJoker ? (kluger ? HaeufigsteFarbe(s, beste) : ZufallsFarbe()) : null);
    }

    private static string HaeufigsteFarbe(BotSicht s, int gespielterIndex)
    {
        var eigene = s.Hand.Where((_, i) => i != gespielterIndex && s.Hand[i].Farbe is not null)
            .GroupBy(k => k.Farbe!)
            .ToDictionary(g => g.Key, g => g.Count());
        return eigene.Count == 0
            ? ZufallsFarbe()
            : UnoStapel.Farben.OrderByDescending(f => eigene.GetValueOrDefault(f)).ThenBy(_ => Random.Shared.Next()).First();
    }
}
