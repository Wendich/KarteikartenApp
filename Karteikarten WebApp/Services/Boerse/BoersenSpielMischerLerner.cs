using System.Diagnostics;

namespace Karteikarten_WebApp.Services.Boerse;

// Dieselbe Mischerei wie bei den Sätzen (BoersenSpielMischer.cs), aber für die beiden Lerner.
// Ergebnis ist wieder eine fertige Vorlage: Einstellungen des Lerners PLUS Stufen, Verkaufsanteil
// und die passenden Sätze – alles in einem Stück zum Übernehmen.
//
// ───── Der Trick, der das bezahlbar macht ─────
// Ein Lerner ist viel teurer als eine Satz-Schwelle: Er muss gelernt werden, immer wieder, über den
// ganzen Zeitraum mitgeschoben. Millionen Pläne wie beim Satz-Mischer sind damit undenkbar.
//
// Entscheidend ist: Was gelernt wird, hängt NUR an den Kursen und an den Einstellungen des Lerners –
// nicht daran, mit wie vielen Stufen oder welchem Verkaufsanteil man das Gelernte danach benutzt.
// Deshalb wird hier zweigeteilt gerechnet:
//
//   1. „Lernpfad“ – teuer, einmal je Einstellung des Lerners. Beim Q-Lerner ist das die Folge der
//      Gewohnheitstabellen, beim Lern-Agenten die Zuversicht-Reihe (eine Zahl je Takt).
//   2. „Nutzung“ – fast umsonst, viele je Lernpfad: Stufen, Verkaufsanteil, Verlustgrenze, beim
//      Lern-Agenten dazu die Zuversichts-Schwelle und das Gewinnziel.
//
// Beim Q-Lerner laufen deshalb alle Nutzungen eines Pfades im Gleichschritt durch die Takte: gelernt
// wird einmal, entschieden wird für jede Nutzung getrennt (ihr Bestand ist ja ein anderer).
//
// ───── Dieselben Bremsen wie überall ─────
// Zwei Drittel Lernteil, ein Drittel Prüfteil. Zusätzlich wird der Lernteil gedrittelt und jeder
// Plan in jedem Drittel einzeln gemessen; empfohlen wird der mit dem besten schlechtesten Drittel.

public sealed partial class BoersenSpiel
{
    /// <summary>Ergebnis einer Nutzung – dasselbe wie <see cref="MischLauf"/>, nur ohne Schnellverkauf.</summary>
    private readonly record struct NutzLauf(
        double Endwert, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen, double MaxImMarkt);

    /// <summary>Wie das Gelernte benutzt wird – billig, viele je Lernpfad.</summary>
    private readonly record struct QNutzung(int Stufen, double VerkaufAnteil, double Verlust);

    /// <summary>Die Nutzungen, die beim Q-Mischer über jeden Lernpfad laufen (5 × 4 × 6 = 120).</summary>
    private static QNutzung[] QNutzungen()
    {
        var stufen = new[] { 1, 2, 3, 4, 6 };
        var anteile = new[] { 100.0, 99, 75, 50 };
        var verluste = new[] { 0.0, 10, 15, 20, 30, 40 };
        var aus = new QNutzung[stufen.Length * anteile.Length * verluste.Length];
        var n = 0;
        foreach (var st in stufen)
            foreach (var va in anteile)
                foreach (var v in verluste)
                    aus[n++] = new QNutzung(st, va, v);
        return aus;
    }

