namespace Karteikarten_WebApp.Services.Boerse;

// Q-Lerner: die dritte Betriebsart des KI-Agenten. Er sagt keinen Kurs voraus, sondern lernt eine
// Gewohnheit – in welcher Lage sich Kaufen, Halten oder Verkaufen bisher ausgezahlt hat.
//
// ───── Wie er lernt ─────
// Die Lage wird grob eingeteilt (Trend der letzten 5 Takte, Schwankungsbreite, Lage in der Spanne
// der letzten 60 Takte, hält er gerade etwas, steht er damit im Plus oder Minus) – das ergibt 360
// unterscheidbare Lagen. Zu jeder Lage merkt er sich drei Zahlen: Wie gut war bisher halten, wie gut
// kaufen, wie gut verkaufen. Diese Zahlen heißen Q-Werte, daher der Name.
//
// Gelernt wird durch Durchspielen: Er geht das Lernfenster viele Male durch, würfelt am Anfang oft
// (um alles einmal auszuprobieren) und immer seltener, und bekommt nach jedem Takt als Belohnung die
// Wertänderung seines Depots – die Gebühr jedes Handels wird dabei direkt abgezogen. Deshalb lernt
// er von allein, dass ständiges Hin und Her Geld kostet. Das ist der eigentliche Unterschied zum
// Lern-Agenten: Der schätzt eine Wahrscheinlichkeit, dieser hier entscheidet sich für eine Handlung.
//
// ───── Warum er nicht in die Zukunft sieht ─────
// Das Lernfenster endet immer beim Takt VOR der Entscheidung. Jede Belohnung, die er beim Lernen
// bekommen hat, stammt aus einer Kursbewegung, die zum Entscheidungszeitpunkt längst vorbei war.
// Das Modell wird mitgeschoben und regelmäßig neu gelernt, nie einmal auf der ganzen Reihe.
//
// ───── Was er NICHT kann ─────
// Im Training handelt er der Einfachheit halber immer die ganze Position; draußen gelten weiter dein
// Einsatz je Stufe und die Stufenzahl. Und er bleibt, was er ist: eine Tabelle aus Erfahrungen eines
// einzigen Kurses. Der Probelauf stellt ihm deshalb wie allen anderen „nur halten“ gegenüber.

/// <summary>Eine gelernte Gewohnheitstabelle. Liegt nur im Arbeitsspeicher, nie im Spielstand.</summary>
public sealed class BoersenQModell
{
    /// <summary>Q-Werte: [Lage, Handlung].</summary>
    public double[,] Q { get; init; } = new double[0, 0];
    /// <summary>Wie oft jede Lage beim Lernen vorkam – ungesehene Lagen sind nichts wert.</summary>
    public int[] Besuche { get; init; } = [];
    /// <summary>Ist gemeinsames Wissen beigemischt: die ungemischte eigene Tabelle. Nur mit ihr wird weitergelernt.</summary>
    public BoersenQModell? Eigen { get; init; }
    public int Episoden { get; init; }
    /// <summary>Alle Durchgänge samt denen, auf denen weitergelernt wurde. <see cref="Besuche"/> geteilt dadurch sind die echten Fälle einer Lage.</summary>
    public int Gesamt { get; init; }
    public int Schritte { get; init; }
    public int Lagen { get; init; }
    public double Gelernt { get; init; }
    /// <summary>
    /// Mit welchen Lagegrenzen diese Tabelle gelernt wurde. Sie reist mit, weil sonst beim
    /// Befragen geraten werden müsste: Zeile 137 einer Tabelle mit gemessenen Grenzen ist eine
    /// andere Marktlage als Zeile 137 einer Tabelle mit festen. Wer die falsche Einteilung
    /// benutzt, bekommt eine Antwort auf eine Frage, die er nicht gestellt hat – und zwar ohne
    /// jede Fehlermeldung.
    /// </summary>
    public BoersenGrenzen Grenzen { get; init; } = BoersenGrenzen.Festes;

    // Je Lage ohne Bestand, in der er lieber draußen bleibt: wie weit „kaufen“ zurückliegt, und
    // welcher Anteil dieser Fälle noch knapper ausgeht. Nach Abstand sortiert, einmal je Tabelle.
    private (double Abstand, double Knapper)[]? _abstaende;

    /// <summary>
    /// Wie weit „kaufen“ hinter „draußen bleiben“ liegen darf, damit bei dieser Kauffreude trotzdem
    /// gekauft wird. Die Zahl kommt aus der Tabelle selbst: Alle Lagen, in denen er sonst draußen
    /// bliebe, werden nach ihrem Abstand geordnet und so oft gezählt, wie sie beim Lernen vorkamen;
    /// Kauffreude 30 nimmt die knappsten 30 Prozent davon mit. Bei 0 keine, bei 100 alle.
    /// </summary>
    internal double Nachsicht(double kaufFreude)
    {
        if (kaufFreude <= 0) return -1;
        var liste = _abstaende ??= AbstaendeRechnen();
        double grenze = -1;
        foreach (var (abstand, knapper) in liste)
        {
            if (knapper >= kaufFreude / 100) break;
            grenze = abstand;
        }
        return grenze;
    }

