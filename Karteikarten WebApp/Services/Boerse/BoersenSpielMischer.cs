using System.Diagnostics;

namespace Karteikarten_WebApp.Services.Boerse;

// Der Satz-Mischer: „Antrainieren“ in groß.
//
// Statt nur drei Schwellen durchzuprobieren, mischt er alles, was an einem Satz-Agenten einstellbar
// ist, kreuzweise durch – bei feinem Raster über 700.000 vollständige Pläne – und macht aus dem
// Ergebnis eine fertige Vorlage zum Übernehmen: Sätze, Stufen und Verkaufsanteil in einem Stück.
//
// ───── Was gemischt wird ─────
//   • Gewinnziel über dem Einstand                      3 … 25 Prozent
//   • Verlustgrenze unter dem Einstand                  aus, 8 … 40 Prozent
//   • Nachkauf-Abstand                                  1 … 10 Prozent
//   • Gemessen am letzten Kauf oder am Bezugskurs       zwei Möglichkeiten
//   • Nachkauf-Einsatz: feste Stufe oder Anteil am Bestand  (0 / 50 / 100 Prozent)
//   • Schnellverkauf nach einem Anstieg im Zeitraum     aus oder drei Stärken
//   • Stufen (wie oft nachgekauft wird)                 1 … 8
//   • Verkaufsanteil                                    100 / 99 / 75 / 50 Prozent
//
// ───── Wie die Rechenleistung genutzt wird ─────
// Jeder Plan ist eine eigene, von allen anderen unabhängige Rechnung. Deshalb läuft die ganze
// Mischung über Parallel.For auf 16 Kernen (siehe MischLast, dort steht auch warum nur 16). Wie
// fein das Raster sein darf, wird vorher aus der Kernzahl und der Länge des Zeitraums ausgerechnet:
// Ein Durchlauf soll ein paar Sekunden dauern, nicht Minuten. Takte × Pläne ist das Maß dafür.
//
// ───── Warum eine feine Mischung allein nichts wert ist ─────
// Je mehr Pläne durchprobiert werden, desto sicherer findet sich einer, der genau zu den Launen
// dieses einen Zeitraums passt – und sonst zu nichts. Dagegen stehen hier drei Dinge:
//
//   1. Geteilt wird wie überall: Die ersten zwei Drittel suchen den Plan aus, auf dem letzten
//      Drittel wird er einmal nachgerechnet. Nur diese zweite Zahl zählt.
//   2. Der Lernteil wird zusätzlich in drei gleiche Stücke zerlegt und jeder Plan in jedem Stück
//      einzeln gemessen. Empfohlen wird nicht der Plan mit dem größten Ertrag, sondern der, der im
//      schlechtesten seiner drei Stücke am besten dasteht („zuverlässigste Vorlage“).
//   3. Angezeigt wird, was die hundert besten Pläne gemeinsam haben. Steht dort „58 von 100“, ist
//      die Entscheidung ein Münzwurf – das sieht man dann und glaubt der einen Zahl nicht mehr.

/// <summary>
/// Wie viel Last die drei Mischer auf dem Server machen dürfen – eine Stelle für alle.
///
/// Der Server hat zwar viele Kerne, aber er gehört nicht dem Mischer: Auf ihm läuft die Website,
/// und daneben liegen die lokalen KI-Modelle. Ein Knopfdruck, der sekundenlang <i>alle</i> Kerne
/// belegt, macht in dieser Zeit alles andere langsam. Deshalb rechnet ein Mischer bewusst nur auf
/// wenigen Kernen – und das Budget sorgt dafür, dass er trotzdem nach ein paar Sekunden fertig ist,
/// indem er dann eben ein gröberes Raster nimmt.
/// </summary>
internal static class MischLast
{
    /// <summary>
    /// So viele Kerne darf eine Rechnung benutzen. Am 25.12.2026 von 16 auf 48 verdreifacht.
    ///
    /// <para>Die Zahl ist nicht geraten, sie steht in der Tabelle darunter: Der Q-Lerner – und
    /// der ist es, der beim Kauftraining die Zeit frisst – geht von 16 auf 64 Kernen von
    /// 0,60 s auf 0,32 s herunter. 48 liegt noch im Bereich, in dem es sich lohnt.</para>
    ///
    /// <para><b>Mehr wäre nicht besser.</b> Der Lern-Mischer wird auf 192 Kernen sogar wieder
    /// langsamer (3,2 s auf 64, 4,1 s auf 192): Er legt beim Lernen unablässig kleine Felder an,
    /// und das Aufräumen dieses Speichers ist eine gemeinsame Engstelle, die kein weiterer Kern
    /// beschleunigt. Deshalb 48 und nicht alle 192, die die Maschine hat.</para>
    /// </summary>
    internal static int Kerne { get; set; } = Math.Clamp(Environment.ProcessorCount, 1, 48);

