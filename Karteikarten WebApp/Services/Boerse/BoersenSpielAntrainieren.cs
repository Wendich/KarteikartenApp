using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// „Antrainieren“ – der Knopf im Agenten-Dialog, der Vorschläge für die Felder ausrechnet.
//
// Anders als das Kauftraining legt das hier nichts an: Es rechnet nur und sagt, welche Zahlen
// auf dem gewählten Zeitraum am besten gewesen wären. Jeder Aufruf rechnet neu, mit genau den
// Werten, die gerade in den Feldern stehen (Einsatz, Stufen, Verkaufsanteil, Zeitraum, Takt).
//
// Drei Betriebsarten, je nachdem, was der Agent benutzt:
//
//   • „saetze“  – 288 Kombinationen aus Gewinnziel, Nachkauf-Abstand und Verlustgrenze. Ergebnis
//                 sind drei fertige Sätze zum Einfügen.
//   • „q“       – die Lernfenster/Durchgänge-Kandidaten des Q-Lerners.
//   • „lernen“  – Verfahren, Horizont, Ziel und Lernfenster des Lern-Agenten, bewertet an der
//                 Trefferquote auf dem Prüfteil gegenüber der Grundrate. Dazu kommt ein Vorschlag
//                 für die Zuversichts-Schwelle, die man in einen Satz schreiben kann.
//
// ───── Immer geteilt ─────
// Wie beim Kauftraining entscheidet nur der Lernteil (die ersten zwei Drittel) über den
// Vorschlag; der Prüfteil (das letzte Drittel) wird danach einmal gerechnet und daneben gestellt.
// Steht da etwas deutlich Schlechteres, ist der Vorschlag eine Marotte der Vergangenheit.

public sealed partial class BoersenSpiel
{
    /// <summary>Ein Durchlauf mit festen Satz-Schwellen.</summary>
    private readonly record struct SatzLauf(double Endwert, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen);


    /// <summary>
    /// Ein Datum aus der Oberfläche lesen: „2025-03-17“, wie es ein &lt;input type="date"&gt; schickt.
    /// Null bei allem anderen – ein unleserliches Datum darf nicht stillschweigend zu „heute“
    /// werden, sonst rechnete das Spiel mit einem Zeitraum, den niemand eingestellt hat.
    /// Gelesen wird als UTC-Mitternacht; das „bis“ zählt den Tag selbst noch mit.
    /// </summary>
    private static DateTimeOffset? DatumLesen(string? text) =>
        DateTime.TryParseExact((text ?? "").Trim(), "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
            out var t)
            ? new DateTimeOffset(t, TimeSpan.Zero)
            : null;

    /// <summary>
    /// Spielt die drei Standardsätze mit festen Schwellen durch: Gewinnziel über dem Einstand,
    /// Nachkauf unter dem letzten Kauf (vor dem ersten Kauf: unter dem Bezugskurs) und die
    /// Verlustgrenze. Keine Regex, kein Parser – nur die Rechnung, die dahintersteckt.
    /// </summary>
    private SatzLauf SatzSpielen(BoersenStand s, IReadOnlyList<Kerze> kerzen, int von, int bis,
        double zielPct, double nachkaufPct, double verlustPct,
        double start, double einsatz, int stufen, double verkaufAnteil, string typ)
    {
        var geld = start;
        double menge = 0, kosten = 0;
        double? letzterKauf = null;
        var bezug = kerzen[von].Close;
        var stufe = 0;
        int kaeufe = 0, verkaeufe = 0, notbremsen = 0;
        double spitze = start, rueckschlag = 0;

        for (var i = von; i < bis; i++)
        {
            var kurs = kerzen[i].Close;
            if (kurs <= 0) continue;
            var einstand = menge > Eps ? kosten / menge : 0;

            // Verkaufssätze zuerst – genau wie im Ernstfall
            if (menge > Eps && (kurs >= einstand * (1 + zielPct / 100) || kurs <= einstand * (1 - verlustPct / 100)))
            {
                var notbremse = kurs <= einstand * (1 - verlustPct / 100);
                var teil = menge * BoersenStufen.Anteil(menge, verkaufAnteil, kurs, einsatz) / 100.0;
                if (menge - teil <= Eps) teil = menge;
                var brutto = teil * kurs;
                geld += brutto - Gebuehr(s, brutto);
                var kostenAnteil = kosten * Math.Min(1, teil / menge);
                var vorher = menge;
                menge -= teil;
                kosten -= kostenAnteil;
                if (menge <= Eps) { menge = 0; kosten = 0; }
                if (menge <= vorher * 0.05)
                {
                    stufe = 0;
                    letzterKauf = null;
                    bezug = kurs;
                }
                // Teilverkauf: Die Stufen folgen dem Bestand – sonst ist nach einem Verkauf von
                // 50 Prozent kein Nachkaufen mehr möglich.
                else stufe = (int)Math.Floor(stufe * (menge / vorher));
                verkaeufe++;
                if (notbremse) notbremsen++;
            }
            else if (stufe < stufen)
            {
                var messlatte = letzterKauf ?? bezug;
                if (messlatte > 0 && kurs <= messlatte * (1 - nachkaufPct / 100))
                {
                    var stueck = AgentStueck(s, einsatz, kurs, typ);
                    var brutto = stueck * kurs;
                    var gebuehr = Gebuehr(s, brutto);
                    if (stueck > Eps && brutto + gebuehr <= geld + 0.005)
                    {
                        geld -= brutto + gebuehr;
                        menge += stueck;
                        kosten += brutto + gebuehr;
                        letzterKauf = kurs;
                        stufe++; kaeufe++;
                    }
                }
            }

            var wert = geld + menge * kurs;
            spitze = Math.Max(spitze, wert);
            if (spitze > 0) rueckschlag = Math.Max(rueckschlag, (spitze - wert) / spitze * 100);
        }
        return new SatzLauf(geld + menge * kerzen[bis - 1].Close, rueckschlag, kaeufe, verkaeufe, notbremsen);
    }