    /// <summary>
    /// Ein Lernpfad des Q-Lerners über einen Abschnitt – mit allen Nutzungen im Gleichschritt.
    /// Gelernt wird genau wie in <c>TrainingSpielen</c> (rollend, mit Warmstart und gedeckelter
    /// Zahl von Lernvorgängen); entschieden wird je Nutzung getrennt.
    /// </summary>
    private (NutzLauf[] Laeufe, int Lagen) QPfadSpielen(BoersenStand s, IReadOnlyList<Kerze> kerzen,
        int[] grund, int von, int bis, BoersenQLernen q, QNutzung[] nutzungen,
        double start, double einsatz, string typ, int maxLernen)
    {
        var gebuehrAnteil = GebuehrAnteil(s, einsatz);
        var anzahl = nutzungen.Length;
        var geld = new double[anzahl];
        var menge = new double[anzahl];
        var kosten = new double[anzahl];
        var stufe = new int[anzahl];
        var kaeufe = new int[anzahl];
        var verkaeufe = new int[anzahl];
        var notbremsen = new int[anzahl];
        var spitze = new double[anzahl];
        var rueckschlag = new double[anzahl];
        var maxImMarkt = new double[anzahl];
        for (var v = 0; v < anzahl; v++) { geld[v] = start; spitze[v] = start; }

        BoersenQModell? modell = null;
        var zuletzt = int.MinValue;
        var lagen = 0;
        var takte = bis - von;
        var neuAlle = Math.Clamp(q.NeuAlle, 1, 250);
        if (takte / neuAlle > maxLernen) neuAlle = (int)Math.Ceiling((double)takte / maxLernen);

        for (var i = von; i < bis; i++)
        {
            var kurs = kerzen[i].Close;
            if (kurs <= 0) continue;

            if (modell is null || i - zuletzt >= neuAlle)
            {
                var neu = BoersenQAgent.Lernen(kerzen, i, q, gebuehrAnteil, kerzen[i].Ts,
                    weiter: modell, episodenUeberschreiben: modell is null ? null : Math.Max(5, q.Episoden / 8),
                    grund: grund);
                zuletzt = i;
                if (neu is not null) { modell = neu; lagen = neu.Lagen; }
            }

            for (var v = 0; v < anzahl; v++)
            {
                var n = nutzungen[v];
                var haelt = menge[v] > Eps;
                var einstand = haelt ? kosten[v] / menge[v] : 0;

                // Notbremse zuerst – wie im echten Agenten, wo Verkaufssätze Vorrang haben
                if (haelt && n.Verlust > 0 && kurs <= einstand * (1 - n.Verlust / 100))
                {
                    Verkaufen(v, n, kurs);
                    notbremsen[v]++;
                }
                else if (modell is not null)
                {
                    var gewinn = haelt && einstand > 0 ? (kurs - einstand) / einstand * 100 : 0;
                    var aktion = BoersenQAgent.Handlung(modell, grund, i, haelt, gewinn);
                    // Dasselbe Nachkaufen wie im Ernstfall (BoersenQAgent.WillRein) – sonst misst
                    // die Suche ein Verhalten, das der Agent später gar nicht zeigt.
                    var willKaufen = aktion == 1
                        || (haelt && aktion != 2 && BoersenQAgent.WillRein(modell, kerzen, i, grund));
                    if (willKaufen && stufe[v] < n.Stufen)
                    {
                        var stueck = AgentStueck(s, einsatz, kurs, typ);
                        var brutto = stueck * kurs;
                        var gebuehr = Gebuehr(s, brutto);
                        if (stueck > Eps && brutto + gebuehr <= geld[v] + 0.005)
                        {
                            geld[v] -= brutto + gebuehr;
                            menge[v] += stueck;
                            kosten[v] += brutto + gebuehr;
                            stufe[v]++; kaeufe[v]++;
                            if (kosten[v] > maxImMarkt[v]) maxImMarkt[v] = kosten[v];
                        }
                    }
                    else if (aktion == 2 && haelt) Verkaufen(v, n, kurs);
                }

                var wert = geld[v] + menge[v] * kurs;
                if (wert > spitze[v]) spitze[v] = wert;
                if (spitze[v] > 0) rueckschlag[v] = Math.Max(rueckschlag[v], (spitze[v] - wert) / spitze[v] * 100);
            }
        }

        var schluss = kerzen[bis - 1].Close;
        var laeufe = new NutzLauf[anzahl];
        for (var v = 0; v < anzahl; v++)
            laeufe[v] = new NutzLauf(geld[v] + menge[v] * schluss, rueckschlag[v], kaeufe[v], verkaeufe[v],
                notbremsen[v], maxImMarkt[v]);
        return (laeufe, lagen);

        void Verkaufen(int v, in QNutzung n, double kurs)
        {
            var teil = menge[v] * Math.Clamp(n.VerkaufAnteil, 1, 100) / 100.0;
            if (menge[v] - teil <= Eps) teil = menge[v];
            var brutto = teil * kurs;
            geld[v] += brutto - Gebuehr(s, brutto);
            kosten[v] -= kosten[v] * Math.Min(1, teil / menge[v]);
            var vorher = menge[v];
            menge[v] -= teil;
            if (menge[v] <= Eps) { menge[v] = 0; kosten[v] = 0; }
            if (menge[v] <= vorher * 0.05) stufe[v] = 0;
            verkaeufe[v]++;
        }
    }

    /// <summary>
    /// Die Lernpfade des Q-Mischers, in vier Stufen – im Stundentakt gelten ganz andere Fenster.
    /// Vier Stufen aus demselben Grund wie beim Lern-Agenten: Sonst wäre der Sprung von „alles“ auf
    /// „fast nichts“ zu groß und das Budget bliebe ungenutzt.
    /// </summary>
    private static BoersenQLernen[] QPfade(bool tagesliste, int stufe)
    {
        int[] fenster = tagesliste
            ? stufe switch
            {
                0 => [80, 120, 150, 180, 220, 250, 300, 400, 500, 600, 800, 1000],
                1 => [80, 120, 180, 250, 400, 600, 800, 1000],
                2 => [80, 150, 180, 250, 400, 600, 1000],
                _ => [120, 180, 250, 500],
            }
            : stufe switch
            {
                0 => [400, 600, 800, 1000, 1200, 1600, 2000, 2500, 3000, 4000],
                1 => [400, 800, 1000, 1200, 2000, 2500, 3000, 4000],
                2 => [600, 800, 1200, 2000, 3000],
                _ => [800, 1200, 2000],
            };
        int[] episoden = stufe switch
        {
            0 => [25, 40, 70, 100, 150, 250], 1 => [25, 70, 100, 200], 2 => [40, 70, 150], _ => [40, 100],
        };
        int[] neuAlle = stufe switch { 0 => [10, 20, 40, 80], 1 => [10, 20, 60], 2 => [20, 60], _ => [20] };

        var aus = new List<BoersenQLernen>(fenster.Length * episoden.Length * neuAlle.Length);
        foreach (var f in fenster)
            foreach (var ep in episoden)
                foreach (var na in neuAlle)
                    aus.Add(new BoersenQLernen { Lernfenster = f, Episoden = ep, NeuAlle = na });
        return [.. aus];
    }