    // Budget je Kern, eingemessen (nicht hergeleitet): So groß, dass ein Durchlauf auf 16 Kernen
    // dieses Servers ein bis fünf Sekunden braucht. Die Einheiten sind je Mischer andere
    // „Rechenschritte“, deshalb drei verschiedene Zahlen – vergleichbar sind sie nur mit sich selbst.
    //
    // Gemessene Skalierung derselben Arbeitsmenge (2 Jahre Tagestakt, Kerne → Dauer):
    //   Satz-Mischer, 2,9 Mio Pläne:  4 → 4,8 s | 16 → 1,7 s | 64 → 0,53 s | 192 → 0,27 s
    //   Q-Mischer, 34 560 Pläne:      4 → 1,3 s | 16 → 0,60 s | 64 → 0,32 s | 192 → 0,21 s
    //   Lern-Mischer, 737 280 Pläne:  4 → 6,6 s | 16 → 5,3 s | 64 → 3,2 s | 192 → 4,1 s (!)
    // Der Lern-Mischer skaliert also kaum und wird auf allen Kernen sogar wieder langsamer: Er legt
    // beim Lernen unablässig kleine Felder an, und das Aufräumen dieses Speichers ist eine gemeinsame
    // Engstelle, die kein Kern mehr beschleunigt. Bei den beiden Lernern kosten 16 statt 192 Kerne
    // deshalb fast nichts – nur beim Satz-Mischer sind es gut fünf Sekunden statt einer halben.
    /// <summary>Satz-Mischer: Takt-Schritte einer Plan-Durchrechnung.</summary>
    internal static long SaetzeJeKern { get; set; } = 300_000_000;
    /// <summary>Q-Mischer: Lernschritte des Q-Lerners.</summary>
    internal static long QJeKern { get; set; } = 30_000_000;
    /// <summary>Lern-Mischer: Rechenschritte des Lern-Agenten.</summary>
    internal static long LernJeKern { get; set; } = 360_000_000;
}

public sealed partial class BoersenSpiel
{
    /// <summary>Ein vollständiger Plan: alles, was ein Satz-Agent einstellbar hat.</summary>
    /// <param name="Verlust">0 = keine Verlustgrenze.</param>
    /// <param name="AufLetztenKauf">true: Nachkauf misst am letzten Kauf, false: am Bezugskurs.</param>
    /// <param name="NachkaufAnteil">0 = fester Einsatz je Stufe, sonst Prozent des eigenen Bestands.</param>
    /// <param name="SchnellProzent">0 = kein Schnellverkauf.</param>
    private readonly record struct MischPlan(
        double Ziel, double Verlust, double Nachkauf, bool AufLetztenKauf, double NachkaufAnteil,
        double SchnellProzent, double SchnellSek, string SchnellText, int SchnellTakte,
        int Stufen, double VerkaufAnteil, double Schwelle = 0, bool AufHoch = false);

    /// <summary>Ergebnis eines Plans auf einem Abschnitt.</summary>
    /// <param name="ImMarkt">Welcher Teil des Geldes im Mittel im Markt war, 0 bis 1. Nur wenn ein Buch mitläuft, die Suche braucht es nicht.</param>
    /// <param name="MaxImMarkt">Wie viel Geld höchstens gleichzeitig im Markt war – das eigentliche Risiko.</param>
    private readonly record struct MischLauf(
        double Endwert, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen, int Schnell,
        double MaxImMarkt, double ImMarkt);

    /// <summary>
    /// Das Raster, aus dem die Pläne entstehen. Die Pläne selbst werden nie alle gleichzeitig im
    /// Speicher gehalten, sondern aus ihrer laufenden Nummer ausgerechnet (Stellenwertsystem) –
    /// bei 700.000 Plänen spart das einige hundert Megabyte.
    /// </summary>
    private sealed class MischRaster
    {
        public required string Name { get; init; }
        public required double[] Ziel { get; init; }
        public required double[] Verlust { get; init; }
        public required double[] Nachkauf { get; init; }
        public required double[] NachkaufAnteil { get; init; }
        public required double[] VerkaufAnteil { get; init; }
        public required int[] Stufen { get; init; }
        /// <summary>
        /// Schnellverkauf: Anstieg in Prozent innerhalb von so vielen Sekunden, dazu der Wortlaut
        /// für den fertigen Satz. Prozent 0 = aus. Der Wortlaut steht hier ausgeschrieben, damit der
        /// Satz-Übersetzer genau denselben Zeitraum wieder herausliest („den letzten 24 Stunden“
        /// statt „dem letzten Tag“).
        /// </summary>
        public required (double Prozent, double Sek, string Text)[] Schnell { get; init; }
        /// <summary>Wie viele Sekunden ein Takt im gemessenen Kursverlauf wirklich dauert.</summary>
        public required double SekJeTakt { get; init; }

