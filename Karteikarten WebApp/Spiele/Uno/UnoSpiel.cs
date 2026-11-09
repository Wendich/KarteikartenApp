namespace Karteikarten_WebApp.Spiele.Uno;

public enum UnoPhase { Lobby, Spiel, Ende }

public enum BotStufe { Leicht, Mittel, Schwer }

public sealed class UnoSpieler
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public string Token { get; init; } = Guid.NewGuid().ToString("N");
    public bool IstBot { get; init; }
    public BotStufe Stufe { get; init; }
    public List<Karte> Hand { get; } = new();
    public int ZuZiehen { get; set; }

    /// <summary>Platz im Ziel (1, 2, …); 0 = noch im Spiel. Wer fertig ist, wird beim Zugwechsel übersprungen.</summary>
    public int Platz { get; set; }

    /// <summary>Index der soeben gezogenen Karte: Sie darf sofort gelegt werden, sonst wird gepasst (null = nichts gezogen).</summary>
    public int? GezogenIndex { get; set; }

    /// <summary>SignalR-Verbindung (null bei Bots und bei getrennten Spielern).</summary>
    public string? Verbindung { get; set; }
    public DateTime? GetrenntSeit { get; set; }

    /// <summary>Bis wann „UNO“ gerufen werden muss (nur Menschen mit einer Restkarte).</summary>
    public DateTime? UnoBis { get; set; }

    public DateTime? BotAktionAm { get; set; }
    public int Zeitueberschreitungen { get; set; }
}

/// <summary>
/// Regeln und Zustand einer Partie (UNO-Art). Reine Logik ohne Netzwerk; alle Zeitpunkte kommen von außen.
/// Die Regeln folgen game.ts aus thjaed/online-uno-match (siehe HINWEIS.md).
/// </summary>
public sealed class UnoSpiel
{
    public const int MinSpieler = 2;
    public const int MaxSpieler = 10;
    public const int Startkarten = 7;
    public static readonly TimeSpan ZugZeit = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan UnoZeit = TimeSpan.FromSeconds(5);

    public List<UnoSpieler> Spieler { get; } = new();
    public List<Karte> Nachziehstapel { get; private set; } = new();
    public List<Karte> Ablage { get; } = new();
    public int AmZug { get; private set; }
    public int Richtung { get; private set; } = 1;

    /// <summary>Gewünschte Farbe nach einem Joker, sonst null.</summary>
    public string? Farbe { get; private set; }
    public UnoPhase Phase { get; private set; } = UnoPhase.Lobby;
    /// <summary>Wer als Erste oder Erster fertig wurde.</summary>
    public UnoSpieler? Gewinner { get; private set; }

    private int _vergebenePlaetze;

    public int AktiveAnzahl => Spieler.Count(s => s.Platz == 0);
    public DateTime ZugEndeAm { get; private set; }
    public List<string> Log { get; } = new();

    public UnoSpieler? Aktueller => Phase == UnoPhase.Spiel && Spieler.Count > 0 ? Spieler[AmZug] : null;
    public Karte? Top => Ablage.Count > 0 ? Ablage[^1] : null;
    public string? AktuelleFarbe => Farbe ?? Top?.Farbe;

    private void Protokoll(string text)
    {
        Log.Add(text);
        if (Log.Count > 12)
            Log.RemoveAt(0);
    }

    public bool IstSpielbar(Karte karte, UnoSpieler spieler)
    {
        var top = Top;
        if (top is null)
            return false;
        // Gegen eine Ziehstrafe zählen nur +2 und +4, und zwar in jeder Kombination (auch +2 auf +4).
        if (spieler.ZuZiehen > 0)
            return karte.IstZiehKarte;
        if (karte.IstJoker)
            return true;
        return karte.Wert == top.Wert || karte.Farbe == AktuelleFarbe;
    }