    /// <summary>
    /// Mischt die Einstellungen des Q-Lerners mit allen Arten, sie zu benutzen, und macht daraus
    /// drei Vorlagen. Rechnet nur – ändert nichts.
    /// </summary>
    private object QMischVorschlag(BoersenStand s, List<Kerze> kerzen, int beginn, int grenze,
        double start, double einsatz, string typ, BoersenTakt.Info takt)
    {
        var uhr = Stopwatch.StartNew();
        var kerne = MischLast.Kerne;
        var takteLern = grenze - beginn;
        var grund = BoersenQAgent.Grundlagen(kerzen);
        var nutzungen = QNutzungen();

        // Aufwand eines Lernpfades ≈ Lernvorgänge × Durchgänge × Fenster (Lernschritte) plus die
        // Entscheidungen, von denen es je Takt gleich 120 gibt – eine je Nutzung.
        var budget = (long)kerne * MischLast.QJeKern;
        long Aufwand(BoersenQLernen[] pfade)
        {
            long summe = 0;
            foreach (var p in pfade)
            {
                var lern = Math.Min(takt.MaxLernen, Math.Max(1, takteLern / Math.Clamp(p.NeuAlle, 1, 250)));
                // Warmstart: nur der erste Lernvorgang läuft mit allen Durchgängen.
                summe += (long)p.Episoden * p.Lernfenster
                    + (long)lern * Math.Max(5, p.Episoden / 8) * p.Lernfenster;
                // Je Takt eine Entscheidung je Nutzung: im Stundentakt kommen davon mehr zusammen
                // als Lernschritte, deshalb zählen sie hier voll mit.
                summe += (long)takteLern * nutzungen.Length;
            }
            return summe * 2;                                            // Lernteil und seine Drittel
        }

        var stufe = 0;
        var pfade = QPfade(takt.Tagesliste, 0);
        while (stufe < 3 && Aufwand(pfade) > budget) pfade = QPfade(takt.Tagesliste, ++stufe);
        var rasterName = stufe switch { 0 => "sehr fein", 1 => "fein", 2 => "mittel", _ => "grob" };
        // Auch hier die teuersten Pfade zuerst – ein Pfad mit großem Fenster und vielen Durchgängen
        // dauert ein Vielfaches des kleinsten.
        pfade = [.. pfade.OrderByDescending(p => (long)p.Episoden * p.Lernfenster)];

        var drittel = takteLern / 3;
        var stuecke = new (int Von, int Bis)[]
        {
            (beginn, beginn + drittel),
            (beginn + drittel, beginn + 2 * drittel),
            (beginn + 2 * drittel, grenze),
        };

        // Je Lernpfad: der ganze Lernteil und zusätzlich die drei Drittel einzeln.
        var ergebnisse = new NutzLauf[pfade.Length][];
        var schlechtestes = new double[pfade.Length][];
        var lagenJePfad = new int[pfade.Length];
        Parallel.For(0, pfade.Length, new ParallelOptions { MaxDegreeOfParallelism = kerne }, pi =>
        {
            var (laeufe, lagen) = QPfadSpielen(s, kerzen, grund, beginn, grenze, pfade[pi], nutzungen,
                start, einsatz, typ, takt.MaxLernen);
            ergebnisse[pi] = laeufe;
            lagenJePfad[pi] = lagen;
            var schlecht = new double[nutzungen.Length];
            Array.Fill(schlecht, double.MaxValue);
            foreach (var (v, b) in stuecke)
            {
                if (b - v < 40) continue;
                var (teil, _) = QPfadSpielen(s, kerzen, grund, v, b, pfade[pi], nutzungen,
                    start, einsatz, typ, takt.MaxLernen);
                for (var n = 0; n < nutzungen.Length; n++) schlecht[n] = Math.Min(schlecht[n], teil[n].Endwert);
            }
            for (var n = 0; n < nutzungen.Length; n++)
                if (schlecht[n] == double.MaxValue) schlecht[n] = laeufe[n].Endwert;
            schlechtestes[pi] = schlecht;
        });

        // ── Auswählen ──
        (int Pfad, int Nutzung) beste = (0, 0), zuverlaessig = (0, 0), ruhig = (0, 0);
        for (var pi = 0; pi < pfade.Length; pi++)
            for (var n = 0; n < nutzungen.Length; n++)
            {
                if (ergebnisse[pi][n].Endwert > ergebnisse[beste.Pfad][beste.Nutzung].Endwert) beste = (pi, n);
                var hier = schlechtestes[pi][n];
                var bisher = schlechtestes[zuverlaessig.Pfad][zuverlaessig.Nutzung];
                if (hier > bisher || (hier == bisher
                    && ergebnisse[pi][n].Endwert > ergebnisse[zuverlaessig.Pfad][zuverlaessig.Nutzung].Endwert))
                    zuverlaessig = (pi, n);
            }
        var besterWert = ergebnisse[beste.Pfad][beste.Nutzung].Endwert;
        var schwelle = besterWert > start ? start + (besterWert - start) * 0.75 : besterWert;
        ruhig = beste;
        for (var pi = 0; pi < pfade.Length; pi++)
            for (var n = 0; n < nutzungen.Length; n++)
                if (ergebnisse[pi][n].Endwert >= schwelle
                    && ergebnisse[pi][n].Rueckschlag < ergebnisse[ruhig.Pfad][ruhig.Nutzung].Rueckschlag)
                    ruhig = (pi, n);

        double Proz(double w) => start > 0 ? (w / start - 1) * 100 : 0;

        object Vorlage((int Pfad, int Nutzung) wahl, string warum)
        {
            var q = pfade[wahl.Pfad];
            var n = nutzungen[wahl.Nutzung];
            var lern = ergebnisse[wahl.Pfad][wahl.Nutzung];
            var (pruefAlle, _) = QPfadSpielen(s, kerzen, grund, grenze, kerzen.Count, q, [n],
                start, einsatz, typ, takt.MaxLernen);
            var pruef = pruefAlle[0];
            var saetze = new List<string>(1);
            if (n.Verlust > 0)
                saetze.Add($"Verkaufen, wenn der Kurs {Fmt(n.Verlust)} Prozent unter dem Einstand liegt");
            return new
            {
                warum,
                lernfenster = q.Lernfenster, episoden = q.Episoden, neuAlle = q.NeuAlle,
                stufen = n.Stufen, verkaufAnteil = n.VerkaufAnteil, verlust = n.Verlust,
                lagen = lagenJePfad[wahl.Pfad],
                saetze,
                lernErtrag = Proz(lern.Endwert), lernRueckschlag = lern.Rueckschlag,
                lernHandel = lern.Kaeufe + lern.Verkaeufe, lernNotbremsen = lern.Notbremsen,
                schlechtestesDrittel = Proz(schlechtestes[wahl.Pfad][wahl.Nutzung]),
                pruefErtrag = Proz(pruef.Endwert), pruefRueckschlag = pruef.Rueckschlag,
                pruefHandel = pruef.Kaeufe + pruef.Verkaeufe, pruefNotbremsen = pruef.Notbremsen,
                maxImMarkt = Math.Max(lern.MaxImMarkt, pruef.MaxImMarkt),
            };
        }

        // ── Die hundert besten, für die Gemeinsamkeiten und die Tabelle ──
        var alle = new List<(int Pfad, int Nutzung, double Endwert)>(pfade.Length * nutzungen.Length);
        for (var pi = 0; pi < pfade.Length; pi++)
            for (var n = 0; n < nutzungen.Length; n++)
                alle.Add((pi, n, ergebnisse[pi][n].Endwert));
        alle.Sort((a, b) => b.Endwert.CompareTo(a.Endwert));
        var hundert = alle.Take(Math.Min(100, alle.Count)).ToList();
        string Mehrheit(Func<(int Pfad, int Nutzung, double Endwert), bool> pruefung, string ja, string nein)
        {
            var treffer = hundert.Count(pruefung);
            return treffer * 2 >= hundert.Count
                ? $"{ja} ({treffer} von {hundert.Count})"
                : $"{nein} ({hundert.Count - treffer} von {hundert.Count})";
        }
        double Mitte(Func<(int Pfad, int Nutzung, double Endwert), double> wahl)
        {
            var sortiert = hundert.Select(wahl).OrderBy(x => x).ToArray();
            return sortiert[sortiert.Length / 2];
        }

        return new
        {
            gerechnet = pfade.Length * nutzungen.Length,
            pfade = pfade.Length,
            raster = rasterName,
            kerne,
            dauerMs = (int)uhr.ElapsedMilliseconds,
            start,
            empfohlen = Vorlage(zuverlaessig, "In jedem Drittel des Lernteils am besten – die Vorlage, der ich am ehesten traue."),
            besteErtrag = Vorlage(beste, "Größter Ertrag im Lernteil. Genau diese Vorlage ist am ehesten auf die Vergangenheit zugeschnitten."),
            ruhigste = Vorlage(ruhig, "Fast so viel Ertrag, aber der kleinste Rückschlag zwischendurch."),
            gleich = new
            {
                besteGleichEmpfohlen = beste == zuverlaessig,
                ruhigGleichEmpfohlen = ruhig == zuverlaessig,
                ruhigGleichBeste = ruhig == beste,
            },
            gemeinsam = new[]
            {
                $"Lernfenster meist um {Fmt(Mitte(x => pfade[x.Pfad].Lernfenster))} Takte",
                $"Durchgänge meist um {Fmt(Mitte(x => pfade[x.Pfad].Episoden))}",
                $"Neu gelernt meist alle {Fmt(Mitte(x => pfade[x.Pfad].NeuAlle))} Takte",
                Mehrheit(x => nutzungen[x.Nutzung].Verlust > 0, "Notbremse eingeschaltet", "Keine Notbremse"),
                Mehrheit(x => nutzungen[x.Nutzung].VerkaufAnteil >= 100, "Verkauft wird immer alles", "Es bleibt ein Rest liegen"),
                $"Stufen meist {Fmt(Mitte(x => nutzungen[x.Nutzung].Stufen))}",
            },
            tabelle = hundert.Take(12).Select(x => new
            {
                lernfenster = pfade[x.Pfad].Lernfenster,
                episoden = pfade[x.Pfad].Episoden,
                neuAlle = pfade[x.Pfad].NeuAlle,
                stufen = nutzungen[x.Nutzung].Stufen,
                verkaufAnteil = nutzungen[x.Nutzung].VerkaufAnteil,
                verlust = nutzungen[x.Nutzung].Verlust,
                ertrag = Proz(x.Endwert),
                rueckschlag = ergebnisse[x.Pfad][x.Nutzung].Rueckschlag,
                schlechtestesDrittel = Proz(schlechtestes[x.Pfad][x.Nutzung]),
                handel = ergebnisse[x.Pfad][x.Nutzung].Kaeufe + ergebnisse[x.Pfad][x.Nutzung].Verkaeufe,
            }).ToList(),
        };
    }
}