    private static readonly double[] ZielWerte = [3, 4, 5, 6, 8, 10, 12, 15, 20, 25];
    private static readonly double[] NachkaufWerte = [1.5, 2, 3, 4, 5, 7, 10];
    private static readonly double[] VerlustWerte = [8, 10, 12, 15, 20, 25, 30, 40];

    /// <summary>
    /// Rechnet Vorschläge für die Felder des Agenten aus. Verändert nichts – weder Depot noch Agent.
    /// </summary>
    public async Task<object> AntrainierenAsync(string nutzer, JsonObject d)
    {
        BoersenBremse.Lesen(d);
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var art = Text(d, "art") switch
        {
            "q" => "q", "lernen" => "lernen", "mix" => "mix",
            "qmix" => "qmix", "lernmix" => "lernmix", _ => "saetze",
        };

        var betrag = Pflicht(d["amount"], "Einsatz je Stufe");
        if (betrag is < 1 or > 1e9) throw new BoersenFehler("Der Einsatz je Stufe muss zwischen 1 und 1.000.000.000 liegen");
        var stufen = (int)(Zahl(d["maxSteps"], "Stufen", pflicht: false) ?? 3);
        if (stufen is < 1 or > 10) throw new BoersenFehler("Stufen: 1 bis 10");
        var verkaufAnteil = Math.Clamp(Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100, 1, 100);
        // Die Mischer probieren auch die Stufenzahl durch. Damit alle Pläne mit demselben Geld
        // antreten, wird dort mit dem Startguthaben für die größte Stufenzahl gerechnet.
        var mischStufen = art switch { "mix" => 8, "qmix" or "lernmix" => 6, _ => stufen };
        var start = Math.Max(betrag * mischStufen * 1.05, 100);
        // „Auf Zeitspanne prüfen“: Der Gesamtbetrag steht fest, und jeder Plan teilt ihn gleichmäßig auf seine Stufen auf. Bis zum 27.12.2026 stand nur der
        // Betrag je Stufe fest; wie viel wirklich investiert wurde, hing dann an der gesuchten Stufenzahl und am Nachkauf in Prozent des Bestands.
        var fest = art == "mix" ? Zahl(d["startgeld"], "Betrag", pflicht: false) : null;
        if (fest is < 100 or > 1e9) throw new BoersenFehler("Der Betrag muss zwischen 100 und 1.000.000.000 liegen");
        if (fest is { } summe) start = betrag = summe;
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.25, 10);

        var takt = BoersenKrypto.Takt(BoersenTakt.Lesen(Text(d, "takt")), sym);
        var taktSchluessel = takt.Schluessel;