    private (double, double)[] AbstaendeRechnen()
    {
        var roh = new List<(double Abstand, double Gewicht)>();
        for (var lage = 0; lage < Besuche.Length; lage += BoersenQAgent.LagenJeBild)
        {
            if (Besuche[lage] <= 0) continue;
            var abstand = BoersenQAgent.KaufAbstand(Q, lage);
            if (abstand >= 0) roh.Add((abstand, Besuche[lage]));
        }
        roh.Sort((a, b) => a.Abstand.CompareTo(b.Abstand));
        var summe = roh.Sum(x => x.Gewicht);
        var aus = new (double, double)[roh.Count];
        double bisher = 0;
        for (var i = 0; i < roh.Count; i++)
        {
            aus[i] = (roh[i].Abstand, bisher / summe);
            bisher += roh[i].Gewicht;
        }
        return aus;
    }
}

/// <summary>
/// Die Grenzen, nach denen eine Marktlage in Klassen geteilt wird. Klein genug, um in jedem
/// gelernten Modell mitzureisen – und genau das muss sie: Eine Tabelle, die mit anderen Grenzen
/// gelernt wurde, bedeutet etwas anderes. Ihre Zeile 137 ist dann nicht dieselbe Marktlage, und
/// wer sie trotzdem befragt, bekommt eine Antwort auf eine Frage, die er nicht gestellt hat.
/// </summary>
/// <param name="Wissen">Ob das gemeinsame Wissen aus vielen Aktien dazugemischt wird (<see cref="BoersenGrundwissen"/>).</param>
public readonly record struct BoersenGrenzen(
    double Trend1, double Trend2, double Vola1, double Vola2, double Gewinn,
    double Weite, double Schwankung, bool Fest, bool Fein = false, bool Wissen = false)
{
    /// <summary>Das alte Raster mit festen Prozentzahlen – nur noch bei zu wenig Verlauf.</summary>
    public static readonly BoersenGrenzen Festes = new(1, 3, 1, 2.5, 3, 0, 0, true);

    /// <summary>
    /// Der kursabhängige Teil der Lage aus fertigen Merkmalen; die Spanne ist maßstabsfrei.
    /// <para><see cref="Fein"/> (Tiefentraining) unterscheidet 200 statt 45 Kursbilder: 5 Trends × 4
    /// Schwankungen × 5 Fünftel der Spanne × über oder unter dem langen Durchschnitt.</para>
    /// </summary>
    /// <param name="hoch">Steht der Kurs über dem langen Durchschnitt? Zählt nur bei <see cref="Fein"/>.</param>
    public int Klasse(double[] m, bool hoch = false)
    {
        var trend = m[1] < -Trend2 ? 0 : m[1] < -Trend1 ? 1 : m[1] < Trend1 ? 2 : m[1] < Trend2 ? 3 : 4;
        if (Fein)
        {
            var v4 = m[3] < Vola1 ? 0 : m[3] < (Vola1 + Vola2) / 2 ? 1 : m[3] < Vola2 ? 2 : 3;
            var s5 = Math.Clamp((int)(m[4] / 20), 0, 4);
            return ((trend * 4 + v4) * 5 + s5) * 2 + (hoch ? 1 : 0);
        }
        var vola = m[3] < Vola1 ? 0 : m[3] < Vola2 ? 1 : 2;
        var spanne = m[4] switch { < 33 => 0, < 66 => 1, _ => 2 };
        if (BoersenVersuch.Raster is 1 or 4) trend = 2;
        if (BoersenVersuch.Raster is 2 or 4) vola = 1;
        if (BoersenVersuch.Raster is 3 or 4) spanne = 1;
        return (trend * 3 + vola) * 3 + spanne;
    }
}

/// <summary>
/// Der kursabhängige Teil der Lage für jeden Takt, zusammen mit den Grenzen, nach denen er
/// eingeteilt wurde. Die Grenzen gehören dazu, weil zwei Tabellen, die mit verschiedenen Grenzen
/// gelernt wurden, nicht dasselbe bedeuten – <see cref="Weite"/> gehört deshalb in jeden
/// Zwischenspeicher-Schlüssel, der eine gelernte Tabelle aufbewahrt.
/// </summary>
public sealed class BoersenGrundlage
{
    /// <summary>Je Takt: Steht der Kurs über seinem langen Durchschnitt? Leer, wenn keine Trendregel läuft.</summary>
    public bool[] Ueber { get; init; } = [];
    /// <summary>Je Takt die Klasse aus Trend, Schwankung und Lage in der Spanne; −1 = zu wenig Verlauf.</summary>
    public int[] Klassen { get; init; } = [];
    /// <summary>Je Takt die Schwankung der letzten 20 Takte (für die Sturmwarnung), einmal gerechnet statt in jedem Durchlauf; −1 = zu wenig Verlauf.</summary>
    public double[] Bewegung { get; init; } = [];
    public BoersenGrenzen Grenzen { get; init; } = BoersenGrenzen.Festes;

    public double GewinnGrenze => Grenzen.Gewinn;
    public double Weite => Grenzen.Weite;
    public double Schwankung => Grenzen.Schwankung;
    public bool Fest => Grenzen.Fest;
    public double[] TrendGrenzen => [Grenzen.Trend1, Grenzen.Trend2];
    public double[] VolaGrenzen => [Grenzen.Vola1, Grenzen.Vola2];
}

/// <summary>Schalter für Versuche im Prüfstand (benchmarks/10-pruefstand). 0 = aus, so läuft die Website.</summary>
internal static class BoersenVersuch
{
    /// <summary>Trendregel über dem Lerner. 1: unter dem Schnitt nicht kaufen. 2: dazu dort aussteigen.
    /// 3: über dem Schnitt immer kaufen und halten, darunter entscheidet der Lerner. 4: über dem Schnitt nur nicht verkaufen.
    /// 5: 2 und 3 zusammen – dann entscheidet allein der Schnitt.</summary>
    internal static int Trend = 0;
    internal static int Schnitt = 200;
    /// <summary>Was das Raster bringt. 1: ohne Trend. 2: ohne Schwankung. 3: ohne Spanne. 4: ohne Kursbild. 5: 200 statt 45 Bilder. 6: Rasterweite nicht suchen.</summary>
    internal static int Raster = 0;
    /// <summary>1: Das Nachschärfen verstellt auch das Gedächtnis (Lernfenster, Durchgänge, Weitblick).</summary>
    internal static int Gedaechtnis = 0;