// ───────────────────────── Lern-Agent-Mischer ─────────────────────────
public sealed partial class BoersenSpiel
{
    /// <summary>Eine Einstellung des Lern-Agenten – der teure Teil, einmal je Pfad gerechnet.</summary>
    private readonly record struct LernPfad(
        string Verfahren, int Horizont, double Ziel, int Lernfenster, int Nachbarn, int NeuAlle);

    /// <summary>
    /// Die Zuversicht des Lern-Agenten für jeden Takt von <paramref name="von"/> bis zum Ende der
    /// Kursreihe – rollend gelernt, genau wie im Probelauf: Das Lernfenster endet immer vor dem
    /// Entscheidungstakt, das Modell wird alle <c>NeuAlle</c> Takte neu gelernt und mitgeschoben.
    /// <c>-1</c> heißt: Hier konnte er nichts schätzen.
    ///
    /// Die Reihe gilt für den ganzen Rest der Kursreihe. Lern-, Prüf- und Drittelabschnitte schneiden
    /// sich später nur Stücke heraus – das ist erlaubt, weil der Wert an Takt i ohnehin nur aus
    /// Kerzen vor i entstanden ist.
    /// </summary>
    private static (double[] Reihe, int Gelernt, int Proben, double Grundrate) ZuversichtReihe(
        List<Kerze> kerzen, int von, in LernPfad p, int maxLernen)
    {
        var e = new BoersenLernen
        {
            Aktiv = true, Verfahren = p.Verfahren, Horizont = p.Horizont, Ziel = p.Ziel,
            Lernfenster = p.Lernfenster, Nachbarn = p.Nachbarn, NeuAlle = p.NeuAlle,
        };
        var reihe = new double[kerzen.Count];
        Array.Fill(reihe, -1.0);

        var neuAlle = Math.Clamp(p.NeuAlle, 1, 250);
        var takte = kerzen.Count - von;
        if (takte / neuAlle > maxLernen) neuAlle = (int)Math.Ceiling((double)takte / maxLernen);

        BoersenLernModell? modell = null;
        var zuletzt = int.MinValue;
        int gelernt = 0, proben = 0;
        var grundrate = 0.0;
        for (var i = von; i < kerzen.Count; i++)
        {
            if (modell is null || i - zuletzt >= neuAlle)
            {
                var neu = BoersenLernAgent.Lernen(kerzen, i, e, kerzen[i].Ts, schnell: true);
                zuletzt = i;
                if (neu is not null)
                {
                    modell = neu;
                    gelernt++;
                    proben = neu.Anzahl;
                    grundrate = neu.Grundrate;
                }
            }
            if (modell is not null && BoersenLernAgent.Schaetzen(modell, kerzen, i) is double z) reihe[i] = z;
        }
        return (reihe, gelernt, proben, grundrate);
    }