        // Vorlauf: für den Q-Lerner und den Lern-Agenten so viel, wie ihr größtes Fenster braucht
        var groesstesFenster = art switch
        {
            "q" => (takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde).Max(k => k.Lernfenster),
            "qmix" => QPfade(takt.Tagesliste, 0).Max(k => k.Lernfenster),
            "lernmix" => LernPfade(0).Max(k => k.Lernfenster),
            "mix" => 0,
            "lernen" => 800,
            _ => 0,
        };
        var jetzt = DateTimeOffset.UtcNow;
        var bis = jetzt;
        var von = bis.AddDays(-jahre * 365);
        string? hinweis = null;

        // ── Eigener Zeitraum mit Datum ──
        // Die festen Stufen (halbes Jahr, 1, 2, 3, 5 Jahre) enden immer heute. Wer einen Fonds in
        // die Auto-Sätze übernimmt, will aber auf **denselben** Kursen suchen wie das Training –
        // und das lag in der Regel nicht bis heute. Mit zwei Daten geht das genau; ohne sie bleibt
        // alles wie bisher.
        if (DatumLesen(Text(d, "vonDatum")) is { } vd && DatumLesen(Text(d, "bisDatum")) is { } bd)
        {
            // Der gewählte Endtag soll ganz dabei sein: Wer „bis 17.03.“ einstellt, meint den
            // Schlusskurs des 17., nicht dessen Mitternacht. Deshalb einen Tag drauf.
            bd = bd.AddDays(1);
            // Die Zukunft gibt es nicht, und mehr als zehn Jahre liefert auch der Kursdienst nicht.
            if (bd > jetzt) bd = jetzt;
            if (vd < jetzt.AddYears(-10)) vd = jetzt.AddYears(-10);
            if (bd - vd < TimeSpan.FromDays(21))
                throw new BoersenFehler("Der Zeitraum ist zu kurz – zwischen „von“ und „bis“ müssen "
                    + "mindestens drei Wochen liegen");
            (von, bis) = (vd, bd);
        }

        var wunschVorlauf = (BoersenLernAgent.Vorlauf + groesstesFenster + 61) * takt.KalenderSek;
        // „beginn“ wird später auf den Vorlauf gezogen; bei den Mischern der Lerner muss davor
        // genug Kursverlauf liegen, sonst lernt der erste Takt aus zu wenig Proben.
        var mindestVorlauf = (BoersenLernAgent.Vorlauf + 120) * takt.KalenderSek;
        // Gemessen ab **heute**, nicht ab „bis“: Wie weit der Kursdienst zurückreicht, hängt am
        // Abrufzeitpunkt. Stünde hier bis.AddDays(...), dürfte man mit einem „bis“ in der
        // Vergangenheit scheinbar beliebig weit zurück – und bekäme dann leere Kurse.
        var frueheste = jetzt.AddDays(-takt.MaxTageZurueck);
        var holenAb = von.AddSeconds(-wunschVorlauf);
        if (holenAb < frueheste)
        {
            holenAb = frueheste;
            var frueherStart = frueheste.AddSeconds(mindestVorlauf);
            if (von < frueherStart)
            {
                von = frueherStart;
                hinweis = $"Im Takt „{takt.Name}“ reicht der Kursdienst nur rund {takt.MaxTageZurueck} Tage zurück – "
                    + $"gerechnet wurde deshalb mit {Fmt((bis - von).TotalDays, 0)} Tagen.";
            }
        }
        if (von >= bis.AddDays(-20))
            throw new BoersenFehler($"Im Takt „{takt.Name}“ bleibt für diesen Zeitraum zu wenig übrig");
        if (bis <= frueheste)
            throw new BoersenFehler($"Im Takt „{takt.Name}“ reicht der Kursdienst nur rund "
                + $"{takt.MaxTageZurueck} Tage zurück – dein „bis“ liegt davor. Nimm einen gröberen Takt "
                + "oder ein späteres Enddatum.");

        List<Kerze> kerzen;
        BoersenMeta meta;
        try
        {
            (kerzen, meta) = await BoersenKrypto.VerlaufAsync(sym,
                holenAb.ToUnixTimeSeconds(), bis.ToUnixTimeSeconds(), takt.Intervall);
        }
        catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        if (kerzen.Count > 25_000 * takt.Buendel) kerzen = kerzen.Skip(kerzen.Count - 25_000 * takt.Buendel).ToList();
        kerzen = BoersenTakt.Buendeln(kerzen, takt.Buendel);
        var fx = await BoersenKurse.FxAsync(meta.Currency, s.Settings.Currency);
        if (fx != 1)
            kerzen = kerzen.Select(k => new Kerze(k.Ts, k.Open * fx, k.High * fx, k.Low * fx, k.Close * fx)).ToList();

