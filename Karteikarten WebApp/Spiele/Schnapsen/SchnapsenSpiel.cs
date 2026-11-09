namespace Karteikarten_WebApp.Spiele.Schnapsen;

public enum SchnapsenPhase { Lobby, Hand, HandEnde, PartieEnde }

public enum SchnapsenStufe { Leicht, Mittel, Schwer }

public sealed class SchnapsenSpieler
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public string Token { get; init; } = Guid.NewGuid().ToString("N");
    public bool IstBot { get; init; }
    public SchnapsenStufe Stufe { get; init; }
    public List<Karte> Hand { get; } = new();

    /// <summary>Augen aus gewonnenen Stichen.</summary>
    public int StichAugen { get; set; }
    public int Stiche { get; set; }

    /// <summary>Angesagte Heirat, die erst mit dem ersten eigenen Stich zählt.</summary>
    public int HeiratVorgemerkt { get; set; }
    public int HeiratGewertet { get; set; }

    /// <summary>Spielpunkte der laufenden Partie (Ziel: 7).</summary>
    public int Spielpunkte { get; set; }

    public int Augen => StichAugen + HeiratGewertet;

    public string? Verbindung { get; set; }
    public DateTime? GetrenntSeit { get; set; }
    public DateTime? BotAktionAm { get; set; }
    public int Zeitueberschreitungen { get; set; }
}

public sealed record HandErgebnis(int Gewinner, int Punkte, string Text);

/// <summary>
/// Regeln einer Partie Schnapsen (66) für zwei Personen nach OMerkel/schnapsen (doc/regeln.md): 20 Karten, Atout, Heirat (20/40),
/// Tausch des Atout-Unters, Zudrehen, 66-Ansage, Spielpunkte bis 7. Reine Logik ohne Netzwerk; Zeitpunkte kommen von außen.
/// </summary>
public sealed class SchnapsenSpiel
{
    public const int ZielPunkte = 7;
    public static readonly TimeSpan ZugZeit = TimeSpan.FromSeconds(90);

    private readonly Random _zufall;

    public SchnapsenSpiel(Random? zufall = null) => _zufall = zufall ?? Random.Shared;

    public Random Zufall => _zufall;

    public List<SchnapsenSpieler> Spieler { get; } = new();
    public SchnapsenPhase Phase { get; private set; } = SchnapsenPhase.Lobby;
    public int Geber { get; private set; } = -1;
    public int AmZug { get; private set; }

    /// <summary>Wer den nächsten Stich eröffnet (nach dem Stich der Gewinner).</summary>
    public int Ausspieler { get; private set; }

    /// <summary>Verdeckter Talon; Index 0 ist die offene Atout-Karte, gezogen wird vom Ende.</summary>
    public List<Karte> Talon { get; private set; } = new();
    public Farbe Atout { get; private set; }
    public Karte? Erste { get; private set; }
    public Karte? Zweite { get; private set; }
    public bool Zugedreht { get; private set; }
    public int? ZugedrehtVon { get; private set; }

    /// <summary>Nach einer Heirat-Ansage muss König oder Ober dieser Farbe ausgespielt werden.</summary>
    public Farbe? HeiratFarbe { get; private set; }

    /// <summary>Alle bisher ausgespielten Karten (öffentlich bekannt).</summary>
    public List<Karte> Gespielt { get; } = new();

    /// <summary>Angesagte Heiraten (öffentlich): Spieler und Farbe.</summary>
    public List<(int Spieler, Farbe Farbe)> Heiraten { get; } = new();

    public HandErgebnis? Ergebnis { get; private set; }
    public SchnapsenSpieler? PartieSieger { get; private set; }
    public DateTime ZugEndeAm { get; private set; }
    public List<string> Log { get; } = new();

    public SchnapsenSpieler? Aktueller => Phase == SchnapsenPhase.Hand && Spieler.Count == 2 ? Spieler[AmZug] : null;
    public SchnapsenSpieler Gegner(SchnapsenSpieler s) => Spieler[1 - Spieler.IndexOf(s)];
    public bool Streng => Zugedreht || Talon.Count == 0;
    public int TalonVersteckt => Talon.Count > 0 ? Talon.Count - 1 : 0;
    public Karte? OffeneAtout => Talon.Count > 0 ? Talon[0] : null;
    public bool Ausspielen => Phase == SchnapsenPhase.Hand && Erste is null;

