namespace Karteikarten_WebApp.Spiele.Schnapsen;

/// <summary>Was ein Bot wissen darf: die eigene Hand und öffentliche Informationen. Die Hand des Gegners kennt er nicht.</summary>
public sealed record BotSicht(
    List<Karte> Hand,
    Farbe Atout,
    Karte? OffeneAtout,
    int TalonVersteckt,
    bool Zugedreht,
    int ZugedrehtVon,                 // 0 = nicht zugedreht, 1 = ich, 2 = Gegner
    bool Streng,
    Karte? Erste,                      // ausgespielte Karte, wenn ich als Zweiter spiele
    int MeineAugen,
    int GegnerAugen,
    int MeineStiche,
    int GegnerStiche,
    int MeineVorgemerkt,
    int GegnerVorgemerkt,
    int GegnerHandAnzahl,
    List<Karte> Gespielt,
    List<Karte> BekannteGegnerKarten,
    List<int> Legal,
    bool KannTauschen,
    bool KannZudrehen,
    List<Farbe> Heiraten,
    Farbe? HeiratFarbe,
    bool Kann66,
    Random Zufall);

public enum BotAktionTyp { Spielen, Tauschen, Zudrehen, Heiraten, Sagen66 }

public readonly record struct BotAktion(BotAktionTyp Typ, int Index = -1, Farbe? Farbe = null);

/// <summary>
/// Die drei Bot-Stufen (Gewichte aus Simulationen, siehe HINWEIS.md).
/// Leicht: spielt eine zufällige zulässige Karte, sagt weder Heirat an noch tauscht oder dreht zu (nur 66 sagt er an).
/// Mittel: tauscht den Atout-Unter, sagt Heiraten an, sticht billig und wirft niedrige Karten ab.
/// Schwer: wie Mittel, hält Heiraten zusammen und rechnet bei zugedrehtem oder leerem Talon den Rest über viele mögliche Gegnerhände durch;
/// er entscheidet auch selbst, ob er zudreht.
/// </summary>
public static class SchnapsenBots
{
    /// <summary>
    /// Ab diesem erwarteten Spielpunkte-Gewinn dreht „Schwer“ den Talon zu. Weil die Durchrechnung die Gegnerkarten kennt, ist sie
    /// zu optimistisch; in Simulationen (1500 Partien gegen Mittel) war 1,7 besser als nie zudrehen (67 % gegen 65 %) und als 0,55 (60 %).
    /// </summary>
    internal static double ZudrehSchwelle = 1.7;

    public static BotAktion Waehle(SchnapsenStufe stufe, BotSicht s)
    {
        if (s.Kann66 && s.MeineAugen >= 66)
            return new BotAktion(BotAktionTyp.Sagen66);

        if (stufe == SchnapsenStufe.Leicht)
            return new BotAktion(BotAktionTyp.Spielen, s.Legal[s.Zufall.Next(s.Legal.Count)]);

        if (s.KannTauschen)
            return new BotAktion(BotAktionTyp.Tauschen);

        if (stufe == SchnapsenStufe.Schwer && s.KannZudrehen && SollZudrehen(s))
            return new BotAktion(BotAktionTyp.Zudrehen);

        if (s.Heiraten.Count > 0)
        {
            var beste = s.Heiraten.OrderByDescending(f => f == s.Atout ? 40 : 20).First();
            return new BotAktion(BotAktionTyp.Heiraten, Farbe: beste);
        }

        return new BotAktion(BotAktionTyp.Spielen, WaehleKarte(stufe, s));
    }

    public static int WaehleKarte(SchnapsenStufe stufe, BotSicht s)
    {
        if (s.Legal.Count == 0)
            return 0;
        if (s.Legal.Count == 1)
            return s.Legal[0];
        return stufe switch
        {
            SchnapsenStufe.Leicht => s.Legal[s.Zufall.Next(s.Legal.Count)],
            SchnapsenStufe.Mittel => Heuristik(s, paareHalten: false),
            _ => s.Streng ? Endspiel.BesteKarte(s) ?? Heuristik(s, paareHalten: true) : Heuristik(s, paareHalten: true),
        };
    }

    // ---------- Heuristik (Mittel und Schwer im offenen Talon) ----------