        public long Anzahl => (long)Ziel.Length * Verlust.Length * Nachkauf.Length * NachkaufAnteil.Length
            * VerkaufAnteil.Length * Stufen.Length * Schnell.Length;

        /// <summary>Den Plan mit der laufenden Nummer <paramref name="i"/> zusammensetzen.</summary>
        public MischPlan Plan(long i)
        {
            var ziel = Ziel[i % Ziel.Length]; i /= Ziel.Length;
            var verlust = Verlust[i % Verlust.Length]; i /= Verlust.Length;
            var nachkauf = Nachkauf[i % Nachkauf.Length]; i /= Nachkauf.Length;
            var anteil = NachkaufAnteil[i % NachkaufAnteil.Length]; i /= NachkaufAnteil.Length;
            var verkauf = VerkaufAnteil[i % VerkaufAnteil.Length]; i /= VerkaufAnteil.Length;
            var stufen = Stufen[i % Stufen.Length]; i /= Stufen.Length;
            var (sp, ss, st) = Schnell[i % Schnell.Length]; i /= Schnell.Length;
            // Gemessen wird immer am 52-Wochen-Hoch. Bis zum 27.12.2026 galten Bezugskurs oder letzter Kauf: Die stehen still, und stieg der
            // Kurs von Anfang an, kaufte der Plan nie. In 27 von 108 Fällen gab es keinen einzigen Handel, jetzt in keinem, bei gleichem Ertrag.
            return new MischPlan(ziel, verlust, nachkauf, false, anteil, sp, ss, st,
                sp > 0 ? Math.Max(1, (int)Math.Round(ss / Math.Max(1, SekJeTakt))) : 0, stufen, verkauf, AufHoch: true);
        }
    }

    /// <summary>Die drei Raster – vom feinsten zum gröbsten. Genommen wird das feinste, das in die Zeit passt.</summary>
    private static MischRaster[] MischRaster_Bauen(bool feinerTakt, double sekJeTakt, bool fest = false)
    {
        // Der Schnellverkauf misst in Kalenderzeit, weil der fertige Satz das auch tut
        // („in den letzten 3 Tagen“). Im Stundentakt sind kurze Zeiträume sinnvoll, im Tagestakt lange.
        (double, double, string)[] schnellFein = feinerTakt
            ? [(0, 0, ""), (2, 3 * 3600, "den letzten 3 Stunden"), (4, 12 * 3600, "den letzten 12 Stunden"),
               (6, 24 * 3600, "den letzten 24 Stunden")]
            : [(0, 0, ""), (3, 3 * 86400, "den letzten 3 Tagen"), (6, 7 * 86400, "den letzten 7 Tagen"),
               (10, 14 * 86400, "den letzten 14 Tagen")];
        (double, double, string)[] schnellMittel = [schnellFein[0], schnellFein[1], schnellFein[3]];
        (double, double, string)[] schnellGrob = [schnellFein[0], schnellFein[2]];

        return
        [
            // Das feinste Raster: knapp drei Millionen vollständige Pläne. Auf einem Server mit
            // vielen Kernen ist das eine Sache von Sekunden – siehe die Budget-Rechnung unten.
            new MischRaster
            {
                Name = "sehr fein", SekJeTakt = sekJeTakt, Schnell = schnellFein,
                Ziel = [3, 3.5, 4, 4.5, 5, 5.5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 18, 20, 25],
                Verlust = [0, 6, 8, 10, 11, 12, 14, 16, 20, 25, 30, 40],
                Nachkauf = [0.75, 1, 1.25, 1.5, 2, 2.5, 3, 3.5, 4, 5, 7, 10],
                NachkaufAnteil = fest ? [0] : [0, 33, 50, 100],
                Stufen = [1, 2, 3, 4, 5, 6, 8],
                VerkaufAnteil = [100, 99, 90, 75, 50],
            },
            new MischRaster
            {
                Name = "fein", SekJeTakt = sekJeTakt, Schnell = schnellFein,
                Ziel = [3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20, 25],
                Verlust = [0, 8, 10, 12, 14, 16, 20, 25, 30, 40],
                Nachkauf = [1, 1.5, 2, 2.5, 3, 4, 5, 7, 10],
                NachkaufAnteil = fest ? [0] : [0, 50, 100],
                Stufen = [1, 2, 3, 4, 6, 8],
                VerkaufAnteil = [100, 99, 75, 50],
            },
            new MischRaster
            {
                Name = "mittel", SekJeTakt = sekJeTakt, Schnell = schnellMittel,
                Ziel = [3, 5, 6, 8, 10, 12, 16, 20, 25],
                Verlust = [0, 10, 12, 16, 20, 30],
                Nachkauf = [1.5, 2, 3, 4, 5, 7],
                NachkaufAnteil = fest ? [0] : [0, 100],
                Stufen = [1, 3, 4, 6],
                VerkaufAnteil = [100, 99, 75],
            },
            new MischRaster
            {
                Name = "grob", SekJeTakt = sekJeTakt, Schnell = schnellGrob,
                Ziel = [4, 6, 10, 15, 25],
                Verlust = [0, 12, 20, 30],
                Nachkauf = [2, 3, 5, 10],
                NachkaufAnteil = fest ? [0] : [0, 100],
                Stufen = [1, 3, 6],
                VerkaufAnteil = [100, 75],
            },
        ];
    }