        var vonTs = von.ToUnixTimeSeconds();
        var beginn = kerzen.FindIndex(k => k.Ts >= vonTs);
        if (beginn < 0) beginn = 0;
        if (beginn < BoersenLernAgent.Vorlauf) beginn = Math.Min(BoersenLernAgent.Vorlauf, Math.Max(0, kerzen.Count - 1));
        var handelbar = kerzen.Count - beginn;
        if (handelbar < 60)
            throw new BoersenFehler($"Für dieses Wertpapier gibt es im Takt „{takt.Name}“ zu wenige Kurse");
        var grenze = beginn + handelbar * 2 / 3;

        static double Proz(double wert, double basis) => basis > 0 ? (wert / basis - 1) * 100 : 0;
        var haltenLern = (start - Gebuehr(s, start)) / kerzen[beginn].Close * kerzen[grenze - 1].Close;
        var haltenPruef = (start - Gebuehr(s, start)) / kerzen[grenze].Close * kerzen[^1].Close;

        object ergebnis = art switch
        {
            "q" => QVorschlag(),
            "lernen" => LernVorschlag(),
            "mix" => MischVorschlag(s, kerzen, beginn, grenze, start, betrag, meta.Type ?? "", takt,
                Text(d, "raster"), fest is not null),
            "qmix" => QMischVorschlag(s, kerzen, beginn, grenze, start, betrag, meta.Type ?? "", takt),
            "lernmix" => LernMischVorschlag(s, kerzen, beginn, grenze, start, betrag, meta.Type ?? "", takt),
            _ => SatzVorschlag(),
        };

        return new
        {
            symbol = sym, name = meta.Name, waehrung = s.Settings.Currency, art,
            takt = taktSchluessel, taktName = takt.Name,
            von = kerzen[beginn].Ts, grenze = kerzen[grenze].Ts, bis = kerzen[^1].Ts,
            takteLernen = grenze - beginn, taktePruefen = kerzen.Count - grenze,
            start, einsatz = Math.Round(betrag, 2), stufen, verkaufAnteil,
            haltenLern = Proz(haltenLern, start), haltenPruef = Proz(haltenPruef, start),
            hinweis, ergebnis,
            ki = d["ki"]?.GetValue<bool>() == true ? KiPruefen(s, sym, meta.Name, kerzen, grenze, start, takt) : null,
        };

        // ── Sätze: Gewinnziel × Nachkauf-Abstand × Verlustgrenze ──
        object SatzVorschlag()
        {
            var kombis = (from z in ZielWerte from n in NachkaufWerte from v in VerlustWerte select (z, n, v)).ToArray();
            var werte = new (double Ziel, double Nachkauf, double Verlust, SatzLauf Lauf)[kombis.Length];
            Parallel.For(0, kombis.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            {
                var (z, n, v) = kombis[i];
                werte[i] = (z, n, v, SatzSpielen(s, kerzen, beginn, grenze, z, n, v, start, betrag, stufen, verkaufAnteil, meta.Type ?? ""));
            });
            var beste = werte.OrderByDescending(x => x.Lauf.Endwert).First();
            var pruef = SatzSpielen(s, kerzen, grenze, kerzen.Count, beste.Ziel, beste.Nachkauf, beste.Verlust,
                start, betrag, stufen, verkaufAnteil, meta.Type ?? "");
            // Dazu die ruhigste unter den guten: höchstens ein Viertel schlechter, aber kleinster Rückschlag
            var schwelle = beste.Lauf.Endwert > start ? start + (beste.Lauf.Endwert - start) * 0.75 : beste.Lauf.Endwert;
            var ruhig = werte.Where(x => x.Lauf.Endwert >= schwelle).OrderBy(x => x.Lauf.Rueckschlag).First();
            var ruhigPruef = SatzSpielen(s, kerzen, grenze, kerzen.Count, ruhig.Ziel, ruhig.Nachkauf, ruhig.Verlust,
                start, betrag, stufen, verkaufAnteil, meta.Type ?? "");

            object Vorschlag(double ziel, double nachkauf, double verlust, SatzLauf lern, SatzLauf pr) => new
            {
                ziel, nachkauf, verlust,
                saetze = new[]
                {
                    $"Verkaufen, wenn der Kurs {Fmt(ziel)} Prozent über meinem Einstand liegt",
                    $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem Einstand liegt",
                    $"Kaufen, wenn der Kurs {Fmt(nachkauf)} Prozent unter dem letzten Kauf liegt",
                },
                lernErtrag = Proz(lern.Endwert, start), lernRueckschlag = lern.Rueckschlag,
                lernHandel = lern.Kaeufe + lern.Verkaeufe, lernNotbremsen = lern.Notbremsen,
                pruefErtrag = Proz(pr.Endwert, start), pruefRueckschlag = pr.Rueckschlag,
                pruefHandel = pr.Kaeufe + pr.Verkaeufe, pruefNotbremsen = pr.Notbremsen,
            };