    public string? Starten(DateTime jetzt)
    {
        if (Phase == UnoPhase.Spiel)
            return "Das Spiel läuft bereits.";
        if (Spieler.Count < MinSpieler)
            return $"Zum Starten braucht es mindestens {MinSpieler} Mitspieler (Bots zählen mit).";

        Nachziehstapel = UnoStapel.NeuGemischt();
        Ablage.Clear();
        Log.Clear();
        _vergebenePlaetze = 0;
        foreach (var s in Spieler)
        {
            s.Hand.Clear();
            s.ZuZiehen = 0;
            s.Platz = 0;
            s.UnoBis = null;
            s.GezogenIndex = null;
            s.Zeitueberschreitungen = 0;
            for (var i = 0; i < Startkarten; i++)
                s.Hand.Add(Nachziehstapel.RemoveAtEnd());
        }

        // Startkarte: eine Zahlenkarte oder ein einfacher Joker; Aktionskarten kommen zurück ins Deck.
        Karte start;
        while (true)
        {
            start = Nachziehstapel.RemoveAtEnd();
            if (start.Art == "zahl" || start.Wert == "farbwahl")
                break;
            Nachziehstapel.Insert(Random.Shared.Next(Nachziehstapel.Count + 1), start);
        }
        Ablage.Add(start);
        Farbe = start.IstJoker ? UnoStapel.Farben[Random.Shared.Next(4)] : null;

        Gewinner = null;
        Richtung = 1;
        AmZug = 0;
        Phase = UnoPhase.Spiel;
        ZugBeginnen(jetzt);
        Protokoll($"Das Spiel beginnt. Die erste Karte ist {start.Text}{(start.IstJoker ? $", gewählte Farbe: {Karte.FarbName(Farbe)}" : "")}.");
        return null;
    }

    private void ZugBeginnen(DateTime jetzt)
    {
        var am = Spieler[AmZug];
        while (am.ZuZiehen > 0 && !am.Hand.Any(k => k.IstZiehKarte))
        {
            ZiehstrafeAnwenden(am);
            AmZug = AktiveWeiter(AmZug, 1);
            am = Spieler[AmZug];
        }
        if (am.IstBot)
            am.BotAktionAm = jetzt.AddMilliseconds(900 + Random.Shared.Next(1100));
        else
            ZugEndeAm = jetzt + ZugZeit;
    }

    private void Weiter(bool aussetzen, DateTime jetzt)
    {
        AmZug = AktiveWeiter(AmZug, aussetzen ? 2 : 1);
        ZugBeginnen(jetzt);
    }

    /// <summary>Geht von einem Platz aus die angegebene Anzahl noch aktiver Spieler in Spielrichtung weiter (Fertige zählen nicht).</summary>
    private int AktiveWeiter(int von, int schritte)
    {
        var n = Spieler.Count;
        var index = von;
        for (var s = 0; s < schritte; s++)
        {
            var versuche = 0;
            do
            {
                index = ((index + Richtung) % n + n) % n;
            } while (Spieler[index].Platz > 0 && ++versuche <= n);
        }
        return index;
    }

    private UnoSpieler Naechster() => Spieler[AktiveWeiter(AmZug, 1)];

    private void Fertig(UnoSpieler spieler)
    {
        spieler.Platz = ++_vergebenePlaetze;
        Gewinner ??= spieler;
        Protokoll($"{spieler.Name} ist fertig ({spieler.Platz}. Platz).");
    }

    /// <summary>Beendet die Partie, sobald nur noch eine Person Karten hat; sie bekommt den letzten Platz.</summary>
    private bool PruefeEnde()
    {
        if (AktiveAnzahl >= 2)
            return false;
        foreach (var rest in Spieler.Where(s => s.Platz == 0).ToList())
            rest.Platz = ++_vergebenePlaetze;
        Phase = UnoPhase.Ende;
        return true;
    }

    private Karte? Ziehen1()
    {
        if (Nachziehstapel.Count == 0 && Ablage.Count > 1)
        {
            var top = Ablage[^1];
            Ablage.RemoveAt(Ablage.Count - 1);
            Nachziehstapel = new List<Karte>(Ablage);
            Ablage.Clear();
            Ablage.Add(top);
            UnoStapel.Mischen(Nachziehstapel);
        }
        return Nachziehstapel.Count > 0 ? Nachziehstapel.RemoveAtEnd() : null;
    }

