namespace Karteikarten_WebApp.Services.Boerse;

// Die Stufen und der Teilverkauf – eine Stelle für alle, die handeln oder Handel durchrechnen:
// Motor und Probelauf (BoersenSpielAgent, BoersenSpielProbelauf), Kauftraining
// (BoersenSpielTraining, BoersenKorbLauf), Antrainieren und die Mischer.
//
// Vorher stand dieselbe Regel an sieben Stellen. Solange sie überall gleich lautet, misst das
// Training dasselbe Verhalten, das der Agent später zeigt; sobald eine Stelle abweicht, stimmt die
// Zahl aus dem Training nicht mehr – und man sieht es ihr nicht an.
public static class BoersenStufen
{
    /// <summary>
    /// Wie viele Stufen nach einem <b>Teilverkauf</b> noch als gezogen gelten. Gezählt wird das
    /// Geld, das noch drinsteckt: so viele Stufen, wie es füllt, angebrochene zählen ganz.
    ///
    /// <para>Abrunden wäre falsch: Aus vier Stufen werden nach 30 Prozent Verkauf 2,8 – abgerundet
    /// zwei, also dürfte er zwei nachkaufen und stünde bei 4,8 Stufen. Über mehrere Runden wächst
    /// das auf über sechs, und „höchstens so viel im Markt“ stimmt nicht mehr. Einfach die Stufen
    /// stehen zu lassen wäre aber genauso falsch: Dann könnte er nach dem ersten Teilverkauf nie
    /// wieder nachkaufen.</para>
    /// </summary>
    /// <param name="jeStufe">Der vorgesehene Einsatz je Stufe, Gebühr eingeschlossen.</param>
    public static int NachVerkauf(int stufe, double kostenVorher, double kostenRest, double jeStufe)
    {
        if (stufe <= 0 || kostenRest <= 0) return 0;
        // Sätze können einen eigenen Einsatz nennen („für 500 Euro“) – dann ist eine Stufe so groß
        // wie das, was sie im Schnitt wirklich gekostet hat.
        var einheit = Math.Max(jeStufe, kostenVorher / stufe);
        if (einheit <= 0) return stufe;
        // Die 0,05 fangen Rundung und den kleinen Kursunterschied bis zur Ausführung ab.
        return Math.Clamp((int)Math.Ceiling(kostenRest / einheit - 0.05), 1, stufe);
    }

    // ───────────────────────── Stufenprofile ─────────────────────────
    //
    // Bis zum 25.12.2026 war jede Stufe gleich groß: vier Stufen, viermal derselbe Betrag. Das ist
    // eine Entscheidung, die nie jemand getroffen hat – sie war bloß die einfachste.
    //
    // Ein Profil verteilt **dasselbe Geld** anders über die vier Stufen. Die Gewichte eines Profils
    // summieren sich deshalb immer auf die Zahl der Stufen: Wer viermal 100 Euro einsetzen wollte,
    // setzt auch mit „von klein nach groß“ zusammen 400 Euro ein, nur eben 40/80/120/160. Damit
    // bleiben alle Profile vergleichbar – sonst gewänne im Training immer das, das am meisten Geld
    // in den Markt schiebt, und das wäre keine Erkenntnis, sondern eine Tautologie.

    /// <summary>Ein Stufenprofil: wie sich das Geld über die Stufen verteilt.</summary>
    /// <param name="Gewichte">Vielfache des Grundeinsatzes je Stufe; die Summe ist die Stufenzahl.</param>
    public readonly record struct Profil(string Id, string Name, double[] Gewichte, string Erklaerung, double Kurs = 0, double Verk = 0);

    /// <summary>Die Stufenzahl, für die die Profile gebaut sind.</summary>
    public const int Stufen = 4;

