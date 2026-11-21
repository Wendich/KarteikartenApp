namespace Karteikarten_WebApp.Spiele;

/// <summary>Kurzanleitung eines Spiels (in eigenen Worten zusammengefasst) mit Quellenangabe.</summary>
public sealed record SpielAnleitung(string[] Punkte, string QuelleName, string QuelleUrl);

/// <summary>Ein Eintrag der Webspiele-Übersicht. Ein neues Spiel braucht hier nur einen weiteren Eintrag samt Anleitung.</summary>
public sealed record SpielInfo(
    string Schluessel,
    string Titel,
    string Seite,
    string Beschreibung,
    string[] Merkmale,
    SpielAnleitung Anleitung);

public static class SpielKatalog
{
    public static readonly IReadOnlyList<SpielInfo> Alle = new[]
    {
        new SpielInfo(
            "openttd", "🚂 OpenTTD", "/Spiele/OpenTtd/Index",
            "Baue ein Transportunternehmen mit Zügen, Bussen, Schiffen und Flugzeugen. Alleine oder mit Freunden in einer gemeinsamen Welt – mit lokalen Spielständen und Datei-Import und -Export.",
            new[] { "Einzel- und Mehrspieler", "Spielstand-Export", "Ohne Anmeldung" },
            new SpielAnleitung(new[]
            {
                "Erstelle eine neue Welt. Für den Einstieg genügt eine kleine Karte, etwa 256 × 256 Felder.",
                "Verbinde Städte oder Betriebe mit zwei Haltestellen. Baue einen passenden Verkehrsweg und ein Depot.",
                "Kaufe im Depot ein Fahrzeug und gib ihm beide Haltestellen als Fahrplan. Starte es, um mit Transporten Geld zu verdienen.",
                "Speichere über das Diskettenmenü im Spiel. Danach kannst du den Spielstand unter dem Spielfeld als .sav-Datei exportieren. Importierte Dateien öffnest du über „Spiel laden“.",
                "Mit Freunden: Mehrspieler wählen, Namen eingeben, Raum erstellen und den Einladungslink teilen. Im Spiel ein Unternehmen wählen oder gründen. Räume verschwinden nach 10 Minuten ohne Verbindung oder beim Serverneustart; vorher speichern und exportieren.",
            }, "OpenTTD-Wiki: Tutorial", "https://wiki.openttd.org/de/Manual/Tutorial/")),

        new SpielInfo(
            "schnapsen", "♠️ Schnapsen (66)", "/Spiele/Schnapsen/Index",
            "Das klassische Kartenspiel für zwei mit 20 Karten: Heirat ansagen, den Atout-Unter tauschen, den Talon zudrehen und als Erster 66 Augen sammeln. Gegen den Computer oder mit einem Freund.",
            new[] { "2 Spieler", "Bots in 3 Stufen", "Ohne Anmeldung" },
            new SpielAnleitung(new[]
            {
                "Ziel: Als Erste oder Erster 66 Augen sammeln und das ansagen. Werte: Ass 11, Zehn 10, König 4, Ober 3, Unter 2 (20 Karten).",
                "Jeder bekommt 5 Karten, eine weitere wird als Atout aufgedeckt. Atout sticht alles. Solange der Talon offen ist, darfst du jede Karte spielen; nach jedem Stich ziehen beide nach (der Sieger zuerst).",
                "Heirat: König und Ober einer Farbe vor dem Ausspielen ansagen, dann eine der beiden ausspielen: 20 Augen, im Atout 40. Den Atout-Unter darfst du gegen die offene Atout-Karte tauschen.",
                "Zudrehen: Danach wird nicht mehr gezogen, und es gilt Farb-, Stich- und Atoutzwang. Wer zudreht, muss selbst 66 erreichen.",
                "66 ansagen (als Ausspieler): stimmt es, gibt es 2 Spielpunkte (3, wenn der Gegner keinen Stich hat), sonst gewinnt der Gegner. Wer zuerst 7 Spielpunkte hat, gewinnt die Partie.",
            }, "Pagat.com: Schnapsen", "https://www.pagat.com/marriage/schnaps.html")),

        new SpielInfo(
            "uno", "🎴 Farbspiel", "/Spiele/Uno/Index",
            "Das Kartenspiel in der Art von UNO: Farben und Werte bedienen, Aktionskarten (+2, Aussetzen, Richtungswechsel, Farbwahl) einsetzen und als Erste oder Erster alle Karten loswerden. Mit Freunden oder gegen Bots.",
            new[] { "2–10 Spieler", "Bots in 3 Stufen", "Ohne Anmeldung" },
            new SpielAnleitung(new[]
            {
                "Ziel: Als Erste oder Erster alle Karten loswerden. Jeder startet mit 7 Karten.",
                "Lege eine Karte mit gleicher Farbe oder gleichem Wert wie die oberste Karte. Farbwahl-Karten passen immer, du wünschst dir die nächste Farbe.",
                "Kannst oder willst du nicht legen, ziehst du eine Karte. Passt sie, darfst du sie sofort legen, sonst passt du.",
                "Aktionskarten: +2 (der Nächste zieht 2), Aussetzen, Richtungswechsel (zu zweit wie Aussetzen), Farbwahl +4. Auf +2 und +4 darfst du jede +2 oder +4 legen, die Strafe wächst dann. Ohne Konterkarte ziehst du automatisch alles und setzt aus; mit Konterkarte kannst du stattdessen per „Ziehen“ die Strafe annehmen.",
                "Hast du nur noch eine Karte, musst du innerhalb von 5 Sekunden „UNO!“ drücken, sonst gibt es 2 Strafkarten. Wer fertig ist, wird ausgegraut; die Partie läuft bis zur letzten Person weiter.",
            }, "Wikipedia: Uno (Kartenspiel)", "https://de.wikipedia.org/wiki/Uno_(Kartenspiel)")),

        new SpielInfo(
            "schafkopf", "🃏 Schafkopf", "/Spiele/Schafkopf/Index",
            "Das bayerische Kartenspiel für vier Personen: Sauspiel, Solo, Wenz, Geier, Bettel, Hochzeit und Ramsch, mit Klopfen, Contra/Re und Chat.",
            new[] { "4 Spieler", "Echtzeit", "Computer-Mitspieler in 4 Stärken" },
            new SpielAnleitung(new[]
            {
                "Vier Personen, 32 Karten (7 bis Ass), jeder bekommt 8. Augen: Ass 11, Zehn 10, König 4, Ober 3, Unter 2, der Rest 0. Zusammen 120 Augen.",
                "Trümpfe sind alle Ober (Eichel, Gras, Herz, Schellen), dann alle Unter, dann die Herzkarten. Im Solo bestimmt der Spieler die Trumpffarbe, beim Wenz sind nur die Unter Trumpf.",
                "Reihum wird gefragt, wer spielen möchte. Beim Sauspiel ruft man eine Sau (Ass) einer Farbe; wer sie hat, ist heimlicher Partner gegen die anderen zwei. Spielt niemand, wird Ramsch gespielt.",
                "Es herrscht Farb- und Trumpfzwang: Was ausgespielt wurde, musst du bedienen, sonst darfst du abwerfen oder stechen. Den Stich gewinnt der höchste Trumpf oder die höchste Karte der ausgespielten Farbe.",
                "Die Spielpartei braucht 61 von 120 Augen. Mit Klopfen (nach den ersten vier Karten) und Contra/Re lässt sich der Einsatz erhöhen.",
            }, "Pagat.com: Bavarian Schafkopf", "https://www.pagat.com/schafkopf/bavarian.html")),

        new SpielInfo(
            "blockerino", "🧱 Blockerino", "/Spiele/Blockerino/Index",
            "Einzelspieler-Blockpuzzle: Platziere Formen auf dem Raster und räume vollständige Reihen und Spalten ab.",
            new[] { "Einzelspieler", "Im Browser", "MIT-Lizenz" },
            new SpielAnleitung(new[]
            {
                "Wähle einen der angebotenen Blöcke und platziere ihn auf einem freien Bereich des Spielfelds.",
                "Vervollständige eine waagerechte Reihe oder senkrechte Spalte, um die belegten Felder abzuräumen.",
                "Plane mehrere Züge voraus: Die Partie endet, sobald keiner der übrigen Blöcke mehr auf das Feld passt.",
                "Sammle möglichst viele Punkte und starte anschließend eine neue Runde.",
            }, "Blockerino auf GitHub (MIT)", "https://github.com/tokaa1/blockerino")),

        new SpielInfo(
            "scribble", "🎨 Scribble.rs", "/Spiele/Scribble/Index",
            "Zeichne Begriffe und lass Freunde raten. Erstelle einen Raum und teile den Einladungslink für eine gemeinsame Runde.",
            new[] { "2–24 Spieler", "Echtzeit-Mehrspieler", "Mehrsprachig" },
            new SpielAnleitung(new[]
            {
                "Erstelle einen Raum und wähle Sprache sowie Runden- und Zeitoptionen.",
                "Teile den Einladungslink mit den anderen Mitspielenden; sie öffnen ihn im Browser und geben einen Namen ein.",
                "Wer an der Reihe ist, zeichnet den angezeigten Begriff. Die anderen raten über den Chat.",
                "Je früher ein Begriff erraten wird, desto mehr Punkte gibt es. Danach zeichnet die nächste Person.",
            }, "Scribble.rs: Projekt und Spiel", "https://github.com/scribble-rs/scribble.rs")),

        new SpielInfo(
            "brettspiele", "🎲 Brettspiele (8)", "/Spiele/Brettspiele/Index",
            "Acht rundenbasierte Klassiker für mehrere Personen: Grundstückshandel, Eroberung, Lebensweg, Schiffe versenken, Würfelpoker, Dame, Vier gewinnt und Tic-Tac-Toe. Mit Chat, Zuschauen und Spielstand-Speicherung.",
            new[] { "1–8 Spieler", "Echtzeit-Mehrspieler", "Eigenes Spielkonto" },
            new SpielAnleitung(new[]
            {
                "Registriere dich mit Benutzername und Passwort. Das Spielkonto gilt nur für die Brettspiele.",
                "Wähle ein Spiel, stelle die Regeln ein und erstelle eine Partie.",
                "Die anderen melden sich ebenfalls an und treten der Partie aus der Liste bei. Wer möchte, kann auch nur zuschauen.",
                "Der Ersteller startet die Partie, sobald genug Leute da sind. Unterbrochene Partien lassen sich speichern und später fortsetzen.",
                "Zu jedem Spiel gibt es im Spiel eine eigene Hilfe mit den genauen Regeln.",
            }, "LAN Games auf GitHub (MIT)", "https://github.com/kbennett2000/lan-games")),
    };
}