    private static int Heuristik(BotSicht s, bool paareHalten)
    {
        var hand = s.Hand;
        double Kosten(int i)
        {
            var k = hand[i];
            double c = k.Augen + (k.Farbe == s.Atout ? 40 : 0);
            // Heiraten zusammenhalten: König oder Ober mit Partnerkarte nicht leichtfertig abwerfen.
            if (paareHalten && k.Rang is Rang.Koenig or Rang.Ober
                && hand.Contains(new Karte(k.Farbe, k.Rang == Rang.Koenig ? Rang.Ober : Rang.Koenig)))
                c += 12;
            return c;
        }

        if (s.Erste is null)
        {
            if (s.HeiratFarbe is not null)
                return s.Legal.OrderBy(Kosten).First();
            if (s.Streng)
            {
                // Zugedreht oder leer: hohe Nicht-Atout-Karten zuerst, sie sind kaum zu schlagen.
                var hoch = s.Legal.Where(i => hand[i].Farbe != s.Atout).OrderByDescending(i => hand[i].Augen).FirstOrDefault(-1);
                return hoch >= 0 ? hoch : s.Legal.OrderByDescending(i => hand[i].Augen).First();
            }
            return s.Legal.OrderBy(Kosten).First();
        }

        var erste = s.Erste.Value;
        var stechend = s.Legal.Where(i => SchnapsenSpiel.Schlaegt(hand[i], erste, s.Atout)).ToList();
        if (stechend.Count > 0)
        {
            var billig = stechend.OrderBy(Kosten).First();
            // Mit Atout nur stechen, wenn der Stich etwas wert ist (oder es Pflicht ist).
            var lohnt = s.Streng || hand[billig].Farbe != s.Atout || erste.Augen >= 10 || erste.Augen + hand[billig].Augen >= 11;
            if (lohnt)
                return billig;
        }
        // Nicht stechen: niedrigste Karte abwerfen.
        var abwerfen = s.Legal.Where(i => !stechend.Contains(i) || s.Streng).ToList();
        if (abwerfen.Count == 0)
            abwerfen = s.Legal;
        return abwerfen.OrderBy(Kosten).First();
    }

    // ---------- Zudrehen (Schwer) ----------

    private static bool SollZudrehen(BotSicht s)
    {
        // Ohne ausreichend Augen oder Atout lohnt sich das Risiko nicht.
        var bonus = s.Heiraten.Sum(f => f == s.Atout ? 40 : 20);
        if (s.MeineAugen + s.MeineVorgemerkt + bonus < 22 && s.Hand.Count(k => k.Farbe == s.Atout) < 2)
            return false;
        var wert = Endspiel.ErwartungNachZudrehen(s);
        return wert is { } w && w >= ZudrehSchwelle;
    }
}

/// <summary>
/// Berechnet den Rest einer Hand bei zugedrehtem oder leerem Talon (strenge Regeln). Die Hand des Gegners ist unbekannt und wird
/// mehrfach zufällig aus den noch nicht gesehenen Karten ausgewürfelt; für jede Möglichkeit wird mit offenen Karten exakt durchgerechnet.
/// </summary>
internal sealed class Endspiel
{
    private const int Proben = 24;

    private struct St
    {
        public int H0, H1;          // Handkarten als Bitmaske (Kartenindex 0..19); Spieler 0 = der Bot selbst
        public int A0, A1;          // gewertete Augen (Stiche + gewertete Heirat)
        public int V0, V1;          // vorgemerkte Heirat
        public int S0, S1;          // Anzahl Stiche
        public int Leader;          // wer ausspielt
        public int Closer;          // -1 = nicht zugedreht
    }

    private readonly Farbe _atout;

    private Endspiel(Farbe atout) => _atout = atout;

    public static int? BesteKarte(BotSicht s) => new Endspiel(s.Atout).Beste(s);

    public static double? ErwartungNachZudrehen(BotSicht s) => new Endspiel(s.Atout).NachZudrehen(s);

    private static int Bit(Karte k) => 1 << k.Index;

    private static IEnumerable<int> Karten(int maske)
    {
        for (var i = 0; i < 20; i++)
        {
            if ((maske & (1 << i)) != 0)
                yield return i;
        }
    }

    private static int Maske(IEnumerable<Karte> karten) => karten.Aggregate(0, (m, k) => m | Bit(k));

    // ---------- Wurzel ----------