    public static readonly Profil[] Profile =
    [
        new("gleich", "alle Stufen gleich groß", [1, 1, 1, 1],
            "Jede Stufe setzt denselben Betrag. Das Einfachste, und bis Dezember 2026 das Einzige."),
        new("steigend", "von klein nach groß", [0.4, 0.8, 1.2, 1.6],
            "Vorsichtig hinein, nachlegen wenn es sich bewährt. Die erste Stufe tut kaum weh; "
            + "der große Betrag kommt erst, wenn der Lerner schon dreimal kaufen wollte."),
        new("stark-steigend", "zögernd, dann entschlossen", [0.25, 0.55, 1.2, 2.0],
            "Dasselbe schärfer: Die letzte Stufe ist achtmal so groß wie die erste. Gut, wenn "
            + "tiefe Rücksetzer selten sind, aber dann lohnen."),
        new("fallend", "von groß nach klein", [1.6, 1.2, 0.8, 0.4],
            "Gleich mit dem Hauptteil hinein, nur noch wenig nachlegen. Gut, wenn der erste "
            + "Einstieg meist der beste war und Nachkaufen bisher nur Gebühr gekostet hat."),
        new("stark-fallend", "fast alles beim ersten Kauf", [2.0, 1.2, 0.55, 0.25],
            "Dasselbe schärfer. Wer so handelt, verlässt sich auf das erste Signal und hält die "
            + "späteren Stufen nur als kleine Ergänzung."),
        new("mitte", "die mittleren Stufen groß", [0.6, 1.4, 1.4, 0.6],
            "Klein antasten, im Kern groß, am Ende wieder klein. Dazwischen liegt der Bereich, in "
            + "dem ein Rücksetzer meist schon tief genug ist, aber noch nicht gekippt."),
    ];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Profil> Eigene = new();

    /// <summary>Die Kennung eines Profils aus selbst festgelegten Beträgen – sie wandert mit in Fonds und Agenten.</summary>
    public static string EigeneKennung(IEnumerable<double> betraege) => "eigen:" + string.Join(";",
        betraege.Select(x => Math.Round(x, 2).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private static Profil EigenesProfil(string id)
    {
        if (Eigene.TryGetValue(id, out var p)) return p;
        if (id.Length > 200) return Profile[0];
        var werte = id[6..].Split(';').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var w) && double.IsFinite(w) ? w : 0).ToArray();
        if (werte.Length is < 1 or > 8 || werte.Any(x => x <= 0)) return Profile[0];
        var mittel = werte.Average();
        p = new(id, "deine eigenen Beträge", [.. werte.Select(x => x / mittel)],
            "Die Beträge hast du selbst festgelegt. Das Training hat sie und die Zahl der Stufen nicht verändert.");
        if (Eigene.Count > 2000) Eigene.Clear();
        return Eigene[id] = p;
    }

    // ───────────────────────── Betrag nach Kurs ─────────────────────────
    //
    // Ein Profil sagt, wie groß die wievielte Stufe ist. Ob der Kurs gerade hoch oder tief steht, wusste es
    // nicht. Seit dem 26.12.2026 kann der Betrag zusätzlich am Kurs hängen: am Abstand zum Schnitt der letzten
    // 20 Takte. Die Stärke steht in der Kennung („steigend~kurs20“), damit sie überall mitwandert, wo das
    // Profil schon hinkommt: Fonds, Agent, Vorlage, rückwirkende Prüfung.

    // Dasselbe gilt seit demselben Tag für den Verkauf („gleich~verk20“): bei hohem Kurs mehr vom Bestand abgeben.

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Profil> MitKursen = new();

    /// <summary>Dasselbe Profil mit einer anderen Kursstärke beim Kauf; 0 nimmt sie weg.</summary>
    /// <param name="staerke">Um so viel Prozent wächst der Betrag je Prozent unter dem Schnitt; negativ: über dem Schnitt mehr.</param>
    public static Profil MitKurs(string? id, double staerke) => Bauen(id, staerke, ProfilOder(id).Verk);

    /// <summary>Dasselbe für den Verkauf: positiv heißt, bei hohem Kurs einen größeren Teil verkaufen.</summary>
    public static Profil MitVerkauf(string? id, double staerke) => Bauen(id, ProfilOder(id).Kurs, staerke);