    private void Protokoll(string text)
    {
        Log.Add(text);
        if (Log.Count > 14)
            Log.RemoveAt(0);
    }

    // ---------- Beginn ----------

    public string? Starten(DateTime jetzt)
    {
        if (Spieler.Count != 2)
            return "Zum Spielen braucht es zwei Personen (eine kann ein Bot sein).";
        if (Phase == SchnapsenPhase.Hand)
            return "Die Hand läuft bereits.";

        if (Phase == SchnapsenPhase.PartieEnde || Phase == SchnapsenPhase.Lobby)
        {
            foreach (var s in Spieler)
                s.Spielpunkte = 0;
            PartieSieger = null;
            Geber = _zufall.Next(2);
        }
        else
        {
            Geber = 1 - Geber;
        }

        var deck = SchnapsenStapel.NeuGemischt(_zufall);
        foreach (var s in Spieler)
        {
            s.Hand.Clear();
            s.StichAugen = 0;
            s.Stiche = 0;
            s.HeiratVorgemerkt = 0;
            s.HeiratGewertet = 0;
            s.Zeitueberschreitungen = 0;
        }
        for (var i = 0; i < 5; i++)
        {
            Spieler[1 - Geber].Hand.Add(deck[i * 2]);
            Spieler[Geber].Hand.Add(deck[i * 2 + 1]);
        }
        Talon = deck.Skip(10).ToList();
        Atout = Talon[0].Farbe;
        Erste = null;
        Zweite = null;
        Zugedreht = false;
        ZugedrehtVon = null;
        HeiratFarbe = null;
        Gespielt.Clear();
        Heiraten.Clear();
        Ergebnis = null;
        Log.Clear();
        Phase = SchnapsenPhase.Hand;
        Ausspieler = 1 - Geber;
        AmZug = Ausspieler;
        ZugBeginnen(jetzt);
        Protokoll($"Neue Hand. Atout ist {Karte.FarbName(Atout)} ({Talon[0].Text}). {Spieler[Ausspieler].Name} spielt aus.");
        return null;
    }

    private void ZugBeginnen(DateTime jetzt)
    {
        var am = Spieler[AmZug];
        if (am.IstBot)
            am.BotAktionAm = jetzt.AddMilliseconds(900 + _zufall.Next(900));
        else
            ZugEndeAm = jetzt + ZugZeit;
    }

    // ---------- Regeln ----------

    public static bool Schlaegt(Karte folge, Karte erste, Farbe atout) =>
        (folge.Farbe == erste.Farbe && folge.Rang > erste.Rang) || (folge.Farbe == atout && erste.Farbe != atout);

    public int HeiratPunkte(Farbe farbe) => farbe == Atout ? 40 : 20;

    public List<int> LegaleIndizes(SchnapsenSpieler s)
    {
        var ergebnis = new List<int>();
        if (Aktueller != s)
            return ergebnis;
        var hand = s.Hand;
        if (Erste is null)
        {
            for (var i = 0; i < hand.Count; i++)
            {
                if (HeiratFarbe is { } hf && !(hand[i].Farbe == hf && hand[i].Rang is Rang.Koenig or Rang.Ober))
                    continue;
                ergebnis.Add(i);
            }
            return ergebnis;
        }

        var alle = Enumerable.Range(0, hand.Count).ToList();
        if (!Streng)
            return alle;
        var erste = Erste.Value;
        var gleich = alle.Where(i => hand[i].Farbe == erste.Farbe).ToList();
        if (gleich.Count > 0)
        {
            var stechend = gleich.Where(i => Schlaegt(hand[i], erste, Atout)).ToList();
            return stechend.Count > 0 ? stechend : gleich;
        }
        var atouts = alle.Where(i => hand[i].Farbe == Atout).ToList();
        return atouts.Count > 0 ? atouts : alle;
    }

    public List<Farbe> HeiratMoeglich(SchnapsenSpieler s)
    {
        var ergebnis = new List<Farbe>();
        if (Aktueller != s || Erste is not null || HeiratFarbe is not null)
            return ergebnis;
        foreach (var farbe in SchnapsenStapel.Farben)
        {
            if (s.Hand.Contains(new Karte(farbe, Rang.Koenig)) && s.Hand.Contains(new Karte(farbe, Rang.Ober)))
                ergebnis.Add(farbe);
        }
        return ergebnis;
    }