    internal static bool Sperrt(BoersenGrundlage g, int i) => Trend is 1 or 2 or 5 && !g.Ueber[i];
    internal static bool Raus => Trend is 2 or 5;
    internal static int Aktion(BoersenGrundlage g, int i, int aktion) =>
        Trend < 3 || !g.Ueber[i] ? aktion : Trend == 4 ? (aktion == 2 ? 0 : aktion) : 1;
    internal static bool[] Ueber(IReadOnlyList<Kerze> k)
    {
        if (Trend == 0) return [];
        var u = new bool[k.Count];
        double summe = 0;
        for (var i = 0; i < k.Count; i++)
        {
            summe += k[i].Close - (i >= Schnitt ? k[i - Schnitt].Close : 0);
            u[i] = k[i].Close > summe / Math.Min(i + 1, Schnitt);
        }
        return u;
    }
}

public static class BoersenQAgent
{
    public const int Aktionen = 3;
    public static readonly string[] AktionNamen = ["halten", "kaufen", "verkaufen"];

    /// <summary>So viele Takte Vorlauf braucht die Lagebestimmung (wie beim Lern-Agenten).</summary>
    public const int Vorlauf = BoersenLernAgent.Vorlauf;

    private const int TrendKlassen = 5, VolaKlassen = 3, LageKlassen = 3, GewinnKlassen = 4;
    public const int Lagen = TrendKlassen * VolaKlassen * LageKlassen * 2 * GewinnKlassen;
    /// <summary>Lagen in der feinen Einteilung des Tiefentrainings: 200 Kursbilder mal eigener Bestand.</summary>
    public const int LagenFein = 200 * 2 * GewinnKlassen;
    public static int LagenZahl(bool fein) => fein ? LagenFein : Lagen;
    /// <summary>So viele davon können vorkommen: „kein Bestand“ und drei Gewinnstände je Kursbild. Die übrigen
    /// Fächer (ohne Bestand, aber mit Gewinn) gibt es nur, weil sich die Lage so einfacher durchzählen lässt.</summary>
    public static int LagenMoeglich(bool fein) => LagenZahl(fein) / LagenJeBild * GewinnKlassen;

    /// <summary>So viele Takte umfasst der lange Durchschnitt der feinen Einteilung.</summary>
    private const int LangerSchnitt = 200;

    /// <summary>Steht der Kurs über seinem langen Durchschnitt? Am Anfang der Reihe zählt, was da ist.</summary>
    private static bool UeberSchnitt(IReadOnlyList<Kerze> k, int i)
    {
        var ab = Math.Max(0, i - LangerSchnitt + 1);
        double summe = 0;
        for (var j = ab; j <= i; j++) summe += k[j].Close;
        return k[i].Close > summe / (i - ab + 1);
    }

    /// <summary>So viele Lagen gehören zu einem Kursbild; die erste davon ist „kein Bestand“.</summary>
    internal const int LagenJeBild = 2 * GewinnKlassen;

    private const double Lernrate = 0.1;

    /// <summary>
    /// Der alte feste Weitblick in Takten. 20 Takte sind genau das, was die frühere feste
    /// Abzinsung von 0,95 bedeutete: 1 − 1/20.
    /// </summary>
    public const int WeitblickFest = 20;

    /// <summary>
    /// Die Abzinsung aus dem Weitblick: γ = 1 − 1/H. Sie sagt, wie stark ein Gewinn zählt, der
    /// erst in H Takten kommt – bei γ = 0,95 ist das rund ein Drittel so viel wie sofort.
    /// </summary>
    public static double AbzinsungAus(int weitblick) => 1 - 1.0 / Math.Clamp(weitblick, 3, 200);

    /// <summary>
    /// Der Weitblick aus dem Takt – die Antwort auf das eigentliche Problem der festen 0,95:
    /// „20 Takte voraus“ sind im Stundentakt zwei Handelstage und im Wochentakt fünf Monate.
    /// Dieselbe Zahl, völlig verschiedene Absichten. Gerechnet wird deshalb in <b>Zeit</b>:
    /// rund zehn Handelstage, also etwa zwei Wochen.
    /// <para>
    /// Die Klammer auf 8 bis 80 Takte ist keine Feinheit, sondern die Grenze des Machbaren. Nach
    /// oben: Ein Weitblick von 200 Takten bräuchte weit mehr Episoden, als hier gelernt werden,
    /// um überhaupt zu einem stabilen Wert zu kommen. Nach unten: Unter 8 Takten sieht der Lerner
    /// den Ausgang eines Geschäfts gar nicht mehr. Im feinen Takt greift deshalb immer die obere
    /// Klammer, im Wochentakt immer die untere.
    /// </para>
    /// </summary>
    public static int WeitblickAus(double taktSek)
    {
        if (!(taktSek > 0)) return WeitblickFest;
        var ziel = 10 * BoersenTakt.TagSek;                 // rund zwei Wochen Kalenderzeit
        return (int)Math.Clamp(Math.Round(ziel / taktSek), 8, 80);
    }
    private const double NeugierStart = 0.35;
    private const double NeugierEnde = 0.03;

