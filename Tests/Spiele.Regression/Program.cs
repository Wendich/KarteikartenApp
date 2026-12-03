using Karteikarten_WebApp.Spiele.Uno;
using SchnapsenRaum = Karteikarten_WebApp.Spiele.Schnapsen.SchnapsenRaum;

NotizenRegression.Ausfuehren();
LokaleKiRegression.Ausfuehren();
PcBrueckeRegression.Ausfuehren();
LibreChatModellRegression.Ausfuehren();
KartenKiRegression.Ausfuehren();

var tests = new (string Name, Action Test)[]
{
    ("Automatische Raumnamen bleiben am Einladungscode gebunden", Raumnamen),
    ("+2 und +4 werden ohne Konter automatisch gezogen", AutomatischeStrafen),
    ("+2 auf +4 und +4 auf +2 bleiben stapelbar", Stapeln),
    ("Ziehstrafe kann trotz Konter freiwillig angenommen werden", StrafeAnnehmen),
    ("Ziehstrafe als letzte Karte wird vor Spielende gezogen", LetzteKarte),
    ("Gestapelte Strafe bleibt beim Fertigwerden erhalten", StapelnBeimFertigwerden),
    ("Neue Runde verwirft offene Strafen und Platzierungen", NeueRunde),
    ("Fertige Spieler werden bei der Ziehstrafe uebersprungen", FertigeUeberspringen),
    ("Ziehstrafe folgt der umgekehrten Spielrichtung", Spielrichtung),
    ("Ablage wird fuer automatische Ziehstrafe neu gemischt", Nachmischen),
    ("Leerer Stapel fuehrt nicht zu einer Endlosschleife", LeererStapel),
    ("Freiwillig gezogene Karte darf weiterhin sofort gelegt werden", SofortLegen),
    ("Nach freiwilligem Ziehen bleibt Passen moeglich", Passen),
    ("300 vollstaendige Bot-Partien behalten alle 108 Karten", GanzePartien),
};

foreach (var (name, test) in tests)
{
    test();
    Console.WriteLine($"OK: {name}");
}
Console.WriteLine($"{tests.Length} Regressionstests bestanden.");

static void Pruefe(bool bedingung, string text)
{
    if (!bedingung)
        throw new InvalidOperationException(text);
}

static void Erfolgreich(string? fehler) => Pruefe(fehler is null, fehler ?? "");
static Karte Zahl(string farbe = "blau", string wert = "9") => new("zahl", farbe, wert);
static Karte Plus2(string farbe = "rot") => new("aktion", farbe, "plus2");
static Karte Plus4() => new("joker", null, "plus4");
static DateTime Jetzt() => new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

static UnoSpiel Szenario(params Karte[][] haende)
{
    var spiel = new UnoSpiel();
    for (var i = 0; i < haende.Length; i++)
        spiel.Spieler.Add(new UnoSpieler { Id = $"s{i}", Name = $"Spieler {i}" });
    do
    {
        spiel.ZurueckZurLobby();
        Erfolgreich(spiel.Starten(Jetzt()));
    } while (spiel.Top!.IstJoker);
    for (var i = 0; i < haende.Length; i++)
    {
        spiel.Spieler[i].Hand.Clear();
        spiel.Spieler[i].Hand.AddRange(haende[i]);
    }
    spiel.Ablage.Clear();
    spiel.Ablage.Add(Zahl("rot", "5"));
    spiel.Nachziehstapel.Clear();
    spiel.Nachziehstapel.AddRange(Enumerable.Range(0, 40).Select(_ => Zahl()));
    return spiel;
}

static void Raumnamen()
{
    var uno = new UnoRaum { Code = "123456", Besitzer = "test" };
    var schnapsen = new SchnapsenRaum { Code = "654321", Besitzer = "test" };
    Pruefe(uno.Name == "Farbspiel-Tisch-123456", "Farbspiel-Raumname fehlt.");
    Pruefe(schnapsen.Name == "Schnapsen-Tisch-654321", "Schnapsen-Raumname fehlt.");
    Pruefe(new UnoRaum { Code = "111111", Besitzer = "test" }.Name != uno.Name,
        "Unterschiedliche Codes brauchen unterschiedliche Namen.");
}

static void AutomatischeStrafen()
{
    foreach (var karte in new[] { Plus2(), Plus4() })
    {
        var spiel = Szenario([karte, Zahl()], [Zahl(), Zahl()], [Zahl(), Zahl()]);
        var ziel = spiel.Spieler[1];
        ziel.UnoBis = Jetzt().AddSeconds(2);
        Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
        Pruefe(ziel.Hand.Count == 2 + (karte.Wert == "plus2" ? 2 : 4), "Strafe nicht automatisch gezogen.");
        Pruefe(ziel.ZuZiehen == 0 && ziel.UnoBis is null && ziel.GezogenIndex is null,
            "Ziehstrafe hinterlaesst einen offenen Zustand.");
        Pruefe(spiel.Aktueller == spiel.Spieler[2], "Bestrafter Spieler muss aussetzen.");
        Pruefe(spiel.Ziehen(ziel, Jetzt()) is not null, "Spieler darf nicht doppelt ziehen.");
    }
    var zwei = Szenario([Plus2(), Zahl()], [Zahl(), Zahl()]);
    Erfolgreich(zwei.Legen(zwei.Spieler[0], 0, null, Jetzt()));
    Pruefe(zwei.Aktueller == zwei.Spieler[0] && zwei.Spieler[1].Hand.Count == 4,
        "Zu zweit muss der Ausspieler wieder dran sein.");
}