            return new
            {
                gerechnet = kombis.Length,
                // Oft ist die ruhigste zugleich die beste – dann wird sie nicht zweimal angezeigt.
                gleich = Math.Abs(ruhig.Ziel - beste.Ziel) < 0.001 && Math.Abs(ruhig.Nachkauf - beste.Nachkauf) < 0.001
                    && Math.Abs(ruhig.Verlust - beste.Verlust) < 0.001,
                besteErtrag = Vorschlag(beste.Ziel, beste.Nachkauf, beste.Verlust, beste.Lauf, pruef),
                ruhigste = Vorschlag(ruhig.Ziel, ruhig.Nachkauf, ruhig.Verlust, ruhig.Lauf, ruhigPruef),
                gleichwertig = werte.OrderByDescending(x => x.Lauf.Endwert).Take(8).Select(x => new
                {
                    ziel = x.Ziel, nachkauf = x.Nachkauf, verlust = x.Verlust,
                    ertrag = Proz(x.Lauf.Endwert, start), rueckschlag = x.Lauf.Rueckschlag,
                    handel = x.Lauf.Kaeufe + x.Lauf.Verkaeufe,
                }).ToList(),
            };
        }

        // ── Q-Lerner: Lernfenster × Durchgänge ──
        object QVorschlag()
        {
            var liste = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;
            var grund = BoersenQAgent.Grundlagen(kerzen, messBis: grenze);
            var werte = new (string Name, int Lernfenster, int Episoden, TrainingLauf Lauf)[liste.Length];
            Parallel.For(0, liste.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            {
                var k = liste[i];
                var q = new BoersenQLernen { Lernfenster = k.Lernfenster, Episoden = k.Episoden, NeuAlle = 20 };
                werte[i] = (k.Name, k.Lernfenster, k.Episoden,
                    TrainingSpielen(s, kerzen, beginn, grenze, q, start, betrag, stufen, 0, meta.Type ?? "",
                        takt.MaxLernen, verkaufAnteil, grund));
            });
            var beste = werte.OrderByDescending(x => x.Lauf.Endwert).First();
            var gewaehlt = new BoersenQLernen { Lernfenster = beste.Lernfenster, Episoden = beste.Episoden, NeuAlle = 20 };
            var pruef = TrainingSpielen(s, kerzen, grenze, kerzen.Count, gewaehlt, start, betrag, stufen, 0,
                meta.Type ?? "", takt.MaxLernen, verkaufAnteil, grund);
            return new
            {
                gerechnet = liste.Length,
                name = beste.Name, lernfenster = beste.Lernfenster, episoden = beste.Episoden, neuAlle = 20,
                lernErtrag = Proz(beste.Lauf.Endwert, start), lernRueckschlag = beste.Lauf.Rueckschlag,
                lernHandel = beste.Lauf.Kaeufe + beste.Lauf.Verkaeufe, lagen = beste.Lauf.Lagen,
                pruefErtrag = Proz(pruef.Endwert, start), pruefRueckschlag = pruef.Rueckschlag,
                pruefHandel = pruef.Kaeufe + pruef.Verkaeufe,
                alle = werte.OrderByDescending(x => x.Lauf.Endwert).Select(x => new
                {
                    name = x.Name, lernfenster = x.Lernfenster, episoden = x.Episoden,
                    ertrag = Proz(x.Lauf.Endwert, start), rueckschlag = x.Lauf.Rueckschlag,
                    handel = x.Lauf.Kaeufe + x.Lauf.Verkaeufe,
                }).ToList(),
            };
        }

        // ── Lern-Agent: Verfahren × Horizont × Ziel × Lernfenster, gemessen am Prüfteil ──
        object LernVorschlag()
        {
            var kombis = (from verfahren in new[] { "regression", "nachbarn" }
                          from horizont in new[] { 3, 5, 10, 20 }
                          from ziel in new[] { 2.0, 3.0, 5.0, 8.0 }
                          from fenster in new[] { 200, 400, 800 }
                          select new BoersenLernen
                          {
                              Aktiv = true, Verfahren = verfahren, Horizont = horizont,
                              Ziel = ziel, Lernfenster = fenster, Nachbarn = 25, NeuAlle = 20,
                          }).ToArray();