    public bool KannTauschen(SchnapsenSpieler s) =>
        Aktueller == s && Erste is null && !Zugedreht && Talon.Count >= 3 && s.Hand.Contains(new Karte(Atout, Rang.Unter));

    public bool KannZudrehen(SchnapsenSpieler s) =>
        Aktueller == s && Erste is null && !Zugedreht && Talon.Count >= 2;

    public bool Kann66(SchnapsenSpieler s) => Aktueller == s && Erste is null;

    // ---------- Aktionen ----------

    private string? Pruefe(SchnapsenSpieler s, bool nurAusspieler)
    {
        if (Phase != SchnapsenPhase.Hand)
            return "Die Hand läuft gerade nicht.";
        if (Aktueller != s)
            return "Du bist gerade nicht dran.";
        if (nurAusspieler && Erste is not null)
            return "Das geht nur vor dem Ausspielen.";
        return null;
    }

    public string? Tauschen(SchnapsenSpieler s, DateTime jetzt)
    {
        if (Pruefe(s, true) is { } f)
            return f;
        if (!KannTauschen(s))
            return Zugedreht ? "Nach dem Zudrehen ist kein Tausch mehr möglich."
                : Talon.Count < 3 ? "Es sind zu wenige Karten im Talon für einen Tausch."
                : "Du hast den Atout-Unter nicht.";
        var unter = new Karte(Atout, Rang.Unter);
        var offene = Talon[0];
        Talon[0] = unter;
        s.Hand.Remove(unter);
        s.Hand.Add(offene);
        Protokoll($"{s.Name} tauscht den {unter.Text} gegen {offene.Text}.");
        return null;
    }

    public string? Zudrehen(SchnapsenSpieler s, DateTime jetzt)
    {
        if (Pruefe(s, true) is { } f)
            return f;
        if (!KannZudrehen(s))
            return Zugedreht ? "Der Talon ist schon zugedreht." : "Der Talon kann nicht mehr zugedreht werden.";
        Zugedreht = true;
        ZugedrehtVon = Spieler.IndexOf(s);
        Protokoll($"{s.Name} dreht den Talon zu. Ab jetzt gilt Farb-, Stich- und Atoutzwang.");
        return null;
    }

    public string? HeiratAnsagen(SchnapsenSpieler s, Farbe farbe, DateTime jetzt)
    {
        if (Pruefe(s, true) is { } f)
            return f;
        if (HeiratFarbe is not null)
            return "Du hast in diesem Stich schon eine Heirat angesagt.";
        if (!HeiratMoeglich(s).Contains(farbe))
            return "Dafür brauchst du König und Ober derselben Farbe.";
        var punkte = HeiratPunkte(farbe);
        if (s.Stiche > 0)
            s.HeiratGewertet += punkte;
        else
            s.HeiratVorgemerkt += punkte;
        HeiratFarbe = farbe;
        Heiraten.Add((Spieler.IndexOf(s), farbe));
        Protokoll($"{s.Name} sagt Heirat in {Karte.FarbName(farbe)} an ({punkte}).");
        return null;
    }

    public string? Sagen66(SchnapsenSpieler s, DateTime jetzt)
    {
        if (Pruefe(s, true) is { } f)
            return f;
        var gegner = Gegner(s);
        var idx = Spieler.IndexOf(s);
        if (s.Augen >= 66)
        {
            var punkte = gegner.Stiche == 0 ? 3 : 2;
            Protokoll($"{s.Name} sagt 66 an und hat {s.Augen} Augen.");
            Beenden(idx, punkte, $"{s.Name} gewinnt die Hand mit {s.Augen} Augen.", jetzt);
        }
        else
        {
            var punkte = s.Stiche == 0 ? 3 : 2;
            Protokoll($"{s.Name} sagt 66 an, hat aber nur {s.Augen} Augen.");
            Beenden(1 - idx, punkte, $"{s.Name} hat falsch 66 angesagt (nur {s.Augen} Augen). {gegner.Name} gewinnt die Hand.", jetzt);
        }
        return null;
    }