    private int? Beste(BotSicht s)
    {
        var proben = Ziehen(s);
        if (proben is null || proben.Count == 0)
            return null;

        var summe = s.Legal.ToDictionary(i => i, _ => 0.0);
        foreach (var gegnerHand in proben)
        {
            var st = Zustand(s, gegnerHand);
            foreach (var legal in s.Legal)
            {
                var karte = s.Hand[legal];
                var h = st;
                h.H0 &= ~Bit(karte);
                summe[legal] += s.Erste is null
                    ? FolgerWert(h, karte.Index, s.HeiratFarbe is not null, 0)
                    : Folgen(h, s.Erste.Value.Index, karte.Index, 0);
            }
        }
        return summe.OrderByDescending(p => p.Value).ThenBy(p => p.Key).First().Key;
    }

    private double? NachZudrehen(BotSicht s)
    {
        var proben = Ziehen(s);
        if (proben is null || proben.Count == 0)
            return null;
        double summe = 0;
        foreach (var gegnerHand in proben)
        {
            var st = Zustand(s, gegnerHand);
            st.Closer = 0;
            summe += AusspielerWert(st);
        }
        return summe / proben.Count;
    }

    /// <summary>Mögliche Hände des Gegners: bei leerem Talon genau eine, sonst zufällige Proben aus den ungesehenen Karten.</summary>
    private static List<int>? Ziehen(BotSicht s)
    {
        var bekannt = Maske(s.Hand) | Maske(s.Gespielt);
        if (s.OffeneAtout is { } offen)
            bekannt |= Bit(offen);
        var pool = Karten(~bekannt & 0xFFFFF).ToList();
        var muss = Maske(s.BekannteGegnerKarten) & ~bekannt;
        var anzahl = s.GegnerHandAnzahl;
        if (pool.Count < anzahl)
            return null;
        if (pool.Count == anzahl)
            return new List<int> { pool.Aggregate(0, (m, i) => m | (1 << i)) };

        var frei = pool.Where(i => (muss & (1 << i)) == 0).ToList();
        var gebraucht = anzahl - Karten(muss).Count();
        if (gebraucht < 0 || gebraucht > frei.Count)
            return null;

        var ergebnis = new List<int>();
        for (var n = 0; n < Proben; n++)
        {
            for (var i = frei.Count - 1; i > 0; i--)
            {
                var j = s.Zufall.Next(i + 1);
                (frei[i], frei[j]) = (frei[j], frei[i]);
            }
            var hand = muss;
            for (var i = 0; i < gebraucht; i++)
                hand |= 1 << frei[i];
            ergebnis.Add(hand);
        }
        return ergebnis;
    }

    private static St Zustand(BotSicht s, int gegnerHand) => new()
    {
        H0 = Maske(s.Hand),
        H1 = gegnerHand,
        A0 = s.MeineAugen,
        A1 = s.GegnerAugen,
        V0 = s.MeineVorgemerkt,
        V1 = s.GegnerVorgemerkt,
        S0 = s.MeineStiche,
        S1 = s.GegnerStiche,
        Leader = s.Erste is null ? 0 : 1,
        Closer = s.ZugedrehtVon == 1 ? 0 : s.ZugedrehtVon == 2 ? 1 : -1,
    };

    // ---------- Suche (Wert immer aus Sicht von Spieler 0) ----------

    private static double Ende(int gewinner, int punkte) => gewinner == 0 ? punkte : -punkte;

    private static int Augen(in St st, int p) => p == 0 ? st.A0 : st.A1;

    private static int Stiche(in St st, int p) => p == 0 ? st.S0 : st.S1;

    private static int Hand(in St st, int p) => p == 0 ? st.H0 : st.H1;

    private static double HandEnde(in St st)
    {
        var l = st.Leader;
        if (Augen(st, l) >= 66)
            return Ende(l, Stiche(st, 1 - l) == 0 ? 3 : 2);
        if (st.Closer >= 0)
            return Ende(1 - st.Closer, Stiche(st, st.Closer) == 0 ? 3 : 2);
        return Ende(l, 1);
    }