    /// <summary>
    /// Die Lage des Takts <paramref name="i"/> als eine Zahl von 0 bis 359 – nur aus Kerzen bis
    /// einschließlich <paramref name="i"/> und dem eigenen Bestand. null bei zu wenig Verlauf.
    /// </summary>
    /// <param name="grenzen">
    /// Die Einteilung, mit der die befragte Tabelle gelernt wurde. Ohne Angabe die alte, feste –
    /// die gibt es nur noch für Aufrufer, die gar keine Tabelle befragen.
    /// </param>
    public static int? Lage(IReadOnlyList<Kerze> k, int i, bool haelt, double gewinnPct,
        BoersenGrenzen? grenzen = null)
    {
        if (BoersenLernAgent.Merkmale(k, i) is not double[] m) return null;
        var g = grenzen ?? BoersenGrenzen.Festes;
        var gewinn = !haelt ? 0 : gewinnPct < -g.Gewinn ? 1 : gewinnPct < g.Gewinn ? 2 : 3;
        return ((g.Klasse(m, g.Fein && UeberSchnitt(k, i)) * 2 + (haelt ? 1 : 0)) * GewinnKlassen) + gewinn;
    }

    /// <summary>
    /// Der kursabhängige Teil der Lage (Trend, Schwankung, Lage in der Spanne) für jeden Takt –
    /// einmal ausgerechnet statt bei jedem Lernschritt neu. <c>-1</c> heißt: zu wenig Verlauf.
    ///
    /// Das ist reine Rechenersparnis, kein neues Verhalten: <see cref="Merkmale"/> hängt nur an den
    /// Kerzen und am Takt, nicht am Bestand. Beim Lernen wurde dieselbe Zahl bisher je Schritt
    /// zweimal aus 80 Kerzen neu gebildet – bei 100 Durchgängen also hundertmal dasselbe.
    /// </summary>
    /// <param name="feinWunsch">Die 200 Kursbilder des Tiefentrainings; ohne Angabe entscheidet, ob gerade eines läuft.</param>
    /// <param name="messBis">Bis zu diesem Takt wird gemessen, wie bewegt das Papier üblicherweise ist. Ein Training gibt hier das
    /// Ende des Lernteils an: Bis zum 27.12.2026 floss der Prüfteil mit ein, der Lerner sah also ein Stück Zukunft.</param>
    public static BoersenGrundlage Grundlagen(IReadOnlyList<Kerze> k, double weite = 1, bool? feinWunsch = null,
        int messBis = int.MaxValue, bool? wissenWunsch = null)
    {
        var fein = feinWunsch ?? (BoersenTief.An || BoersenVersuch.Raster == 5);
        if (BoersenVersuch.Raster == 6) weite = 1;
        var klassen = new int[k.Count];
        var merkmale = new double[k.Count][];
        for (var i = 0; i < k.Count; i++)
            merkmale[i] = BoersenLernAgent.Merkmale(k, i) ?? [];

        // ── Das Raster aus der Bewegung dieses Papiers ──
        // Vorher standen hier feste Prozentzahlen (Trend ±1/±3, Schwankung 1/2,5, Gewinn ±3). Die
        // waren für Tageskerzen einer gewöhnlichen Aktie gewählt. Auf Stundenkerzen der Telekom
        // bewegt sich der Kurs rund 0,5 Prozent je Takt – dann liegt „Schwankung unter 1 Prozent“
        // IMMER zu, und das Merkmal ist für den Lerner keine Auskunft mehr, sondern eine Konstante.
        // Ein Drittel des Lageraums war damit tot, bevor überhaupt gerechnet wurde. Umgekehrt bei
        // einem Papier mit 105 Prozent Jahresschwankung: Dort war die mittlere Trendklasse fast leer.
        // Dasselbe Raster, zwei gegenteilige Fehler, im selben Korb.
        //
        // Jetzt liegen die Grenzen dort, wo dieses Papier sie selbst hinlegt: am Mittelwert seiner
        // eigenen üblichen Bewegung. Damit sind die Klassen ungefähr gleich voll – und nur ein
        // Merkmal, dessen Klassen alle vorkommen, trägt überhaupt Auskunft.
        var fest = !(weite > 0);
        var gueltig = merkmale.Take(messBis).Where(m => m.Length > 0).ToArray();
        var schwankung = 0.0;
        if (gueltig.Length >= 20)
        {
            // Der Mittelwert (Median) der 20-Takt-Schwankung ist genau die Größe, die gleich
            // eingeteilt werden soll – deshalb wird an ihr selbst gemessen, nicht an einer
            // hochgerechneten Jahreszahl.
            var sortiert = gueltig.Select(m => m[3]).OrderBy(x => x).ToArray();
            schwankung = sortiert[sortiert.Length / 2];
        }
        if (!(schwankung > 0)) fest = true;        // zu wenig Verlauf: lieber das alte Raster als Unsinn

        // Trend über 5 Takte: Die Streuung wächst mit der Wurzel aus der Zahl der Takte.
        // 0,25 und 0,84 Standardabweichungen teilen eine glockenförmige Verteilung in fünf
        // ungefähr gleich große Teile – das ist der Sinn der Übung.
        var s5 = schwankung * Math.Sqrt(5);
        var trend1 = fest ? 1 : s5 * 0.25 * weite;
        var trend2 = fest ? 3 : s5 * 0.84 * weite;
        // Schwankung: ruhiger oder bewegter als für dieses Papier üblich. Die Faktoren 0,75 und
        // 1,33 sind grob die Drittelgrenzen einer Schwankungsverteilung, die erfahrungsgemäß
        // schief liegt (sehr ruhige Abschnitte sind häufiger als sehr wilde).
        var vola1 = fest ? 1 : schwankung * (1 - 0.25 * weite);
        var vola2 = fest ? 2.5 : schwankung * (1 + 0.33 * weite);
        // Gewinn der eigenen Position: gemessen an dem, was dieses Papier in einer üblichen
        // Haltedauer von etwa 20 Takten zurücklegt.
        var gewinnGrenze = fest ? 3 : schwankung * Math.Sqrt(20) * 0.4 * weite;
        var grenzen = new BoersenGrenzen(trend1, trend2, vola1, vola2, gewinnGrenze,
            fest ? 0 : weite, schwankung, fest, fein, wissenWunsch ?? BoersenGrundwissen.An);

        var ki = BoersenKi.Wissen && !fest ? BoersenKi.Lage(k) : null;
        for (var i = 0; i < k.Count; i++)
        {
            var m = merkmale[i];
            if (m.Length == 0) { klassen[i] = -1; continue; }
            if (ki is not null) m = BoersenKi.Merkmale(m, ki[i], grenzen);
            // Die Lage in der Spanne ist schon maßstabsfrei (0 bis 100 Prozent der 60-Takte-Spanne)
            // und bleibt deshalb unverändert – siehe BoersenGrenzen.Klasse.
            klassen[i] = grenzen.Klasse(m, fein && UeberSchnitt(k, i));
        }
        return new BoersenGrundlage
        {
            Klassen = klassen,
            Ueber = BoersenVersuch.Ueber(k),
            Bewegung = [.. merkmale.Select(m => m.Length > 0 ? m[3] : -1)],
            Grenzen = grenzen,
        };
    }