static void Stapeln()
{
    foreach (var (erste, zweite) in new[] { (Plus4(), Plus2("gruen")), (Plus2(), Plus4()) })
    {
        var spiel = Szenario([erste, Zahl()], [zweite, Zahl()], [Zahl(), Zahl()]);
        Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
        Pruefe(spiel.Aktueller == spiel.Spieler[1] && spiel.Spieler[1].Hand.Count == 2,
            "Kontermoeglichkeit wurde uebersprungen.");
        Pruefe(spiel.IstSpielbar(zweite, spiel.Spieler[1]), "Gemischtes Stapeln ist nicht spielbar.");
        Erfolgreich(spiel.Legen(spiel.Spieler[1], 0, "gelb", Jetzt()));
        Pruefe(spiel.Spieler[2].Hand.Count == 8 && spiel.Spieler.All(s => s.ZuZiehen == 0),
            "Gestapelte 6 Strafkarten fehlen.");
        Pruefe(spiel.Aktueller == spiel.Spieler[0], "Zug nach gestapelter Strafe falsch.");
    }
}

static void StrafeAnnehmen()
{
    var spiel = Szenario([Plus4(), Zahl()], [Plus2(), Zahl()], [Zahl(), Zahl()]);
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
    Erfolgreich(spiel.Ziehen(spiel.Spieler[1], Jetzt()));
    Pruefe(spiel.Spieler[1].Hand.Count == 6 && spiel.Spieler[1].ZuZiehen == 0,
        "Freiwillig angenommene Strafe falsch.");
    Pruefe(spiel.Aktueller == spiel.Spieler[2], "Strafe muss den Zug beenden.");
}

static void LetzteKarte()
{
    foreach (var karte in new[] { Plus2(), Plus4() })
    {
        var spiel = Szenario([karte], [Plus2(), Zahl()]);
        Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
        Pruefe(spiel.Phase == UnoPhase.Ende && spiel.Gewinner == spiel.Spieler[0], "Spielende falsch.");
        Pruefe(spiel.Spieler[1].Hand.Count == 2 + (karte.Wert == "plus2" ? 2 : 4),
            "Letzte Karte hat die Strafe verloren.");
        Pruefe(spiel.Spieler.All(s => s.ZuZiehen == 0 && s.Platz > 0), "Spielende hat offene Strafen.");
    }
}

static void FertigeUeberspringen()
{
    var spiel = Szenario([Zahl("rot", "7")], [Zahl(), Zahl()],
        [Plus2(), Zahl()], [Zahl(), Zahl()]);
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, null, Jetzt()));
    Pruefe(spiel.Spieler[0].Platz == 1, "Erster Spieler sollte fertig sein.");
    Erfolgreich(spiel.Ziehen(spiel.Spieler[1], Jetzt()));
    Erfolgreich(spiel.Legen(spiel.Spieler[2], 0, null, Jetzt()));
    Pruefe(spiel.Spieler[3].Hand.Count == 4 && spiel.Spieler[0].Hand.Count == 0,
        "Fertiger Spieler wurde bestraft.");
    Pruefe(spiel.Aktueller == spiel.Spieler[1], "Fertiger Spieler wird nicht uebersprungen.");
}

static void StapelnBeimFertigwerden()
{
    var spiel = Szenario([Plus4(), Zahl()], [Plus2("gruen")], [Zahl(), Zahl()]);
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
    Erfolgreich(spiel.Legen(spiel.Spieler[1], 0, null, Jetzt()));
    Pruefe(spiel.Spieler[1].Platz == 1 && spiel.Spieler[2].Hand.Count == 8,
        "Beim Fertigwerden gingen gestapelte Strafkarten verloren.");
    Pruefe(spiel.Aktueller == spiel.Spieler[0] && spiel.Spieler.All(s => s.ZuZiehen == 0),
        "Falscher Zug nach dem Fertigwerden mit Strafe.");
}

static void NeueRunde()
{
    var spiel = Szenario([Plus4(), Zahl()], [Plus2(), Zahl()], [Zahl(), Zahl()]);
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
    Pruefe(spiel.Spieler[1].ZuZiehen == 4, "Vorbedingung: offene Strafe fehlt.");
    spiel.ZurueckZurLobby();
    Erfolgreich(spiel.Starten(Jetzt()));
    Pruefe(spiel.Spieler.All(s => s.ZuZiehen == 0 && s.Platz == 0 &&
        s.GezogenIndex is null && s.Hand.Count == 7), "Rundenzustand nicht zurueckgesetzt.");
    Pruefe(KartenAnzahl(spiel) == 108 && spiel.Aktueller == spiel.Spieler[0], "Neustart falsch.");
}