    public string? Spielen(SchnapsenSpieler s, int index, DateTime jetzt)
    {
        if (Pruefe(s, false) is { } f)
            return f;
        if (index < 0 || index >= s.Hand.Count)
            return "Diese Karte gibt es nicht.";
        if (!LegaleIndizes(s).Contains(index))
        {
            if (Erste is null && HeiratFarbe is { } hf)
                return $"Nach der Heirat musst du König oder Ober in {Karte.FarbName(hf)} ausspielen.";
            return "Du musst Farbe bedienen und stechen, sonst Atout spielen.";
        }

        var karte = s.Hand[index];
        s.Hand.RemoveAt(index);
        Gespielt.Add(karte);
        s.Zeitueberschreitungen = 0;

        if (Erste is null)
        {
            Erste = karte;
            HeiratFarbe = null;
            Protokoll($"{s.Name} spielt {karte.Text} aus.");
            AmZug = 1 - AmZug;
            ZugBeginnen(jetzt);
            return null;
        }

        Zweite = karte;
        Protokoll($"{s.Name} spielt {karte.Text}.");
        StichAuswerten(jetzt);
        return null;
    }

    private void StichAuswerten(DateTime jetzt)
    {
        var erste = Erste!.Value;
        var zweite = Zweite!.Value;
        var folgender = AmZug;
        var gewinnerIndex = Schlaegt(zweite, erste, Atout) ? folgender : 1 - folgender;
        var gewinner = Spieler[gewinnerIndex];
        var augen = erste.Augen + zweite.Augen;
        gewinner.StichAugen += augen;
        gewinner.Stiche++;
        if (gewinner.HeiratVorgemerkt > 0)
        {
            gewinner.HeiratGewertet += gewinner.HeiratVorgemerkt;
            Protokoll($"{gewinner.Name} bekommt die Heirat-Augen ({gewinner.HeiratVorgemerkt}) gutgeschrieben.");
            gewinner.HeiratVorgemerkt = 0;
        }
        Protokoll($"{gewinner.Name} gewinnt den Stich ({augen} Augen).");
        Erste = null;
        Zweite = null;

        // Nachziehen: Sieger zuerst; die letzten zwei Karten sind die letzte verdeckte Karte und die offene Atout-Karte.
        if (!Zugedreht && Talon.Count > 0)
        {
            gewinner.Hand.Add(Talon[^1]);
            Talon.RemoveAt(Talon.Count - 1);
            var verlierer = Spieler[1 - gewinnerIndex];
            verlierer.Hand.Add(Talon[^1]);
            Talon.RemoveAt(Talon.Count - 1);
        }

        Ausspieler = gewinnerIndex;
        AmZug = gewinnerIndex;

        if (Spieler[0].Hand.Count == 0 && Spieler[1].Hand.Count == 0)
        {
            HandEndeAuswerten(gewinnerIndex, jetzt);
            return;
        }
        ZugBeginnen(jetzt);
    }

    /// <summary>Alle Karten sind gespielt: ohne Ansage entscheidet der letzte Stich; wer dann 66 hat, gewinnt wie nach einer Ansage.</summary>
    private void HandEndeAuswerten(int letzterSieger, DateTime jetzt)
    {
        var sieger = Spieler[letzterSieger];
        var verlierer = Spieler[1 - letzterSieger];
        if (sieger.Augen >= 66)
        {
            Beenden(letzterSieger, verlierer.Stiche == 0 ? 3 : 2, $"{sieger.Name} gewinnt die Hand mit {sieger.Augen} Augen.", jetzt);
        }
        else if (ZugedrehtVon is { } schliesser)
        {
            var s = Spieler[schliesser];
            Beenden(1 - schliesser, s.Stiche == 0 ? 3 : 2,
                $"{s.Name} hat zugedreht, aber keine 66 erreicht ({s.Augen} Augen). {Spieler[1 - schliesser].Name} gewinnt die Hand.", jetzt);
        }
        else
        {
            Beenden(letzterSieger, 1, $"Niemand hat 66 angesagt: {sieger.Name} gewinnt mit dem letzten Stich.", jetzt);
        }
    }

    private void Beenden(int gewinner, int punkte, string text, DateTime jetzt)
    {
        Ergebnis = new HandErgebnis(gewinner, punkte, text);
        Spieler[gewinner].Spielpunkte += punkte;
        Protokoll(text + $" (+{punkte} Spielpunkt{(punkte == 1 ? "" : "e")})");
        Erste = null;
        Zweite = null;
        if (Spieler[gewinner].Spielpunkte >= ZielPunkte)
        {
            PartieSieger = Spieler[gewinner];
            Phase = SchnapsenPhase.PartieEnde;
            Protokoll($"{PartieSieger.Name} gewinnt die Partie!");
        }
        else
        {
            Phase = SchnapsenPhase.HandEnde;
        }
    }