    /// <summary>Die vollständige Lage aus einer vorgerechneten Grundlage und dem eigenen Bestand.</summary>
    public static int? Lage(BoersenGrundlage grund, int i, bool haelt, double gewinnPct)
    {
        var kl = grund.Klassen;
        if (i < 0 || i >= kl.Length || kl[i] < 0) return null;
        var g = grund.GewinnGrenze;
        var gewinn = !haelt ? 0 : gewinnPct < -g ? 1 : gewinnPct < g ? 2 : 3;
        return (kl[i] * 2 + (haelt ? 1 : 0)) * GewinnKlassen + gewinn;
    }

    private static readonly string[] TrendText = ["stark gefallen", "gefallen", "seitwärts", "gestiegen", "stark gestiegen"];
    private static readonly string[] GewinnText = ["kein Bestand", "Bestand im Minus", "Bestand etwa bei null", "Bestand im Plus"];

    /// <summary>Dieselbe Lage in Worten – damit im Tagebuch steht, warum er so entschieden hat.</summary>
    public static string LageText(int lage, bool fein = false)
    {
        var gewinn = lage % GewinnKlassen;
        var rest = lage / GewinnKlassen;
        var haelt = rest % 2 == 1;
        rest /= 2;
        if (fein)
        {
            var hoch = rest % 2 == 1; rest /= 2;
            var f = rest % 5; rest /= 5;
            string[] v4 = ["sehr ruhig", "eher ruhig", "eher bewegt", "sehr bewegt"];
            string[] f5 = ["ganz unten", "im unteren Teil", "in der Mitte", "im oberen Teil", "ganz oben"];
            return $"{TrendText[rest / 4]}, {v4[rest % 4]}, {f5[f]} in der Spanne, {(hoch ? "über" : "unter")} dem langen Durchschnitt, "
                + (haelt ? GewinnText[gewinn] : "kein Bestand");
        }
        var spanne = rest % LageKlassen;
        rest /= LageKlassen;
        var vola = rest % VolaKlassen;
        var trend = rest / VolaKlassen;
        string[] volaText = ["ruhig", "normal bewegt", "sehr bewegt"];
        string[] spanneText = ["im unteren Drittel der Spanne", "in der Mitte der Spanne", "im oberen Drittel der Spanne"];
        return $"{TrendText[trend]}, {volaText[vola]}, {spanneText[spanne]}, "
            + (haelt ? GewinnText[gewinn] : "kein Bestand");
    }