static void Spielrichtung()
{
    var spiel = Szenario([new Karte("aktion", "rot", "richtung"), Zahl()],
        [Zahl(), Zahl()], [Plus2(), Zahl()]);
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, null, Jetzt()));
    Pruefe(spiel.Aktueller == spiel.Spieler[2], "Richtungswechsel fehlgeschlagen.");
    Erfolgreich(spiel.Legen(spiel.Spieler[2], 0, null, Jetzt()));
    Pruefe(spiel.Spieler[1].Hand.Count == 4 && spiel.Aktueller == spiel.Spieler[0],
        "Strafe folgt nicht der Spielrichtung.");
}

static void Nachmischen()
{
    var spiel = Szenario([Plus4(), Zahl()], [Zahl(), Zahl()], [Zahl(), Zahl()]);
    spiel.Nachziehstapel.Clear();
    spiel.Ablage.InsertRange(0, Enumerable.Range(0, 5).Select(_ => Zahl()));
    var anzahl = KartenAnzahl(spiel);
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
    Pruefe(spiel.Spieler[1].Hand.Count == 6 && spiel.Top?.Wert == "plus4", "Nachmischen fehlgeschlagen.");
    Pruefe(KartenAnzahl(spiel) == anzahl, "Nachmischen hat Karten verloren.");
}

static void LeererStapel()
{
    var spiel = Szenario([Plus4(), Zahl()], [Zahl(), Zahl()], [Zahl(), Zahl()]);
    spiel.Nachziehstapel.Clear();
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 0, "rot", Jetzt()));
    Pruefe(spiel.Spieler[1].Hand.Count == 3 && spiel.Spieler[1].ZuZiehen == 0,
        "Leerer Stapel wurde nicht abgeschlossen.");
    Pruefe(spiel.Aktueller == spiel.Spieler[2], "Leerer Stapel haengt den Zug auf.");
}

static void SofortLegen()
{
    var spiel = Szenario([Zahl(), Zahl()], [Zahl(), Zahl()]);
    spiel.Nachziehstapel.Add(Zahl("rot", "8"));
    Erfolgreich(spiel.Ziehen(spiel.Spieler[0], Jetzt()));
    Pruefe(spiel.Aktueller == spiel.Spieler[0] && spiel.Spieler[0].GezogenIndex == 2,
        "Gezogene Karte kann nicht sofort gelegt werden.");
    Pruefe(spiel.Legen(spiel.Spieler[0], 0, null, Jetzt()) is not null,
        "Nach dem Ziehen darf nur die gezogene Karte gelegt werden.");
    Erfolgreich(spiel.Legen(spiel.Spieler[0], 2, null, Jetzt()));
    Pruefe(spiel.Aktueller == spiel.Spieler[1] && spiel.Spieler[0].Hand.Count == 2, "Sofortiges Legen falsch.");
}

static void Passen()
{
    var spiel = Szenario([Zahl(), Zahl()], [Zahl(), Zahl()]);
    spiel.Nachziehstapel.Add(Zahl("rot", "8"));
    Erfolgreich(spiel.Ziehen(spiel.Spieler[0], Jetzt()));
    Erfolgreich(spiel.Ziehen(spiel.Spieler[0], Jetzt()));
    Pruefe(spiel.Aktueller == spiel.Spieler[1] && spiel.Spieler[0].Hand.Count == 3,
        "Passen hat eine weitere Karte gezogen.");
}

static int KartenAnzahl(UnoSpiel spiel) =>
    spiel.Spieler.Sum(s => s.Hand.Count) + spiel.Ablage.Count + spiel.Nachziehstapel.Count;

static void GanzePartien()
{
    for (var partie = 0; partie < 300; partie++)
    {
        var spiel = new UnoSpiel();
        var anzahl = new[] { 2, 3, 4, 10 }[partie % 4];
        for (var i = 0; i < anzahl; i++)
            spiel.Spieler.Add(new UnoSpieler
            {
                Id = $"bot{i}", Name = $"Bot {i}", IstBot = true, Stufe = (BotStufe)(i % 3)
            });
        Erfolgreich(spiel.Starten(Jetzt()));
        for (var zug = 0; zug < 10000 && spiel.Phase == UnoPhase.Spiel; zug++)
        {
            var aktuell = spiel.Aktueller!;
            spiel.AutomatischerZug(aktuell, aktuell.Stufe, Jetzt().AddSeconds(zug));
            Pruefe(KartenAnzahl(spiel) == 108, $"Kartenverlust in Partie {partie}, Zug {zug}.");
            Pruefe(spiel.Spieler.All(s => s.ZuZiehen == 0 ||
                (s == spiel.Aktueller && s.Hand.Any(k => k.IstZiehKarte))),
                "Unbehandelte Ziehstrafe ohne Konter.");
        }
        Pruefe(spiel.Phase == UnoPhase.Ende, $"Partie {partie} endet nicht.");
        Pruefe(spiel.Spieler.Select(s => s.Platz).Order().SequenceEqual(Enumerable.Range(1, anzahl)),
            "Platzierungen sind nicht eindeutig.");
    }
}