    /// <summary>Nur das Nötigste je Plan – bei Hunderttausenden Plänen zählt jedes Byte.</summary>
    private readonly record struct MischPunkt(long Nummer, double Endwert, double Schlechtestes, float Rueckschlag, int Kaeufe, double Abstand);

    /// <summary>
    /// Spielt einen vollständigen Plan auf dem Abschnitt <paramref name="von"/>..<paramref name="bis"/>
    /// durch. Dieselbe Rechnung wie im Ernstfall, nur ohne Parser: Verkaufssätze zuerst (Gewinnziel,
    /// dann Verlustgrenze, dann Schnellverkauf), danach der Nachkauf.
    /// </summary>
    /// <param name="signal">
    /// Die Zuversicht des Lern-Agenten je Takt (Lern-Mischer). Ist sie da, kauft der Plan nicht nach
    /// einem Kursrückgang, sondern sobald die Zuversicht <c>p.Schwelle</c> erreicht.
    /// </param>
    /// <param name="rest">Reicht das Geld nach einem Verlust nicht mehr für eine ganze Stufe, wird mit dem Rest gekauft (ab einer halben Stufe).</param>
    private MischLauf MischSpielen(BoersenStand s, IReadOnlyList<Kerze> kerzen, int von, int bis,
        in MischPlan p, double start, double einsatz, string typ, double[]? signal = null, double[]? hoch = null, BoersenHandelsBuch? buch = null, bool rest = false, double[]? werte = null)
    {
        var geld = start;
        double menge = 0, kosten = 0;
        double? letzterKauf = null;
        var bezug = kerzen[von].Close;
        var stufe = 0;
        int kaeufe = 0, verkaeufe = 0, notbremsen = 0, schnell = 0;
        double spitze = start, rueckschlag = 0, maxImMarkt = 0, imMarkt = 0;
        var sofort = BoersenBremse.Sofort && p.Verlust > 0;

        for (var i = von; i < bis; i++)
        {
            var kurs = kerzen[i].Close;
            if (kurs <= 0) continue;

            if (menge > Eps)
            {
                var einstand = kosten / menge;
                var grund = 0;                                        // 1 = Ziel, 2 = Verlust, 3 = schnell
                if (sofort && BoersenBremse.Kurs(kerzen[i], einstand * (1 - p.Verlust / 100)) is { } mitten) (grund, kurs) = (2, mitten);
                else if (kurs >= einstand * (1 + p.Ziel / 100)) grund = 1;
                else if (p.Verlust > 0 && kurs <= einstand * (1 - p.Verlust / 100)) grund = 2;
                else if (p.SchnellTakte > 0 && i - p.SchnellTakte >= 0
                    && kerzen[i - p.SchnellTakte].Close > 0
                    && kurs >= kerzen[i - p.SchnellTakte].Close * (1 + p.SchnellProzent / 100)) grund = 3;

                if (grund > 0)
                {
                    // Kleine Reste gehen mit raus, wie im Training: Sonst kostet jeder Mini-Verkauf die volle Gebühr. Bei Salzgitter waren
                    // das 99 von 177 Handeln.
                    var teil = menge * BoersenStufen.Anteil(menge, p.VerkaufAnteil, kurs, einsatz) / 100.0;
                    if (menge - teil <= Eps) teil = menge;
                    var brutto = teil * kurs;
                    buch?.Verkauf(0, i, kurs, brutto, teil / menge * 100, grund == 1 ? "Gewinnziel" : grund == 2 ? "Verlustgrenze" : "Schnellverkauf");
                    geld += brutto - Gebuehr(s, brutto);
                    kosten -= kosten * Math.Min(1, teil / menge);
                    var vorher = menge;
                    menge -= teil;
                    if (menge <= Eps) { menge = 0; kosten = 0; }
                    // Bleibt weniger als ein Zwanzigstel liegen, gilt die Runde als beendet.
                    if (menge <= vorher * 0.05) { stufe = 0; letzterKauf = null; bezug = kurs; }
                    // Sonst Teilverkauf: Die Stufen folgen dem Bestand, sonst könnte nach einem
                    // Verkauf von 50 Prozent nie wieder nachgekauft werden.
                    else stufe = (int)Math.Floor(stufe * (menge / vorher));
                    verkaeufe++;
                    if (grund == 2) notbremsen++;
                    else if (grund == 3) schnell++;
                    goto Bewerten;
                }
            }

            if (stufe < p.Stufen)
            {
                var messlatte = p.AufHoch && hoch is not null ? hoch[i] : p.AufLetztenKauf ? letzterKauf ?? bezug : bezug;
                var kaufen = signal is not null
                    ? signal[i] >= p.Schwelle
                    : messlatte > 0 && kurs <= messlatte * (1 - p.Nachkauf / 100);
                if (kaufen)
                {
                    // Anteil am Bestand nur, wenn schon etwas da ist – sonst käme die erste Stufe nie.
                    var betrag = p.NachkaufAnteil > 0 && menge > Eps
                        ? menge * kurs * p.NachkaufAnteil / 100.0 : rest && geld < einsatz && geld >= einsatz / 2 ? geld : einsatz;
                    var stueck = AgentStueck(s, betrag, kurs, typ);
                    var brutto = stueck * kurs;
                    var gebuehr = Gebuehr(s, brutto);
                    if (stueck > Eps && brutto + gebuehr <= geld + 0.005)
                    {
                        geld -= brutto + gebuehr;
                        menge += stueck;
                        kosten += brutto + gebuehr;
                        letzterKauf = kurs;
                        buch?.Kauf(0, i, kurs, brutto);
                        stufe++; kaeufe++;
                        if (kosten > maxImMarkt) maxImMarkt = kosten;
                    }
                }
            }

        Bewerten:
            kurs = kerzen[i].Close;   // nach einem Verkauf mitten im Takt zählt der Rest zum Schlusskurs
            var wert = geld + menge * kurs;
            if (buch is not null && wert > 0) imMarkt += menge * kurs / wert;
            if (werte is not null) werte[i - von] = wert;
            if (wert > spitze) spitze = wert;
            if (spitze > 0) rueckschlag = Math.Max(rueckschlag, (spitze - wert) / spitze * 100);
        }
        return new MischLauf(geld + menge * kerzen[bis - 1].Close, rueckschlag, kaeufe, verkaeufe,
            notbremsen, schnell, maxImMarkt, imMarkt / Math.Max(1, bis - von));
    }