            // Je Kombination: am Ende des Lernteils lernen, dann auf dem Prüfteil messen, wie oft
            // das Ziel nach einem hohen Zuversichtswert wirklich erreicht wurde – und wie oft
            // überhaupt (Grundrate). Der Unterschied ist das, was das Modell wirklich wert ist.
            var werte = new (BoersenLernen E, double Schwelle, double Treffer, double Grundrate, int Signale, double Proben)[kombis.Length];
            Parallel.For(0, kombis.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, i =>
            {
                var e = kombis[i];
                var modell = BoersenLernAgent.Lernen(kerzen, grenze, e, kerzen[grenze].Ts);
                if (modell is null) return;
                double[] schwellen = [55, 60, 65, 70, 75, 80];
                var besteSchwelle = 0.0; var besterTreffer = -1.0; var besteSignale = 0;
                int ja = 0, gesamt = 0;
                var zuv = new List<(double Z, int A)>();
                // Höchstens 400 Stichproben: Beim Verfahren „ähnlichste Lagen“ kostet jede Schätzung
                // einen Durchlauf durch das ganze Lernfenster, im Stundentakt wären das sonst Minuten.
                var schritt = Math.Max(1, (kerzen.Count - grenze) / 400);
                for (var j = grenze; j < kerzen.Count; j += schritt)
                {
                    if (BoersenLernAgent.Ausgang(kerzen, j, e.Horizont, e.Ziel) is not int a || a < 0) continue;
                    var z = BoersenLernAgent.Schaetzen(modell, kerzen, j);
                    if (z is not double zz) continue;
                    zuv.Add((zz, a));
                    gesamt++; ja += a;
                }
                if (gesamt < 20) return;   // zu wenige Stichproben, um irgendetwas zu sagen
                var grundrate = ja * 100.0 / gesamt;
                foreach (var sch in schwellen)
                {
                    var treffer = zuv.Where(x => x.Z >= sch).ToList();
                    // Mindestens 10 Signale, sonst ist die Quote Zufall
                    if (treffer.Count < 10) continue;
                    var quote = treffer.Average(x => (double)x.A) * 100;
                    if (quote > besterTreffer) { besterTreffer = quote; besteSchwelle = sch; besteSignale = treffer.Count; }
                }
                if (besterTreffer < 0) return;
                werte[i] = (e, besteSchwelle, besterTreffer, grundrate, besteSignale, modell.Anzahl);
            });

            var brauchbar = werte.Where(x => x.E is not null && x.Signale >= 10).ToList();
            if (brauchbar.Count == 0)
                return new { gerechnet = kombis.Length, leer = true };
            // Bewertet wird der Vorsprung vor der Grundrate, nicht die nackte Trefferquote: 76 Prozent
            // bei einer Grundrate von 76 Prozent sagt gar nichts.
            var beste = brauchbar.OrderByDescending(x => x.Treffer - x.Grundrate).First();
            return new
            {
                gerechnet = kombis.Length,
                leer = false,
                verfahren = beste.E.Verfahren,
                verfahrenName = beste.E.Verfahren == "nachbarn" ? "ähnlichste Lagen" : "gewichtete Merkmale",
                horizont = beste.E.Horizont, ziel = beste.E.Ziel, lernfenster = beste.E.Lernfenster,
                nachbarn = beste.E.Nachbarn, neuAlle = 20,
                schwelle = beste.Schwelle, treffer = beste.Treffer, grundrate = beste.Grundrate,
                vorsprung = beste.Treffer - beste.Grundrate, signale = beste.Signale, proben = beste.Proben,
                satz = $"Kaufen, wenn die Zuversicht über {Fmt(beste.Schwelle, 0)} liegt",
                alle = brauchbar.OrderByDescending(x => x.Treffer - x.Grundrate).Take(8).Select(x => new
                {
                    verfahren = x.E.Verfahren == "nachbarn" ? "ähnlichste Lagen" : "gewichtete Merkmale",
                    horizont = x.E.Horizont, ziel = x.E.Ziel, lernfenster = x.E.Lernfenster,
                    schwelle = x.Schwelle, treffer = x.Treffer, grundrate = x.Grundrate,
                    vorsprung = x.Treffer - x.Grundrate, signale = x.Signale,
                }).ToList(),
            };
        }
    }
}