    /// <summary>
    /// Die Lernpfade des Lern-Mischers, in fünf Stufen von fein nach grob (512 / 256 / 108 / 32 / 16
    /// Einstellungen). So viele Stufen, weil ein Lernpfad je nach Verfahren und Fenster von
    /// Millisekunden bis Sekunden kostet: Bei wenigen Stufen fiele die Rechnung gleich auf ein
    /// Zehntel zurück, sobald es eng wird – und bliebe dann weit unter dem, was möglich wäre.
    /// </summary>
    private static LernPfad[] LernPfade(int stufe)
    {
        int[] horizonte = stufe switch { 4 => [5, 10], _ => [3, 5, 10, 20] };
        double[] ziele = stufe switch { 0 or 1 => [2, 3, 5, 8], 2 => [2, 3, 5], _ => [3, 5] };
        int[] fenster = stufe switch { 0 or 1 => [200, 400, 800, 1500], 2 => [200, 400, 800], _ => [400, 800] };
        int[] nachbarschaft = stufe switch { 0 or 1 => [15, 25, 40], 2 => [15, 40], _ => [25] };
        int[] neuAlle = stufe switch { 0 => [20, 60], _ => [20] };

        var aus = new List<LernPfad>(256);
        foreach (var h in horizonte)
            foreach (var z in ziele)
                foreach (var f in fenster)
                    foreach (var na in neuAlle)
                    {
                        aus.Add(new LernPfad("regression", h, z, f, 25, na));
                        foreach (var nb in nachbarschaft) aus.Add(new LernPfad("nachbarn", h, z, f, nb, na));
                    }
        return [.. aus];
    }