    /// <summary>
    /// Lernt die Gewohnheitstabelle für den Entscheidungstakt <paramref name="jetzt"/>. Das
    /// Lernfenster endet beim Takt davor. <paramref name="gebuehrAnteil"/> ist die Gebühr als Anteil
    /// eines Handels (0,002 = 0,2 Prozent). null heißt: zu wenig Verlauf zum Lernen.
    /// </summary>
    /// <param name="weiter">
    /// Ein Modell vom vorigen Mal: Dann wird darauf aufgebaut (nachgelernt) statt bei null anzufangen –
    /// das ist der Sinn des rollenden Lernens und spart im Probelauf viel Rechenzeit.
    /// </param>
    /// <param name="episodenUeberschreiben">Weniger Durchgänge beim Nachlernen.</param>
    /// <param name="grund">
    /// Vorgerechnete Grundlagen (<see cref="Grundlagen"/>). Wer <c>Lernen</c> oft auf derselben
    /// Kursreihe aufruft, reicht sie durch und spart sich das Nachrechnen.
    /// </param>
    public static BoersenQModell? Lernen(IReadOnlyList<Kerze> k, int jetzt, BoersenQLernen e,
        double gebuehrAnteil, double zeit, BoersenQModell? weiter = null, int? episodenUeberschreiben = null,
        BoersenGrundlage? grund = null)
    {
        var letzte = Math.Min(jetzt - 1, k.Count - 1);
        var erste = Math.Max(Vorlauf, letzte - Math.Clamp(e.Lernfenster, 60, 4000) + 1);
        if (letzte - erste < 40) return null;

        grund ??= Grundlagen(k);
        // Wie weit der Lerner vorausplant. Ohne Angabe die alte feste 0,95 – so bleiben
        // gespeicherte Agenten, die noch keinen Weitblick tragen, bei dem, was sie gelernt haben.
        var abzinsung = AbzinsungAus(e.Weitblick > 0 ? e.Weitblick : WeitblickFest);
        var episoden = Math.Clamp(episodenUeberschreiben ?? e.Episoden, 1, 1000);
        var lagen = LagenZahl(grund.Grenzen.Fein);
        var q = new double[lagen, Aktionen];
        var besuche = new int[lagen];
        if (weiter is not null)
        {
            Array.Copy(weiter.Q, q, q.Length);
            Array.Copy(weiter.Besuche, besuche, besuche.Length);
        }
        var zufall = new Random(12345);        // fester Startwert: derselbe Lauf gibt dasselbe Ergebnis
        var schritte = weiter?.Schritte ?? 0;

        for (var ep = 0; ep < episoden; ep++)
        {
            // Neugier fällt von 35 % auf 3 % – erst ausprobieren, dann ausnutzen
            var anfang = weiter is null ? NeugierStart : (NeugierStart + NeugierEnde) / 2;
            var neugier = anfang + (NeugierEnde - anfang) * ep / Math.Max(1, episoden - 1.0);
            var haelt = false;
            double stueck = 0, geld = 1, einstand = 0;

            for (var i = erste; i < letzte; i++)
            {
                var kurs = k[i].Close;
                if (kurs <= 0) continue;
                var wertVorher = geld + stueck * kurs;
                if (wertVorher <= 0) break;
                var gewinnPct = haelt && einstand > 0 ? (kurs - einstand) / einstand * 100 : 0;
                if (Lage(grund, i, haelt, gewinnPct) is not int lage) continue;

                var aktion = zufall.NextDouble() < neugier
                    ? zufall.Next(Aktionen)
                    : Beste(q, lage);

                // Handeln – im Training immer die ganze Position, Gebühr sofort abgezogen
                if (aktion == 1 && !haelt)
                {
                    stueck = geld * (1 - gebuehrAnteil) / kurs;
                    geld = 0;
                    einstand = kurs * (1 + gebuehrAnteil);
                    haelt = true;
                }
                else if (aktion == 2 && haelt)
                {
                    geld = stueck * kurs * (1 - gebuehrAnteil);
                    stueck = 0;
                    einstand = 0;
                    haelt = false;
                }

                var naechsterKurs = k[i + 1].Close;
                if (naechsterKurs <= 0) continue;
                var wertNachher = geld + stueck * naechsterKurs;
                // ── Die Belohnung ist der LOGARITHMISCHE Schrittertrag, nicht der schlichte ──
                //
                // Das ist kein Feinschliff, sondern macht aus dem Ziel des Lerners erst das, was
                // gemeint ist. Ein Q-Lerner maximiert die Summe seiner Belohnungen. Summiert man
                // schlichte Prozentschritte, ergibt das NICHT das Endvermögen: +50 % und dann
                // −50 % sind in Prozentschritten zusammen null, in Wirklichkeit aber ein Viertel
                // des Geldes weg. Der Lerner hielt diesen Weg also für kostenlos.
                //
                // Logarithmische Schritte addieren sich dagegen exakt zum Endvermögen:
                // Σ ln(W₁/W₀) = ln(W_Ende/W_Start). Damit heißt „Summe der Belohnungen maximieren“
                // wortwörtlich „am Ende das meiste Geld haben“ – und schwankende Wege, die Kapital
                // auffressen, werden endlich korrekt bestraft statt belohnt.
                //
                // Für kleine Schritte sind beide fast gleich (ln(1+x) ≈ x), der Unterschied wächst
                // mit der Schwankung. Genau dort, wo bisher die größten Fehlentscheidungen lagen.
                if (!(wertVorher > 0) || !(wertNachher > 0)) continue;
                var belohnung = Math.Log(wertNachher / wertVorher) * 100;

                var gewinnNeu = haelt && einstand > 0 ? (naechsterKurs - einstand) / einstand * 100 : 0;
                var naechsteLage = Lage(grund, i + 1, haelt, gewinnNeu);
                var zukunft = naechsteLage is int nl ? Math.Max(q[nl, 0], Math.Max(q[nl, 1], q[nl, 2])) : 0;

                q[lage, aktion] += Lernrate * (belohnung + abzinsung * zukunft - q[lage, aktion]);
                besuche[lage]++;
                schritte++;
            }
        }

        if (schritte < 200) return null;
        var neuGelernt = schritte - (weiter?.Schritte ?? 0);
        if (neuGelernt < 1 && weiter is null) return null;
        return new BoersenQModell
        {
            Q = q, Besuche = besuche, Episoden = episoden, Gesamt = (weiter?.Gesamt ?? 0) + episoden, Schritte = schritte,
            Lagen = besuche.Count(b => b > 0), Gelernt = zeit,
            // Die Einteilung reist mit der Tabelle – sonst weiß beim Befragen niemand mehr,
            // welche Marktlage Zeile 137 bedeutet.
            Grenzen = grund.Grenzen,
        };
    }

    // ───────────────────────────── Das Mitschieben ─────────────────────────────