    public string? Legen(UnoSpieler spieler, int index, string? farbe, DateTime jetzt)
    {
        if (Phase != UnoPhase.Spiel)
            return "Das Spiel läuft gerade nicht.";
        if (Aktueller != spieler)
            return "Du bist gerade nicht dran.";
        if (index < 0 || index >= spieler.Hand.Count)
            return "Diese Karte gibt es nicht.";

        if (spieler.GezogenIndex is { } gezogen && gezogen != index)
            return "Du darfst nur die gezogene Karte legen oder passen.";

        var karte = spieler.Hand[index];
        if (!IstSpielbar(karte, spieler))
            return spieler.ZuZiehen > 0
                ? $"Du musst {spieler.ZuZiehen} Karten ziehen oder mit +2 / +4 kontern."
                : "Diese Karte passt nicht.";
        if (karte.IstJoker && (farbe is null || !UnoStapel.Farben.Contains(farbe)))
            return "Bitte wähle eine Farbe.";

        spieler.Hand.RemoveAt(index);
        Ablage.Add(karte);
        spieler.Zeitueberschreitungen = 0;
        spieler.UnoBis = null;
        spieler.GezogenIndex = null;
        Farbe = karte.IstJoker ? farbe : null;
        Protokoll(karte.IstJoker
            ? $"{spieler.Name} spielt {karte.Text} und wählt {Karte.FarbName(farbe)}."
            : $"{spieler.Name} spielt {karte.Text}.");

        var fertig = spieler.Hand.Count == 0;
        if (fertig)
        {
            Fertig(spieler);
        }
        else if (spieler.Hand.Count == 1 && !spieler.IstBot)
        {
            spieler.UnoBis = jetzt + UnoZeit;
            Protokoll($"{spieler.Name} hat nur noch eine Karte, UNO rufen!");
        }
        else if (spieler.Hand.Count == 1)
        {
            Protokoll($"{spieler.Name}: UNO!");
        }

        var aussetzen = false;
        switch (karte.Wert)
        {
            case "aussetzen":
                aussetzen = true;
                break;
            case "richtung":
                // Zu zweit wirkt der Richtungswechsel wie „Aussetzen“.
                if (AktiveAnzahl == 2)
                    aussetzen = true;
                else
                    Richtung = -Richtung;
                break;
            case "plus2":
            case "plus4":
                var ziel = Naechster();
                ziel.ZuZiehen += (karte.Wert == "plus2" ? 2 : 4) + spieler.ZuZiehen;
                spieler.ZuZiehen = 0;
                break;
        }
        // Auch die letzte abgelegte Karte löst ihre Ziehstrafe aus.
        if (AktiveAnzahl == 1 && Naechster().ZuZiehen > 0)
            ZiehstrafeAnwenden(Naechster());
        if (PruefeEnde())
            return null;
        Weiter(aussetzen, jetzt);
        return null;
    }

    private int KartenZiehen(UnoSpieler spieler, int anzahl)
    {
        var gezogen = 0;
        for (var i = 0; i < anzahl; i++)
        {
            var karte = Ziehen1();
            if (karte is null)
                break;
            spieler.Hand.Add(karte);
            gezogen++;
        }
        return gezogen;
    }

    private void ZiehstrafeAnwenden(UnoSpieler spieler)
    {
        var gezogen = KartenZiehen(spieler, spieler.ZuZiehen);
        spieler.ZuZiehen = 0;
        spieler.GezogenIndex = null;
        spieler.UnoBis = null;
        spieler.Zeitueberschreitungen = 0;
        Protokoll($"{spieler.Name} zieht {gezogen} Strafkarten und setzt aus.");
    }

    public string? Ziehen(UnoSpieler spieler, DateTime jetzt)
    {
        if (Phase != UnoPhase.Spiel)
            return "Das Spiel läuft gerade nicht.";
        if (Aktueller != spieler)
            return "Du bist gerade nicht dran.";

        if (spieler.ZuZiehen > 0)
        {
            ZiehstrafeAnwenden(spieler);
            Weiter(false, jetzt);
            return null;
        }

        if (spieler.GezogenIndex is not null)
        {
            // Zweites „Ziehen“ nach einer gezogenen, legbaren Karte bedeutet: Passen.
            spieler.GezogenIndex = null;
            Protokoll($"{spieler.Name} legt die Karte nicht und passt.");
            Weiter(false, jetzt);
            return null;
        }

        var gezogen = KartenZiehen(spieler, 1);
        spieler.UnoBis = null;
        spieler.Zeitueberschreitungen = 0;

        // Eine freiwillig gezogene Karte darf sofort gelegt werden, wenn sie passt; dann bleibt der Spieler am Zug.
        if (gezogen == 1 && IstSpielbar(spieler.Hand[^1], spieler))
        {
            spieler.GezogenIndex = spieler.Hand.Count - 1;
            Protokoll($"{spieler.Name} zieht eine Karte und kann sie legen.");
            if (spieler.IstBot)
                spieler.BotAktionAm = jetzt.AddMilliseconds(900 + Random.Shared.Next(900));
            else
                ZugEndeAm = jetzt + ZugZeit;
            return null;
        }

        Protokoll($"{spieler.Name} zieht {gezogen} Karte{(gezogen == 1 ? "" : "n")}.");
        Weiter(false, jetzt);
        return null;
    }

    public string? UnoRufen(UnoSpieler spieler)
    {
        if (Phase != UnoPhase.Spiel || spieler.UnoBis is null || spieler.Hand.Count != 1)
            return "Gerade gibt es nichts zu rufen.";
        spieler.UnoBis = null;
        Protokoll($"{spieler.Name}: UNO!");
        return null;
    }