    /// <summary>Der Ausspieler ist am Zug (vor dem Ausspielen).</summary>
    private double AusspielerWert(St st)
    {
        var l = st.Leader;
        if (Augen(st, l) >= 66)
            return Ende(l, Stiche(st, 1 - l) == 0 ? 3 : 2);
        var hand = Hand(st, l);
        if (hand == 0 && Hand(st, 1 - l) == 0)
            return HandEnde(st);

        var beste = l == 0 ? double.MinValue : double.MaxValue;
        foreach (var index in Karten(hand))
        {
            var h = st;
            if (l == 0) h.H0 &= ~(1 << index); else h.H1 &= ~(1 << index);
            // Heirat automatisch ansagen, wenn die Partnerkarte noch auf der Hand ist.
            var karte = Karte.VonIndex(index);
            if (karte.Rang is Rang.Koenig or Rang.Ober)
            {
                var partner = new Karte(karte.Farbe, karte.Rang == Rang.Koenig ? Rang.Ober : Rang.Koenig);
                if ((Hand(h, l) & Bit(partner)) != 0)
                    h = Heirat(h, l, karte.Farbe);
            }
            var wert = FolgerWert(h, index, true, l);
            if (l == 0 ? wert > beste : wert < beste)
                beste = wert;
        }
        return beste;
    }

    private St Heirat(St st, int spieler, Farbe farbe)
    {
        var punkte = farbe == _atout ? 40 : 20;
        if (Stiche(st, spieler) > 0)
        {
            if (spieler == 0) st.A0 += punkte; else st.A1 += punkte;
        }
        else
        {
            if (spieler == 0) st.V0 += punkte; else st.V1 += punkte;
        }
        return st;
    }

    /// <summary>Der Ausspieler hat „karteIndex“ gelegt (aus der Hand entfernt); der Folger wählt seine Antwort.</summary>
    private double FolgerWert(St st, int karteIndex, bool heiratErledigt, int ausspieler)
    {
        var karte = Karte.VonIndex(karteIndex);
        if (!heiratErledigt && karte.Rang is Rang.Koenig or Rang.Ober)
        {
            // Wurzelzug: die Heirat wurde nicht vorher angesagt; hier automatisch, wenn der Partner noch auf der Hand ist.
            var partner = new Karte(karte.Farbe, karte.Rang == Rang.Koenig ? Rang.Ober : Rang.Koenig);
            if ((Hand(st, ausspieler) & Bit(partner)) != 0)
                st = Heirat(st, ausspieler, karte.Farbe);
        }

        var f = 1 - ausspieler;
        var bester = f == 0 ? double.MinValue : double.MaxValue;
        foreach (var antwort in LegaleFolger(Hand(st, f), karte))
        {
            var wert = Folgen(st, karteIndex, antwort, f);
            if (f == 0 ? wert > bester : wert < bester)
                bester = wert;
        }
        return bester;
    }

    /// <summary>Der Folger spielt „antwortKarte“; danach spielt der Stichgewinner aus.</summary>
    private double Folgen(St st, int ausspielKarte, int antwortKarte, int folger)
    {
        var erste = Karte.VonIndex(ausspielKarte);
        var zweite = Karte.VonIndex(antwortKarte);
        var l = 1 - folger;
        if (folger == 0) st.H0 &= ~(1 << antwortKarte); else st.H1 &= ~(1 << antwortKarte);

        var gewinner = SchnapsenSpiel.Schlaegt(zweite, erste, _atout) ? folger : l;
        var augen = erste.Augen + zweite.Augen;
        if (gewinner == 0)
        {
            st.A0 += augen + st.V0;
            st.V0 = 0;
            st.S0++;
        }
        else
        {
            st.A1 += augen + st.V1;
            st.V1 = 0;
            st.S1++;
        }
        st.Leader = gewinner;
        return AusspielerWert(st);
    }

    private List<int> LegaleFolger(int handMaske, Karte erste)
    {
        var alle = Karten(handMaske).ToList();
        var gleich = alle.Where(i => Karte.VonIndex(i).Farbe == erste.Farbe).ToList();
        if (gleich.Count > 0)
        {
            var stechend = gleich.Where(i => SchnapsenSpiel.Schlaegt(Karte.VonIndex(i), erste, _atout)).ToList();
            return stechend.Count > 0 ? stechend : gleich;
        }
        var atouts = alle.Where(i => Karte.VonIndex(i).Farbe == _atout).ToList();
        return atouts.Count > 0 ? atouts : alle;
    }
}