    /// <summary>
    /// Alle wie viel Takte neu gelernt wird: der Wunsch aus der Einstellung, aber höchstens
    /// <paramref name="maxLernen"/> Durchgänge im ganzen Abschnitt – sonst dauert ein Training
    /// Minuten statt Sekunden.
    /// </summary>
    public static int NeuAlle(int wunsch, int takte, int maxLernen)
    {
        var neuAlle = Math.Clamp(wunsch, 1, 250);
        return takte / neuAlle > maxLernen ? (int)Math.Ceiling((double)takte / maxLernen) : neuAlle;
    }

    /// <summary>
    /// Schiebt die Tabelle einmal entlang der Kursreihe mit und hebt jeden Stand auf: ab welchem
    /// Takt welche Tabelle gilt. Jede davon kennt nur Kurse vor ihrem Takt.
    ///
    /// <para>Der Sinn des Aufhebens: Eine Tabelle hängt an Kursen, Gedächtnis und Gebühr – nicht an
    /// Notbremse, Verkaufsanteil, Pause oder Kauffreude. Wer 96 solche Einstellungen vergleicht,
    /// lernt deshalb einmal und spielt 96-mal, und das Ergebnis ist auf die Stelle dasselbe, als
    /// hätte er jedes Mal neu gelernt.</para>
    /// </summary>
    /// <param name="bisher">Ein früheres Stück derselben Reihe, das hier fortgesetzt wird.</param>
    public static (int Ab, BoersenQModell Modell)[] Mitschieben(IReadOnlyList<Kerze> k, BoersenGrundlage grund, int von, int bis,
        BoersenQLernen q, double gebuehrAnteil, int neuAlle, (int Ab, BoersenQModell Modell)[]? bisher = null)
    {
        var aus = new List<(int Ab, BoersenQModell Modell)>(bisher ?? []);
        var wissen = BoersenGrundwissen.Fuer(k, grund, von, q, gebuehrAnteil);
        var modell = aus.Count > 0 ? aus[^1].Modell.Eigen ?? aus[^1].Modell : null;
        var zuletzt = aus.Count > 0 ? aus[^1].Ab : 0;
        for (var i = von; i < bis; i++)
        {
            // Solange der Verlauf zum Lernen nicht reicht, wird es in jedem Takt neu versucht.
            if (modell is not null && i - zuletzt < neuAlle) continue;
            if (k[i].Close <= 0) continue;
            var neu = Lernen(k, i, q, gebuehrAnteil, k[i].Ts, weiter: modell,
                episodenUeberschreiben: modell is null ? null : Math.Max(5, q.Episoden / 8), grund: grund);
            zuletzt = i;
            if (neu is not null) { modell = neu; aus.Add((i, BoersenGrundwissen.Mischen(neu, wissen))); }
        }
        return [.. aus];
    }

    // ───────────────────────────── Die Entscheidung ─────────────────────────────

    /// <summary>
    /// Nur die Handlung (0 halten, 1 kaufen, 2 verkaufen) – ohne Q-Werte und ohne Worte. Für
    /// Massenrechnungen, wo jede Zuteilung eines Feldes ins Gewicht fällt. Dieselbe Regel wie
    /// <see cref="Entscheiden"/>; „kaufen“ heißt auch hier „nachkaufen“, wenn er schon hält.
    /// </summary>
    public static int Handlung(BoersenQModell m, BoersenGrundlage grund, int i, bool haelt, double gewinnPct,
        double kaufFreude = 0) =>
        Lage(grund, i, haelt, gewinnPct) is int lage ? Zug(m, lage, haelt, kaufFreude) : 0;

    /// <summary>
    /// Wie <see cref="Handlung"/>, sagt aber zusätzlich, ob er diese Lage beim Lernen <b>je gesehen
    /// hat</b>.
    ///
    /// <para>Das ist die Antwort auf „wieso handelt er im Prüfteil kaum noch?“. Eine Lage ohne
    /// Besuche ist für ihn kein Signal – weder zum Kaufen (siehe <see cref="Einstieg"/>) noch zum
    /// Verkaufen (siehe <see cref="Zug"/>, dort steht <c>m.Besuche[lage] &gt; 0</c>). Er tut dann
    /// nichts, nicht weil Nichtstun sich gelohnt hätte, sondern weil er keine Meinung hat.</para>
    ///
    /// <para>Im Lernteil kommt das kaum vor – dort stammen die Lagen ja aus denselben Kursen. Im
    /// Prüfteil dagegen oft, und bis zum 25.12.2026 stand davon nirgends eine Zahl: Man sah nur
    /// „drei Handel“ und konnte nicht unterscheiden, ob er abwartete oder ratlos war.</para>
    /// </summary>
    public static (int Aktion, bool Unbekannt) HandlungMitKenntnis(BoersenQModell m, BoersenGrundlage grund,
        int i, bool haelt, double gewinnPct, double kaufFreude = 0)
    {
        if (Lage(grund, i, haelt, gewinnPct) is not int lage) return (0, true);
        // Gefragt wird dieselbe Zeile, die Zug() befragt: beim Einstieg die Lage „kein Bestand“.
        var gefragt = haelt ? lage : lage - lage % LagenJeBild;
        return (Zug(m, lage, haelt, kaufFreude), m.Besuche[gefragt] == 0);
    }