    /// <summary>Wer „UNO“ vergessen hat, bekommt zwei Strafkarten.</summary>
    public void UnoStrafe(UnoSpieler spieler)
    {
        spieler.UnoBis = null;
        for (var i = 0; i < 2; i++)
        {
            var karte = Ziehen1();
            if (karte is not null)
                spieler.Hand.Add(karte);
        }
        Protokoll($"{spieler.Name} hat UNO vergessen und zieht 2 Strafkarten.");
    }

    /// <summary>Führt einen Zug für Bots und für Menschen, deren Zeit abgelaufen ist, aus.</summary>
    public void AutomatischerZug(UnoSpieler spieler, BotStufe stufe, DateTime jetzt)
    {
        var zug = UnoBots.Waehle(stufe, SichtFuer(spieler));
        string? fehler = zug.Ziehen ? Ziehen(spieler, jetzt) : Legen(spieler, zug.Index, zug.Farbe, jetzt);
        if (fehler is not null && Aktueller == spieler)
            Ziehen(spieler, jetzt);
    }

    public BotSicht SichtFuer(UnoSpieler spieler)
    {
        var reihum = new List<int>();
        var index = Spieler.IndexOf(spieler);
        for (var i = 1; i < Spieler.Count; i++)
        {
            var ziel = Spieler[(((index + Richtung * i) % Spieler.Count) + Spieler.Count) % Spieler.Count];
            if (ziel.Platz > 0)
                continue;
            reihum.Add(ziel.Hand.Count);
        }
        return new BotSicht(
            spieler.Hand.ToList(),
            Top!,
            AktuelleFarbe ?? "rot",
            spieler.ZuZiehen,
            reihum,
            i => (spieler.GezogenIndex is null || spieler.GezogenIndex == i) && IstSpielbar(spieler.Hand[i], spieler),
            spieler.GezogenIndex is not null);
    }

    /// <summary>Entfernt einen Spieler (verlassen, Zeitüberschreitung). Gibt true zurück, wenn die Partie dadurch endet.</summary>
    public bool Entfernen(UnoSpieler spieler, DateTime jetzt)
    {
        var index = Spieler.IndexOf(spieler);
        if (index < 0)
            return false;

        if (Phase == UnoPhase.Spiel)
        {
            // Die Karten des Spielers wandern zurück ins Deck.
            Nachziehstapel.AddRange(spieler.Hand);
            UnoStapel.Mischen(Nachziehstapel);
            spieler.Hand.Clear();
            Protokoll($"{spieler.Name} hat das Spiel verlassen.");
        }

        var warAmZug = Phase == UnoPhase.Spiel && index == AmZug;
        Spieler.RemoveAt(index);

        if (Phase != UnoPhase.Spiel)
            return false;

        if (Spieler.Count == 0)
        {
            Phase = UnoPhase.Ende;
            return true;
        }

        if (index < AmZug)
            AmZug--;
        AmZug = (AmZug % Spieler.Count + Spieler.Count) % Spieler.Count;

        if (AktiveAnzahl < 2)
        {
            if (Gewinner is null && Spieler.FirstOrDefault(s => s.Platz == 0) is { } uebrig)
            {
                Gewinner = uebrig;
                Protokoll($"{uebrig.Name} gewinnt, weil alle anderen gegangen sind.");
            }
            PruefeEnde();
            return true;
        }

        if (warAmZug)
        {
            // Der nächste noch aktive Spieler in Spielrichtung ist dran.
            var n = Spieler.Count;
            AmZug = Richtung == 1 ? index % n : ((index - 1) % n + n) % n;
            var versuche = 0;
            while (Spieler[AmZug].Platz > 0 && versuche++ <= n)
                AmZug = ((AmZug + Richtung) % n + n) % n;
            ZugBeginnen(jetzt);
        }
        else if (Spieler[AmZug].Platz > 0)
        {
            AmZug = AktiveWeiter(AmZug, 1);
            ZugBeginnen(jetzt);
        }
        return false;
    }

    public void ZurueckZurLobby()
    {
        Phase = UnoPhase.Lobby;
        Gewinner = null;
        _vergebenePlaetze = 0;
        Nachziehstapel.Clear();
        Ablage.Clear();
        Log.Clear();
        Farbe = null;
        foreach (var s in Spieler)
        {
            s.Hand.Clear();
            s.ZuZiehen = 0;
            s.Platz = 0;
            s.UnoBis = null;
            s.GezogenIndex = null;
        }
    }
}

internal static class ListErweiterungen
{
    public static T RemoveAtEnd<T>(this List<T> liste)
    {
        var letzte = liste[^1];
        liste.RemoveAt(liste.Count - 1);
        return letzte;
    }
}