    /// <summary>Wie das Gelernte benutzt wird: Schwelle, Gewinnziel, Verlustgrenze, Stufen, Verkaufsanteil.</summary>
    private static MischPlan[] LernNutzungen()
    {
        // Die Nutzungen sind billig (sie rechnen nur mit der schon fertigen Zuversicht-Reihe),
        // deshalb bleibt ihr Raster fast immer voll – gespart wird an den teuren Lernpfaden.
        double[] schwellen = [50, 55, 60, 65, 70, 75, 80, 85];
        double[] ziele = [3, 5, 8, 12, 16, 25];
        double[] verluste = [0, 10, 15, 25, 40];
        int[] stufen = [1, 2, 3, 6];
        double[] anteile = [100, 99, 75];

        var aus = new List<MischPlan>(schwellen.Length * ziele.Length * verluste.Length * stufen.Length * anteile.Length);
        foreach (var sw in schwellen)
            foreach (var z in ziele)
                foreach (var v in verluste)
                    foreach (var st in stufen)
                        foreach (var va in anteile)
                            aus.Add(new MischPlan(z, v, 0, true, 0, 0, 0, "", 0, st, va, sw));
        return [.. aus];
    }

    /// <summary>
    /// Mischt die Einstellungen des Lern-Agenten mit allen Arten, seine Zuversicht zu benutzen.
    /// Rechnet nur – ändert nichts.
    /// </summary>
    private object LernMischVorschlag(BoersenStand s, List<Kerze> kerzen, int beginn, int grenze,
        double start, double einsatz, string typ, BoersenTakt.Info takt)
    {
        var uhr = Stopwatch.StartNew();
        var kerne = MischLast.Kerne;
        var takteGesamt = kerzen.Count - beginn;
        var takteLern = grenze - beginn;

        // Aufwandsschätzung in „Rechenschritten“ (gemessen: rund 87 Millionen je Kern und Sekunde).
        // Die Regression kostet 400 Runden Gradientenabstieg über das Lernfenster, „ähnlichste Lagen“
        // kosten nichts beim Lernen, dafür bei jeder einzelnen Schätzung das ganze Fenster.
        // Die Regression kostet mehr, als die Rechnung vermuten lässt: Sie legt für jede Probe
        // kleine Felder an, und das Aufräumen dieses Speichers lässt sich nicht parallelisieren.
        var budget = (long)kerne * MischLast.LernJeKern;
        long PfadAufwand(in LernPfad p)
        {
            var lern = Math.Min(takt.MaxLernen, Math.Max(1, takteGesamt / Math.Clamp(p.NeuAlle, 1, 250)));
            return p.Verfahren == "regression"
                ? (long)lern * p.Lernfenster * 2400
                : (long)lern * p.Lernfenster * 100 + (long)takteGesamt * p.Lernfenster * 20;
        }
        long Aufwand(LernPfad[] liste, MischPlan[] plaene)
        {
            long summe = 0;
            foreach (var p in liste) summe += PfadAufwand(p);
            // Die Nutzungen sind billig: ganzer Lernteil, drei Drittel und Prüfteil ≈ 2,5 × Takte.
            summe += (long)liste.Length * plaene.Length * takteGesamt * 5 / 2;
            return summe;
        }

        var stufe = 0;
        var pfade = LernPfade(0);
        var nutzungen = LernNutzungen();
        while (stufe < 4 && Aufwand(pfade, nutzungen) > budget)
        {
            stufe++;
            pfade = LernPfade(stufe);
        }
        var rasterName = stufe switch { 0 => "sehr fein", 1 => "fein", 2 => "mittel", 3 => "sparsam", _ => "grob" };
        // Teuerste Pfade zuerst: Die Pfade kosten von Millisekunden bis Sekunden, und wer den
        // teuersten zuletzt anfängt, wartet am Ende allein darauf.
        pfade = [.. pfade.OrderByDescending(p => PfadAufwand(p))];

        var drittel = takteLern / 3;
        var stuecke = new (int Von, int Bis)[]
        {
            (beginn, beginn + drittel),
            (beginn + drittel, beginn + 2 * drittel),
            (beginn + 2 * drittel, grenze),
        };

        var ertrag = new double[pfade.Length][];
        var rueck = new double[pfade.Length][];
        var schlecht = new double[pfade.Length][];
        var gelernt = new int[pfade.Length];
        var proben = new int[pfade.Length];
        var grundraten = new double[pfade.Length];
        var zuversichtVon = new double[pfade.Length];
        var zuversichtBis = new double[pfade.Length];
        // Die Reihen aufheben, damit die drei Vorlagen am Ende nicht noch einmal gelernt werden
        // müssen – das war der teuerste Einzelposten. Bei sehr vielen langen Reihen wäre das zu
        // viel Speicher; dann wird für die drei Vorlagen eben noch einmal gerechnet.
        var reihenBehalten = (long)pfade.Length * kerzen.Count <= 20_000_000;
        var reihen = reihenBehalten ? new double[pfade.Length][] : null;

        Parallel.For(0, pfade.Length, new ParallelOptions { MaxDegreeOfParallelism = kerne }, pi =>
        {
            var (reihe, anzahlGelernt, anzahlProben, grundrate) = ZuversichtReihe(kerzen, beginn, pfade[pi], takt.MaxLernen);
            if (reihen is not null) reihen[pi] = reihe;
            gelernt[pi] = anzahlGelernt;
            proben[pi] = anzahlProben;
            grundraten[pi] = grundrate;
            double klein = 101, gross = -1;
            for (var i = beginn; i < kerzen.Count; i++)
            {
                if (reihe[i] < 0) continue;
                if (reihe[i] < klein) klein = reihe[i];
                if (reihe[i] > gross) gross = reihe[i];
            }
            zuversichtVon[pi] = klein > 100 ? -1 : klein;
            zuversichtBis[pi] = gross;

            var e = new double[nutzungen.Length];
            var r = new double[nutzungen.Length];
            var sc = new double[nutzungen.Length];
            for (var n = 0; n < nutzungen.Length; n++)
            {
                var plan = nutzungen[n];
                var ganz = MischSpielen(s, kerzen, beginn, grenze, plan, start, einsatz, typ, reihe);
                e[n] = ganz.Endwert;
                r[n] = ganz.Rueckschlag;
                var schlechtestes = double.MaxValue;
                foreach (var (v, b) in stuecke)
                {
                    if (b - v < 5) continue;
                    schlechtestes = Math.Min(schlechtestes,
                        MischSpielen(s, kerzen, v, b, plan, start, einsatz, typ, reihe).Endwert);
                }
                sc[n] = schlechtestes == double.MaxValue ? ganz.Endwert : schlechtestes;
            }
            ertrag[pi] = e; rueck[pi] = r; schlecht[pi] = sc;
        });

        // ── Auswählen ──
        (int Pfad, int Nutzung) beste = (0, 0), zuverlaessig = (0, 0);
        for (var pi = 0; pi < pfade.Length; pi++)
            for (var n = 0; n < nutzungen.Length; n++)
            {
                if (ertrag[pi][n] > ertrag[beste.Pfad][beste.Nutzung]) beste = (pi, n);
                var hier = schlecht[pi][n];
                var bisher = schlecht[zuverlaessig.Pfad][zuverlaessig.Nutzung];
                if (hier > bisher || (hier == bisher && ertrag[pi][n] > ertrag[zuverlaessig.Pfad][zuverlaessig.Nutzung]))
                    zuverlaessig = (pi, n);
            }
        var besterWert = ertrag[beste.Pfad][beste.Nutzung];
        var schwelleGut = besterWert > start ? start + (besterWert - start) * 0.75 : besterWert;
        var ruhig = beste;
        for (var pi = 0; pi < pfade.Length; pi++)
            for (var n = 0; n < nutzungen.Length; n++)
                if (ertrag[pi][n] >= schwelleGut && rueck[pi][n] < rueck[ruhig.Pfad][ruhig.Nutzung])
                    ruhig = (pi, n);

        double Proz(double w) => start > 0 ? (w / start - 1) * 100 : 0;

        object Vorlage((int Pfad, int Nutzung) wahl, string warum)
        {
            var p = pfade[wahl.Pfad];
            var plan = nutzungen[wahl.Nutzung];
            var reihe = reihen?[wahl.Pfad] ?? ZuversichtReihe(kerzen, beginn, p, takt.MaxLernen).Reihe;
            var lern = MischSpielen(s, kerzen, beginn, grenze, plan, start, einsatz, typ, reihe);
            var pruef = MischSpielen(s, kerzen, grenze, kerzen.Count, plan, start, einsatz, typ, reihe);
            return new
            {
                warum,
                verfahren = p.Verfahren,
                verfahrenName = p.Verfahren == "nachbarn" ? "ähnlichste Lagen von früher" : "gewichtete Merkmale",
                horizont = p.Horizont, ziel = p.Ziel, lernfenster = p.Lernfenster,
                nachbarn = p.Nachbarn, neuAlle = p.NeuAlle,
                schwelle = plan.Schwelle, gewinnziel = plan.Ziel, verlust = plan.Verlust,
                stufen = plan.Stufen, verkaufAnteil = plan.VerkaufAnteil,
                proben = proben[wahl.Pfad], grundrate = grundraten[wahl.Pfad],
                zuversichtVon = zuversichtVon[wahl.Pfad], zuversichtBis = zuversichtBis[wahl.Pfad],
                saetze = MischSaetze(plan),
                lernErtrag = Proz(lern.Endwert), lernRueckschlag = lern.Rueckschlag,
                lernHandel = lern.Kaeufe + lern.Verkaeufe, lernNotbremsen = lern.Notbremsen,
                schlechtestesDrittel = Proz(schlecht[wahl.Pfad][wahl.Nutzung]),
                pruefErtrag = Proz(pruef.Endwert), pruefRueckschlag = pruef.Rueckschlag,
                pruefHandel = pruef.Kaeufe + pruef.Verkaeufe, pruefNotbremsen = pruef.Notbremsen,
                maxImMarkt = Math.Max(lern.MaxImMarkt, pruef.MaxImMarkt),
            };
        }

        var alle = new List<(int Pfad, int Nutzung, double Endwert)>(pfade.Length * nutzungen.Length);
        for (var pi = 0; pi < pfade.Length; pi++)
            for (var n = 0; n < nutzungen.Length; n++)
                alle.Add((pi, n, ertrag[pi][n]));
        alle.Sort((a, b) => b.Endwert.CompareTo(a.Endwert));
        var hundert = alle.Take(Math.Min(100, alle.Count)).ToList();
        string Mehrheit(Func<(int Pfad, int Nutzung, double Endwert), bool> pruefung, string ja, string nein)
        {
            var treffer = hundert.Count(pruefung);
            return treffer * 2 >= hundert.Count
                ? $"{ja} ({treffer} von {hundert.Count})"
                : $"{nein} ({hundert.Count - treffer} von {hundert.Count})";
        }
        double Mitte(Func<(int Pfad, int Nutzung, double Endwert), double> wahl)
        {
            var sortiert = hundert.Select(wahl).OrderBy(x => x).ToArray();
            return sortiert[sortiert.Length / 2];
        }

        return new
        {
            gerechnet = pfade.Length * nutzungen.Length,
            pfade = pfade.Length,
            raster = rasterName,
            kerne,
            dauerMs = (int)uhr.ElapsedMilliseconds,
            start,
            empfohlen = Vorlage(zuverlaessig, "In jedem Drittel des Lernteils am besten – die Vorlage, der ich am ehesten traue."),
            besteErtrag = Vorlage(beste, "Größter Ertrag im Lernteil. Genau diese Vorlage ist am ehesten auf die Vergangenheit zugeschnitten."),
            ruhigste = Vorlage(ruhig, "Fast so viel Ertrag, aber der kleinste Rückschlag zwischendurch."),
            gleich = new
            {
                besteGleichEmpfohlen = beste == zuverlaessig,
                ruhigGleichEmpfohlen = ruhig == zuverlaessig,
                ruhigGleichBeste = ruhig == beste,
            },
            gemeinsam = new[]
            {
                Mehrheit(x => pfade[x.Pfad].Verfahren == "nachbarn", "Verfahren „ähnlichste Lagen“", "Verfahren „gewichtete Merkmale“"),
                $"Horizont meist {Fmt(Mitte(x => pfade[x.Pfad].Horizont))} Takte",
                $"Lernziel meist {Fmt(Mitte(x => pfade[x.Pfad].Ziel))} Prozent",
                $"Lernfenster meist um {Fmt(Mitte(x => pfade[x.Pfad].Lernfenster))} Takte",
                $"Kaufschwelle meist um {Fmt(Mitte(x => nutzungen[x.Nutzung].Schwelle))} Prozent Zuversicht",
                $"Gewinnziel meist um {Fmt(Mitte(x => nutzungen[x.Nutzung].Ziel))} Prozent",
                Mehrheit(x => nutzungen[x.Nutzung].Verlust > 0, "Verlustgrenze eingeschaltet", "Keine Verlustgrenze"),
                $"Stufen meist {Fmt(Mitte(x => nutzungen[x.Nutzung].Stufen))}",
            },
            tabelle = hundert.Take(12).Select(x => new
            {
                verfahren = pfade[x.Pfad].Verfahren == "nachbarn" ? "Nachbarn" : "Regression",
                horizont = pfade[x.Pfad].Horizont,
                lernziel = pfade[x.Pfad].Ziel,
                lernfenster = pfade[x.Pfad].Lernfenster,
                schwelle = nutzungen[x.Nutzung].Schwelle,
                gewinnziel = nutzungen[x.Nutzung].Ziel,
                verlust = nutzungen[x.Nutzung].Verlust,
                stufen = nutzungen[x.Nutzung].Stufen,
                verkaufAnteil = nutzungen[x.Nutzung].VerkaufAnteil,
                ertrag = Proz(x.Endwert),
                rueckschlag = rueck[x.Pfad][x.Nutzung],
                schlechtestesDrittel = Proz(schlecht[x.Pfad][x.Nutzung]),
            }).ToList(),
        };
    }
}