    /// <summary>Entfernt einen Spieler (verlassen oder Zeitüberschreitung); die laufende Partie endet.</summary>
    public void Entfernen(SchnapsenSpieler s)
    {
        Spieler.Remove(s);
        if (Phase is SchnapsenPhase.Hand or SchnapsenPhase.HandEnde)
        {
            Protokoll($"{s.Name} hat das Spiel verlassen.");
            Phase = SchnapsenPhase.Lobby;
            Ergebnis = null;
            Erste = null;
            Zweite = null;
            foreach (var x in Spieler)
            {
                x.Hand.Clear();
                x.Spielpunkte = 0;
            }
        }
        else if (Phase == SchnapsenPhase.PartieEnde)
        {
            Phase = SchnapsenPhase.Lobby;
            foreach (var x in Spieler)
                x.Spielpunkte = 0;
        }
    }

    // ---------- Bots und Sicht ----------

    public BotSicht SichtFuer(SchnapsenSpieler s)
    {
        var gegner = Gegner(s);
        var ich = Spieler.IndexOf(s);
        var bekannte = new List<Karte>();
        foreach (var (spieler, farbe) in Heiraten)
        {
            if (spieler != 1 - ich)
                continue;
            foreach (var rang in new[] { Rang.Koenig, Rang.Ober })
            {
                var k = new Karte(farbe, rang);
                if (!Gespielt.Contains(k) && !s.Hand.Contains(k))
                    bekannte.Add(k);
            }
        }
        // Ein getauschter Atout-Unter liegt offen unter dem Talon; er ist also nicht in der Gegnerhand.
        return new BotSicht(
            s.Hand.ToList(), Atout, OffeneAtout, TalonVersteckt, Zugedreht,
            ZugedrehtVon == ich ? 1 : ZugedrehtVon is null ? 0 : 2,
            Streng, Erste,
            s.Augen, gegner.Augen, s.Stiche, gegner.Stiche, s.HeiratVorgemerkt, gegner.HeiratVorgemerkt,
            gegner.Hand.Count, Gespielt.ToList(), bekannte,
            LegaleIndizes(s), KannTauschen(s), KannZudrehen(s), HeiratMoeglich(s), HeiratFarbe, Kann66(s),
            _zufall);
    }

    /// <summary>Führt den nächsten Schritt eines Bots aus (Tausch, Zudrehen, Heirat, 66 oder eine Karte).</summary>
    public void BotSchritt(SchnapsenSpieler bot, SchnapsenStufe stufe, DateTime jetzt)
    {
        if (Aktueller != bot)
            return;
        var aktion = SchnapsenBots.Waehle(stufe, SichtFuer(bot));
        string? fehler = aktion.Typ switch
        {
            BotAktionTyp.Tauschen => Tauschen(bot, jetzt),
            BotAktionTyp.Zudrehen => Zudrehen(bot, jetzt),
            BotAktionTyp.Heiraten => HeiratAnsagen(bot, aktion.Farbe!.Value, jetzt),
            BotAktionTyp.Sagen66 => Sagen66(bot, jetzt),
            _ => Spielen(bot, aktion.Index, jetzt),
        };
        if (fehler is not null && Aktueller == bot)
        {
            // Sicherheitsnetz: eine zulässige Karte spielen.
            var legal = LegaleIndizes(bot);
            if (legal.Count > 0)
                Spielen(bot, legal[0], jetzt);
        }
        if (Aktueller == bot)
            bot.BotAktionAm = jetzt.AddMilliseconds(800 + _zufall.Next(600));
    }

    /// <summary>Zeitüberschreitung eines Menschen: eine vernünftige zulässige Karte spielen.</summary>
    public void AutomatischSpielen(SchnapsenSpieler s, DateTime jetzt)
    {
        if (Aktueller != s)
            return;
        var index = SchnapsenBots.WaehleKarte(SchnapsenStufe.Mittel, SichtFuer(s));
        if (Spielen(s, index, jetzt) is not null)
        {
            var legal = LegaleIndizes(s);
            if (legal.Count > 0)
                Spielen(s, legal[0], jetzt);
        }
    }
}