    /// <summary>Die Sätze, die aus einem Plan werden – genau so, wie der Parser sie wieder liest.</summary>
    private static string[] MischSaetze(in MischPlan p)
    {
        var aus = new List<string>(4)
        {
            $"Verkaufen, wenn der Kurs {Fmt(p.Ziel)} Prozent über meinem Einstand liegt",
        };
        if (p.Verlust > 0)
            aus.Add($"Verkaufen, wenn der Kurs {Fmt(p.Verlust)} Prozent unter dem Einstand liegt");
        if (p.SchnellProzent > 0)
            aus.Add($"Verkaufen, wenn der Kurs in {p.SchnellText} um {Fmt(p.SchnellProzent)} Prozent gestiegen ist");
        if (p.Schwelle > 0)
        {
            // Lern-Mischer: Der Kaufsatz hängt an der Zuversicht, nicht am Kursrückgang.
            aus.Add($"Kaufen, wenn die Zuversicht über {Fmt(p.Schwelle)} Prozent liegt");
            return [.. aus];
        }
        var woran = p.AufHoch ? "dem 52-Wochen-Hoch" : p.AufLetztenKauf ? "dem letzten Kauf" : "dem Bezugskurs";
        aus.Add(p.NachkaufAnteil > 0
            ? $"Nachkaufen von {Fmt(p.NachkaufAnteil)} Prozent des Bestands, wenn der Kurs {Fmt(p.Nachkauf)} Prozent unter {woran} liegt"
            : $"Kaufen, wenn der Kurs {Fmt(p.Nachkauf)} Prozent unter {woran} liegt");
        return [.. aus];
    }