    /// <summary>
    /// <b>Die</b> Entscheidungsregel – eine Stelle für Motor, Probelauf, Training, Korb und Mischer.
    ///
    /// <para><b>Ohne Bestand</b> gibt es nur zwei Möglichkeiten, einsteigen oder draußen bleiben;
    /// die Frage beantwortet <see cref="Einstieg"/>.</para>
    ///
    /// <para><b>Mit Bestand</b> wird zuerst gefragt, ob er verkaufen will – das hat immer Vorrang.
    /// Sonst entscheidet noch einmal <see cref="Einstieg"/>, diesmal übers Nachkaufen, und zwar
    /// ausdrücklich für die Lage <i>ohne</i> Bestand. Der Grund: Gelernt wird in einer Welt mit
    /// genau einer Position, ganz drin oder ganz draußen (siehe <see cref="Lernen"/>). „Kaufen,
    /// während ich schon halte“ bewirkt dort nichts und wird nur von Neugier-Zügen gestreift – der
    /// Eintrag steht am Ende etwa gleichauf mit „halten“, und wer vorn liegt, ist Rauschen. Ob das
    /// Kursbild zum Einsteigen taugt, hat er dagegen gut gelernt, eben ohne Bestand. Die Stufen
    /// sagen dann, wie viel Geld das wert ist; sie sind eine Regel über dem Lerner, wie Notbremse
    /// und Pause.</para>
    /// </summary>
    private static int Zug(BoersenQModell m, int lage, bool haelt, double kaufFreude)
    {
        if (haelt && m.Besuche[lage] > 0 && Beste(m.Q, lage) == 2) return 2;
        return Einstieg(m, lage - lage % LagenJeBild, kaufFreude) ? 1 : 0;
    }

    /// <summary>
    /// Taugt dieses Kursbild zum Einstieg? Gefragt wird die Lage „kein Bestand“. Eine Lage, die er
    /// beim Lernen nie gesehen hat, zählt nie als Kaufsignal.
    ///
    /// <para><b>Kauffreude.</b> Der Lerner rechnet die Gebühr mit. In feinen Takten oder bei kleinen
    /// Stufen kostet ein Hin und Zurück mehr, als der Kurs in mehreren Takten zurücklegt – dann
    /// lernt er, gar nicht zu handeln, und ein ganzer Abschnitt bleibt ohne einen einzigen Handel.
    /// Die Kauffreude (0 bis 100) lässt ihn trotzdem einsteigen, und zwar zuerst dort, wo die
    /// Entscheidung am knappsten war: 30 heißt, er nimmt von den Fällen, in denen er sonst draußen
    /// bliebe, die knappsten 30 Prozent mit (<see cref="BoersenQModell.Nachsicht"/>). 0 ändert
    /// nichts, 100 kauft immer, wenn er etwas sieht, das er kennt. Weil in Fällen gezählt wird und
    /// nicht in Kursprozenten, bedeutet dieselbe Zahl bei jedem Papier und Takt dasselbe.</para>
    ///
    /// <para><b>Ehrlich bleiben:</b> Das ist keine bessere Einsicht, sondern eine Übersteuerung.
    /// Jeder Handel kostet weiter Gebühr. Wollte er bei 0 nicht handeln, hatte er meistens
    /// recht.</para>
    /// </summary>
    private static bool Einstieg(BoersenQModell m, int leer, double kaufFreude)
    {
        if (m.Besuche[leer] <= 0) return false;
        var abstand = KaufAbstand(m.Q, leer);
        return abstand < 0 || (kaufFreude > 0 && abstand <= m.Nachsicht(kaufFreude));
    }

    /// <summary>
    /// Wie weit „kaufen“ in einer Lage ohne Bestand hinter „draußen bleiben“ liegt; negativ heißt,
    /// es liegt vorn. „Halten“ und „verkaufen“ sind hier dasselbe – es ist ja nichts da –, deshalb
    /// zählt der bessere der beiden Werte.
    /// </summary>
    internal static double KaufAbstand(double[,] q, int leer) => Math.Max(q[leer, 0], q[leer, 2]) - q[leer, 1];

    /// <summary>Die Handlung mit dem größten Q-Wert; bei Gleichstand gewinnt „halten“.</summary>
    private static int Beste(double[,] q, int lage)
    {
        var beste = 0;
        for (var a = 1; a < Aktionen; a++) if (q[lage, a] > q[lage, beste]) beste = a;
        return beste;
    }

    /// <summary>
    /// Die Entscheidung für den Takt <paramref name="i"/> samt den drei Q-Werten und der Lage in
    /// Worten. <c>Besuche</c> sagt, wie oft diese Lage beim Lernen überhaupt vorkam.
    /// </summary>
    public static (int Aktion, double[] Werte, int Lage, string Text, int Besuche)? Entscheiden(
        BoersenQModell m, IReadOnlyList<Kerze> k, int i, bool haelt, double gewinnPct, BoersenGrundlage? grund = null,
        double kaufFreude = 0)
    {
        // Ohne vorgerechnete Grundlage wird aus den Kerzen eingeteilt – aber mit den Grenzen des
        // Modells, nicht mit festen. Genau hier lag der Bruch: Das Modell wurde mit gemessenen
        // Grenzen gelernt und mit festen befragt.
        if ((grund is null ? Lage(k, i, haelt, gewinnPct, m.Grenzen) : Lage(grund, i, haelt, gewinnPct)) is not int lage)
            return null;
        // Beim Kaufen und Nachkaufen zählen die Werte ohne Bestand – die gehören dann auch ins Tagebuch.
        var aktion = Zug(m, lage, haelt, kaufFreude);
        var gefragt = aktion == 1 ? lage - lage % LagenJeBild : lage;
        var werte = new[] { m.Q[gefragt, 0], m.Q[gefragt, 1], m.Q[gefragt, 2] };
        return (aktion, werte, lage, LageText(lage, m.Grenzen.Fein), m.Besuche[gefragt]);
    }
}