    private static Profil Bauen(string? id, double kurs, double verk)
    {
        static string Teil(string wort, double w) => Math.Abs(w) < 0.5 ? ""
            : wort + Math.Round(Math.Clamp(w, -100, 100)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ProfilOder((id ?? "gleich").Split('~')[0] + Teil("~kurs", kurs) + Teil("~verk", verk));
    }

    private static Profil KursProfil(string id)
    {
        if (MitKursen.TryGetValue(id, out var p)) return p;
        var teile = id.Split('~');
        p = ProfilOder(teile[0]);
        double Lesen(string wort) => teile.Skip(1).FirstOrDefault(x => x.StartsWith(wort, StringComparison.Ordinal)) is { } t
            && double.TryParse(t[wort.Length..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
            && double.IsFinite(w) ? Math.Round(Math.Clamp(w, -100, 100)) : 0;
        var (k, v) = (Lesen("kurs"), Lesen("verk"));
        if (k != 0)
            p = p with
            {
                Id = p.Id + "~kurs" + k.ToString(System.Globalization.CultureInfo.InvariantCulture), Kurs = k,
                Name = p.Name + (k > 0 ? ", bei niedrigem Kurs mehr" : ", bei hohem Kurs mehr"),
                Erklaerung = p.Erklaerung + $" Dazu hängt der Betrag am Kurs: Je Prozent {(k > 0 ? "unter" : "über")} dem Schnitt der "
                    + $"letzten 20 Takte setzt er {Math.Abs(k):0} Prozent mehr, auf der anderen Seite entsprechend weniger.",
            };
        if (v != 0)
            p = p with
            {
                Id = p.Id + "~verk" + v.ToString(System.Globalization.CultureInfo.InvariantCulture), Verk = v,
                Erklaerung = p.Erklaerung + $" Auch der Verkauf hängt am Kurs: Bei {(v > 0 ? "hohem" : "niedrigem")} Kurs gibt er einen größeren Teil ab.",
            };
        if (MitKursen.Count > 5000) MitKursen.Clear();
        return MitKursen[id] = p;
    }

    /// <summary>Wie viel Prozent des Bestands beim jetzigen Kurs verkauft werden. Die Notbremse fragt hier nicht, sie räumt immer ganz.</summary>
    public static double VerkaufAnteil(string? profil, double anteil, double abstand) =>
        ProfilOder(profil).Verk is var v && v != 0 ? Math.Clamp(anteil * Kursfaktor(v, -abstand), 1, 100) : anteil;

    /// <summary>Wie viel Prozent der Kurs unter dem Schnitt der letzten 20 Takte steht; negativ heißt darüber.</summary>
    public static double Abstand(IReadOnlyList<Kerze> k, int i)
    {
        double summe = 0;
        var n = 0;
        for (var j = Math.Max(0, i - 19); j <= i; j++) if (k[j].Close > 0) { summe += k[j].Close; n++; }
        return n < 5 || k[i].Close <= 0 ? 0 : (summe / n - k[i].Close) / (summe / n) * 100;
    }

    /// <summary>Das Vielfache, das aus Stärke und Abstand wird: mindestens ein Viertel, höchstens das Zweieinhalbfache.</summary>
    public static double Kursfaktor(double staerke, double abstand) => Math.Clamp(1 + staerke * abstand / 100, 0.25, 2.5);

    /// <summary>
    /// Der Einsatz der nächsten Stufe beim jetzigen Kurs. Alle Stufen zusammen kosten nie mehr als vorgesehen: Wer
    /// früh viel setzt, hat für später weniger. Bleibt nur ein Krümel, ist es 0, dann wird nicht gekauft.
    /// </summary>
    public static double Einsatz(string? profil, int stufe, double grundEinsatz, int stufen, double abstand, double kostenBisher)
    {
        var basis = Einsatz(profil, stufe, grundEinsatz, stufen);
        var k = ProfilOder(profil).Kurs;
        if (k == 0) return basis;
        var betrag = Math.Min(basis * Kursfaktor(k, abstand), grundEinsatz * stufen - kostenBisher);
        return betrag < Math.Min(basis, grundEinsatz) / 5 ? 0 : betrag;
    }

    /// <summary>Ein Profil nachschlagen; ein unbekannter Name ergibt „alle Stufen gleich groß“.</summary>
    /// <remarks>„eigen:500;1000;1500“ sind selbst festgelegte Beträge je Stufe (EigenesProfil).</remarks>
    public static Profil ProfilOder(string? id) => id is not null && id.Length < 260 && id.Contains('~')
        ? KursProfil(id) : id is not null && id.StartsWith("eigen:", StringComparison.Ordinal)
        ? EigenesProfil(id) :
        Profile.FirstOrDefault(x => x.Id == (id ?? "")) is { Id: not null and not "" } p ? p : Profile[0];

    /// <summary>
    /// Der Einsatz für die nächste Stufe. <paramref name="stufe"/> ist 0-basiert: 0 ist der erste
    /// Kauf einer Runde. Stufen über das Profil hinaus bekommen das letzte Gewicht – lieber so als
    /// plötzlich nichts, falls irgendwo mit mehr Stufen gerechnet wird als das Profil kennt.
    /// </summary>
    /// <param name="stufen">
    /// Wie viele Stufen es insgesamt gibt. Die Profile sind für vier Stufen aufgeschrieben; bei
    /// einer anderen Zahl werden ihre Gewichte auf die neue Zahl umgelegt und so skaliert, dass
    /// ihre Summe wieder der Stufenzahl entspricht. Nur so bleibt der Vergleich zwischen Profilen
    /// ehrlich – sonst gewänne bei sechs Stufen einfach das, dessen Gewichte zufällig größer sind.
    /// </param>
    public static double Einsatz(string? profil, int stufe, double grundEinsatz, int stufen = Stufen) =>
        grundEinsatz * Gewicht(profil, stufe, stufen);

    /// <summary>
    /// Das Gewicht einer Stufe. Bei vier Stufen genau das aufgeschriebene; sonst linear dazwischen
    /// abgelesen und neu skaliert.
    /// </summary>
    public static double Gewicht(string? profil, int stufe, int stufen = Stufen)
    {
        var g = ProfilOder(profil).Gewichte;
        if (g.Length == 0) return 1;
        stufen = Math.Clamp(stufen, 1, 10);
        if (stufen == g.Length) return g[Math.Clamp(stufe, 0, g.Length - 1)];
        if (stufen == 1) return 1;                       // eine Stufe bekommt alles

        // Die vier aufgeschriebenen Gewichte als Kurve lesen und an der gewünschten Stelle ablesen.
        double Ab(int i)
        {
            var t = (double)i / (stufen - 1) * (g.Length - 1);
            var u = (int)Math.Floor(t);
            if (u >= g.Length - 1) return g[^1];
            return g[u] + (g[u + 1] - g[u]) * (t - u);
        }
        var summe = 0.0;
        for (var i = 0; i < stufen; i++) summe += Ab(i);
        // Auf die Stufenzahl normiert: So steckt bei jeder Stufenzahl und jedem Profil am Ende
        // dasselbe Geld im Markt.
        return summe > 0 ? Ab(Math.Clamp(stufe, 0, stufen - 1)) * stufen / summe : 1;
    }

    /// <summary>
    /// Wie die nächste Stufe im Verhältnis zu einer gleich großen dasteht – das, was ein Mensch
    /// wissen will: „setzt er gerade viel?“. 1 heißt so viel wie bei gleichen Stufen.
    /// </summary>
    public static double Verhaeltnis(string? profil, int stufe, int stufen)
    {
        var w = Gewicht(profil, stufe, stufen);
        return w;
    }

    public static double Verhaeltnis(string? profil, int stufe)
    {
        var g = ProfilOder(profil).Gewichte;
        return g.Length == 0 ? 1 : g[Math.Clamp(stufe, 0, g.Length - 1)];
    }

    /// <summary>Ein Wort dafür, wie groß die nächste Stufe ist – für das Tagebuch und die Anzeige.</summary>
    public static string Groessenwort(double verhaeltnis) => verhaeltnis switch
    {
        >= 1.75 => "sehr viel",
        >= 1.25 => "viel",
        > 0.8 => "wie üblich",
        > 0.45 => "wenig",
        _ => "sehr wenig",
    };

    /// <summary>
    /// Wie viel Prozent des Bestands wirklich verkauft werden. Bliebe ein Rest liegen, der einen
    /// eigenen Verkauf nicht mehr wert ist (unter einem Zwanzigstel einer Stufe), geht alles raus.
    /// Sonst halbiert ein Verkaufsanteil von 50 Prozent den Bestand endlos weiter, und jeder dieser
    /// Mini-Verkäufe kostet die volle feste Gebühr.
    /// </summary>
    public static double Anteil(double menge, double anteilPct, double kurs, double jeStufe)
    {
        var anteil = Math.Clamp(anteilPct, 1, 100);
        return menge * (1 - anteil / 100) * kurs < Math.Max(1, jeStufe / 20) ? 100 : anteil;
    }
}