    /// <summary>
    /// Mischt alle Einstellungen kreuzweise durch und macht aus dem Ergebnis drei fertige Vorlagen.
    /// Rechnet nur – ändert weder Depot noch Agent.
    /// </summary>
    /// <param name="rasterWunsch">
    /// Vom Nutzer gewählte Schrittweite („grob“, „mittel“, „fein“, „sehr fein“) oder null für die
    /// selbstgewählte. Gröber als die selbstgewählte geht immer; feiner nur bis zum Achtfachen des
    /// Budgets, sonst wartet er Minuten statt Sekunden.
    /// </param>
    /// <param name="fest">Jeder Plan hat denselben Gesamtbetrag <paramref name="start"/> und teilt ihn auf seine Stufen auf; der Einsatz je Stufe gilt dann nicht.</param>
    private object MischVorschlag(BoersenStand s, List<Kerze> kerzen, int beginn, int grenze,
        double start, double einsatz, string typ, BoersenTakt.Info takt, string? rasterWunsch = null, bool fest = false)
    {
        var uhr = Stopwatch.StartNew();
        var kerne = MischLast.Kerne;
        var takteLern = grenze - beginn;

        // Wie viele Sekunden ein Takt in diesen Kursen wirklich hat (Wochenenden eingerechnet) –
        // damit „in den letzten 3 Tagen“ im Satz und in der Rechnung dasselbe bedeutet.
        var sekJeTakt = kerzen.Count > 1
            ? Math.Max(1, (kerzen[^1].Ts - kerzen[0].Ts) / (kerzen.Count - 1))
            : takt.KalenderSek;

        // Das feinste Raster nehmen, dessen Rechenaufwand in ein paar Sekunden passt. Maß ist
        // „Pläne × Takte“; jeder Plan wird zweimal gerechnet (ganzer Lernteil und drei Drittel).
        var budget = (long)kerne * MischLast.SaetzeJeKern;
        var raster = MischRaster_Bauen(takt.Fein, sekJeTakt, fest);
        double JeStufe(in MischPlan p) => fest ? start / p.Stufen : einsatz;
        var gewaehltesRaster = raster[^1];
        foreach (var r in raster)
            if (r.Anzahl * takteLern * 2 <= budget) { gewaehltesRaster = r; break; }
        if (!string.IsNullOrWhiteSpace(rasterWunsch))
        {
            var wunsch = Array.Find(raster, r => string.Equals(r.Name, rasterWunsch.Trim(),
                StringComparison.OrdinalIgnoreCase));
            if (wunsch is not null && (wunsch.Anzahl <= gewaehltesRaster.Anzahl
                || wunsch.Anzahl * takteLern * 2 <= budget * 8))
                gewaehltesRaster = wunsch;
        }
        var anzahl = (int)Math.Min(gewaehltesRaster.Anzahl, int.MaxValue);

        // Drei gleich lange Stücke des Lernteils – jeder Plan muss in jedem einzeln bestehen.
        var drittel = takteLern / 3;
        var stuecke = new (int Von, int Bis)[]
        {
            (beginn, beginn + drittel),
            (beginn + drittel, beginn + 2 * drittel),
            (beginn + 2 * drittel, grenze),
        };

        // Das 52-Wochen-Hoch je Takt, nur aus Kursen bis dahin. Beim Start gibt es Vorlauf; reicht er kein Jahr zurück, gilt, was da ist.
        var hoch = new double[kerzen.Count];
        for (int i = 0, ab = 0; i < kerzen.Count; i++)
        {
            while (kerzen[i].Ts - kerzen[ab].Ts > 365 * 86400) ab++;
            for (var j = ab; j <= i; j++) if (kerzen[j].High > hoch[i]) hoch[i] = kerzen[j].High;
            if (hoch[i] <= 0) hoch[i] = kerzen[i].Close;
        }

        var punkte = new MischPunkt[anzahl];
        Parallel.For(0, anzahl, new ParallelOptions { MaxDegreeOfParallelism = kerne }, i =>
        {
            var plan = gewaehltesRaster.Plan(i);
            var ganz = MischSpielen(s, kerzen, beginn, grenze, plan, start, JeStufe(plan), typ, hoch: hoch, rest: fest);
            double schlechtestes = double.MaxValue, abstand = double.MaxValue;
            foreach (var (v, b) in stuecke)
            {
                if (b - v < 5) continue;
                var teil = MischSpielen(s, kerzen, v, b, plan, start, JeStufe(plan), typ, hoch: hoch, rest: fest);
                schlechtestes = Math.Min(schlechtestes, teil.Endwert);
                abstand = Math.Min(abstand, teil.Endwert - start * kerzen[b - 1].Close / kerzen[v].Close);
            }
            punkte[i] = new MischPunkt(i, ganz.Endwert,
                schlechtestes == double.MaxValue ? ganz.Endwert : schlechtestes, (float)ganz.Rueckschlag, ganz.Kaeufe,
                abstand == double.MaxValue ? ganz.Endwert : abstand);
        });

        // ── Die drei Vorlagen aussuchen ──
        // Bei Millionen Plänen wird nicht sortiert, sondern durchgezählt: Sortieren würde die
        // Liste ein zweites Mal in den Speicher legen.
        // Ein Plan, der im Lernteil kaum kauft, ist nicht erprobt. Er gewänne aber mit seinen 0 Prozent, sobald alle anderen in
        // einem Drittel im Minus liegen (bei Rheinmetall stand so ein Plan neben +1.554 Prozent). Nur wenn keiner kauft, bleiben alle.
        if (Array.FindAll(punkte, x => x.Kaeufe >= 2) is { Length: > 0 } erprobt) punkte = erprobt;
        var beste = punkte[0];
        var zuverlaessig = punkte[0];
        foreach (var x in punkte)
        {
            if (x.Endwert > beste.Endwert) beste = x;
            // Gemessen am Halten im selben Drittel. Bis zum 27.12.2026 zählte der bloße Ertrag, und dann gewann, wer kaum Geld einsetzte:
            // Mit 500 von 4.200 Euro im Markt kann ein Drittel nie schlecht aussehen. Im Prüfteil +2,1 ±1,6 und an 24 anderen Aktien +1,5 ±1,6 Punkte.
            if (x.Abstand > zuverlaessig.Abstand
                || (x.Abstand == zuverlaessig.Abstand && x.Endwert > zuverlaessig.Endwert))
                zuverlaessig = x;
        }
        // Ruhigste unter den guten: höchstens ein Viertel weniger Gewinn, aber kleinster Rückschlag.
        var schwelle = beste.Endwert > start ? start + (beste.Endwert - start) * 0.75 : beste.Endwert;
        var ruhig = beste;
        foreach (var x in punkte)
            if (x.Endwert >= schwelle && x.Rueckschlag < ruhig.Rueckschlag) ruhig = x;

        // Die hundert besten – für die Tabelle und für „was haben sie gemeinsam“.
        var spitzen = new List<MischPunkt>(400);
        var untergrenze = double.NegativeInfinity;
        foreach (var x in punkte)
        {
            if (spitzen.Count >= 100 && x.Endwert <= untergrenze) continue;
            spitzen.Add(x);
            if (spitzen.Count == 400)
            {
                spitzen.Sort((a, b) => b.Endwert.CompareTo(a.Endwert));
                spitzen.RemoveRange(100, spitzen.Count - 100);
                untergrenze = spitzen[^1].Endwert;
            }
        }
        spitzen.Sort((a, b) => b.Endwert.CompareTo(a.Endwert));
        if (spitzen.Count > 100) spitzen.RemoveRange(100, spitzen.Count - 100);

        var prozent = (double w) => start > 0 ? (w / start - 1) * 100 : 0;

        object Vorlage(MischPunkt pk, string warum)
        {
            var plan = gewaehltesRaster.Plan(pk.Nummer);
            var buch = new BoersenHandelsBuch();
            var lern = MischSpielen(s, kerzen, beginn, grenze, plan, start, JeStufe(plan), typ, hoch: hoch, buch: buch, rest: fest);
            var werte = new double[kerzen.Count - grenze];
            var pruef = MischSpielen(s, kerzen, grenze, kerzen.Count, plan, start, JeStufe(plan), typ, hoch: hoch, buch: buch, rest: fest, werte: werte);
            // Der Prüfteil Monat für Monat, der neueste zuerst: gleich lange Stücke von rund 30 Tagen
            var stuecke = Math.Clamp((int)Math.Round((kerzen[^1].Ts - kerzen[grenze].Ts) / 86400 / 30.4), 1, Math.Max(1, werte.Length / 4));
            var monate = Enumerable.Range(0, stuecke).Reverse().Select(n =>
            {
                var (a, b) = (n * (werte.Length - 1) / stuecke, (n + 1) * (werte.Length - 1) / stuecke);
                var davor = a == 0 ? start : werte[a];
                return new { ertrag = davor > 0 && werte[b] > 0 ? (werte[b] / davor - 1) * 100 : 0, halten = kerzen[grenze + a].Close > 0 ? (kerzen[grenze + b].Close / kerzen[grenze + a].Close - 1) * 100 : 0 };
            }).ToArray();
            return new
            {
                monate,
                diagramm = buch.Zeigen([("", "", kerzen)], beginn, grenze),
                warum,
                saetze = MischSaetze(plan),
                stufen = plan.Stufen, einsatz = Math.Round(JeStufe(plan), 2),
                verkaufAnteil = plan.VerkaufAnteil,
                ziel = plan.Ziel,
                verlust = plan.Verlust,
                nachkauf = plan.Nachkauf,
                nachkaufAnteil = plan.NachkaufAnteil,
                aufLetztenKauf = plan.AufLetztenKauf, aufHoch = plan.AufHoch,
                schnell = plan.SchnellProzent > 0
                    ? $"+{Fmt(plan.SchnellProzent)} % in {plan.SchnellText}" : null,
                lernErtrag = prozent(lern.Endwert), lernRueckschlag = lern.Rueckschlag,
                lernHandel = lern.Kaeufe + lern.Verkaeufe, lernKaeufe = lern.Kaeufe, lernNotbremsen = lern.Notbremsen, lernSchnell = lern.Schnell,
                // Wie viel Geld höchstens gleichzeitig im Markt war – Pläne mit vielen Stufen
                // verdienen mehr, weil sie mehr einsetzen. Das gehört nebeneinander.
                maxImMarkt = Math.Max(lern.MaxImMarkt, pruef.MaxImMarkt),
                schlechtestesDrittel = prozent(pk.Schlechtestes), schlechtesterAbstand = start > 0 ? pk.Abstand / start * 100 : 0,
                pruefErtrag = prozent(pruef.Endwert), pruefRueckschlag = pruef.Rueckschlag,
                pruefHandel = pruef.Kaeufe + pruef.Verkaeufe, pruefKaeufe = pruef.Kaeufe, pruefNotbremsen = pruef.Notbremsen,
                pruefSchnell = pruef.Schnell, pruefImMarkt = pruef.ImMarkt,
            };
        }

        // ── Was die hundert besten Pläne gemeinsam haben ──
        var hundert = spitzen.Select(x => gewaehltesRaster.Plan(x.Nummer)).ToArray();
        string Mehrheit(Func<MischPlan, bool> pruefung, string jaText, string neinText)
        {
            var ja = hundert.Count(pruefung);
            return ja * 2 >= hundert.Length
                ? $"{jaText} ({ja} von {hundert.Length})"
                : $"{neinText} ({hundert.Length - ja} von {hundert.Length})";
        }
        double Mitte(Func<MischPlan, double> wahl)
        {
            var sortiert = hundert.Select(wahl).OrderBy(x => x).ToArray();
            return sortiert[sortiert.Length / 2];
        }

        return new
        {
            gerechnet = anzahl,
            raster = gewaehltesRaster.Name,
            // Damit die Oberfläche sagen kann, welche Schrittweiten es überhaupt gibt und wie viele
            // Pläne jede bedeutet – statt den Nutzer raten zu lassen, was „fein“ heißt.
            rasterListe = raster.Select(r => new { name = r.Name, plaene = r.Anzahl }).ToList(),
            kerne,
            dauerMs = (int)uhr.ElapsedMilliseconds,
            start,
            empfohlen = Vorlage(zuverlaessig, "Auch in ihrem schwächsten Drittel des Lernteils am dichtesten am bloßen Halten oder darüber. Diese Auswahl hielt im Prüfteil am ehesten. Dass eine andere Vorlage dort trotzdem besser abschneidet, kommt vor: Der Prüfteil darf nicht mitwählen, sonst wäre er keine Prüfung mehr."),
            besteErtrag = Vorlage(beste, "Größter Ertrag im Lernteil. Genau diese Vorlage ist am ehesten auf die Vergangenheit zugeschnitten."),
            ruhigste = Vorlage(ruhig, "Fast so viel Ertrag, aber der kleinste Rückschlag zwischendurch."),
            gleich = new
            {
                besteGleichEmpfohlen = beste.Nummer == zuverlaessig.Nummer,
                ruhigGleichEmpfohlen = ruhig.Nummer == zuverlaessig.Nummer,
                ruhigGleichBeste = ruhig.Nummer == beste.Nummer,
            },
            gemeinsam = new[]
            {
                fest ? "" : Mehrheit(p => p.NachkaufAnteil > 0, "Nachkauf als Anteil des Bestands", "Nachkauf mit festem Einsatz je Stufe"),
                Mehrheit(p => p.Verlust > 0, "Verlustgrenze eingeschaltet", "Keine Verlustgrenze"),
                Mehrheit(p => p.SchnellProzent > 0, "Schnellverkauf nach schnellem Anstieg", "Kein Schnellverkauf"),
                Mehrheit(p => p.VerkaufAnteil >= 100, "Verkauft wird immer alles", "Es bleibt ein Rest liegen"),
                $"Gewinnziel meist um {Fmt(Mitte(p => p.Ziel))} Prozent",
                $"Nachkauf-Abstand meist um {Fmt(Mitte(p => p.Nachkauf))} Prozent",
                $"Stufen meist {Fmt(Mitte(p => p.Stufen))}",
            }.Where(x => x.Length > 0),
            // Die zwölf besten zum Gegenlesen – liegen sie dicht beieinander, ist die Zahl Zufall.
            tabelle = spitzen.Take(12).Select(x =>
            {
                var p = gewaehltesRaster.Plan(x.Nummer);
                return new
                {
                    ziel = p.Ziel, verlust = p.Verlust, nachkauf = p.Nachkauf,
                    anteil = p.NachkaufAnteil, aufLetztenKauf = p.AufLetztenKauf, aufHoch = p.AufHoch,
                    schnell = p.SchnellProzent, stufen = p.Stufen, verkaufAnteil = p.VerkaufAnteil,
                    ertrag = prozent(x.Endwert), rueckschlag = (double)x.Rueckschlag,
                    schlechtestesDrittel = prozent(x.Schlechtestes),
                };
            }).ToList(),
        };
    }
}
