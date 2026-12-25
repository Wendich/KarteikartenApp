using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Einfacher Modus des KI-Agenten: „Gewinn-Training“ (Reiter „Schnell-Training“).
//
// Gedacht für den Fall, dass man nicht erst Lernfenster, Durchgänge und Takt verstehen will:
// Wertpapier, Geld, Zeitraum, Verlustgrenze – fertig. Den Rest sucht das Programm selbst.
//
// ───── Warum zwei Abschnitte ─────
// Die beste Einstellung auf einem Zeitraum ist oft die, die sich diesen Zeitraum am besten gemerkt
// hat. Deshalb wird der Zeitraum geteilt:
//
//   • Lernteil  (die ersten zwei Drittel) – hier werden die Einstellungen ausprobiert und die
//                beste ausgesucht. Nur dieser Teil entscheidet über die Wahl.
//   • Prüfteil  (das letzte Drittel)      – hier läuft NUR die gewählte Einstellung, einmal.
//                Diese Zahl ist die ehrliche: Sie entstand, ohne dass die Wahl sie kannte.
//
// Fällt der Prüfteil deutlich schlechter aus als der Lernteil, steht das als Warnung im Ergebnis.
//
// ───── Kein Blick in die Zukunft ─────
// Wie im großen Probelauf lernt der Q-Lerner je Takt nur aus Kerzen, die vor diesem Takt liegen
// (BoersenQAgent.Lernen bekommt „jetzt“ und schneidet dort ab), und gehandelt wird zum Schlusskurs
// derselben Kerze. Die Verlustgrenze ist hier direkt eingebaut (Kurs unter Einstand minus x
// Prozent) – genau das, was der Satz „Verkaufen, wenn der Kurs x Prozent unter dem Einstand liegt“
// später im echten Agenten tut.

public sealed partial class BoersenSpiel
{
    /// <summary>
    /// Die Einstellungen, die das Schnell-Training im <b>Tagestakt</b> durchprobiert.
    /// Ausgesucht aus einer Rastersuche auf echten Kursen: In diesem Bereich liegen die
    /// brauchbaren Werte, darunter wird er hektisch, darüber verschläft er die Wende.
    /// </summary>
    private static readonly (string Name, int Lernfenster, int Episoden)[] TrainingKandidatenTag =
    [
        ("kurzes Gedächtnis, schnell",        80, 40),
        ("kurzes Gedächtnis, gründlich",     120, 100),
        ("mittleres Gedächtnis",             150, 50),
        ("mittleres Gedächtnis, gründlich",  180, 100),
        ("langes Gedächtnis",                220, 100),
        ("langes Gedächtnis, sparsam",       250, 25),
        ("sehr langes Gedächtnis",           250, 100),
        ("sehr langes Gedächtnis, gründlich", 500, 150),
    ];

    /// <summary>
    /// Dieselbe Liste für den <b>Stundentakt</b> – und zwar eine ganz andere. Gemessen auf echten
    /// Stundenkursen gilt hier umgekehrt: je länger das Gedächtnis und je weniger Handel, desto
    /// besser. Der Grund ist die Gebühr: Bei 200 Handeln im Fenster frisst sie jeden Vorteil auf.
    /// Kurze Lernfenster (unter 300 Takten) verlieren im Stundentakt verlässlich und fehlen deshalb.
    /// </summary>
    private static readonly (string Name, int Lernfenster, int Episoden)[] TrainingKandidatenStunde =
    [
        ("kurzes Gedächtnis (gut 1 Monat)",      800, 40),
        ("mittleres Gedächtnis",                1200, 70),
        ("mittleres Gedächtnis, gründlich",     1200, 120),
        ("langes Gedächtnis, sparsam",          2000, 40),
        ("langes Gedächtnis",                   2000, 70),
        ("langes Gedächtnis, gründlich",        2000, 120),
        ("sehr langes Gedächtnis, sparsam",     3000, 25),
        ("sehr langes Gedächtnis (gut 4 Monate)", 3000, 70),
    ];

    /// <summary>Ergebnis eines einzelnen Trainingslaufs.</summary>
    private readonly record struct TrainingLauf(
        double Endwert, double Halten, double Rueckschlag, int Kaeufe, int Verkaeufe, int Notbremsen, int Lagen,
        int Pausiert = 0,
        /// <summary>Wie oft nach einem vollständigen Ausstieg wieder gekauft wurde.</summary>
        int WiederEin = 0,
        /// <summary>Davon: wie oft der Kurs danach noch tiefer stand – der Rückkauf also zu früh kam.</summary>
        int ZuFrueh = 0,
        /// <summary>Wie viel tiefer es in diesen Fällen im Mittel noch ging, in Prozent.</summary>
        double ZuFruehMittel = 0,
        /// <summary>Der schlimmste dieser Fälle, in Prozent.</summary>
        double ZuFruehMax = 0,
        /// <summary>Wie viele Takte im Mittel zwischen Ausstieg und Rückkauf lagen.</summary>
        double AbstandMittel = 0);

    /// <summary>
    /// Spielt einen Abschnitt mit dem Q-Lerner durch: kaufen in Stufen, verkaufen, wenn er es für
    /// richtig hält – und immer dann, wenn die Verlustgrenze reißt. Gibt nur Zahlen zurück.
    /// </summary>
    /// <param name="grund">
    /// Vorgerechnete Lagen (<c>BoersenQAgent.Grundlagen</c>) – spart bei vielen Läufen auf derselben
    /// Kursreihe sehr viel Rechenzeit. Fehlt sie, rechnet der Q-Lerner sie selbst aus.
    /// </param>
    /// <param name="pause">
    /// Takte, die nach einem <b>vollständigen</b> Ausstieg gewartet wird, bevor dasselbe Papier
    /// wieder gekauft werden darf. 0 = aus. Ein Teilverkauf löst keine Pause aus – er ist kein
    /// Ausstieg, und sonst wäre das gestaffelte Nachkaufen blockiert. Die Pause ist eine Regel
    /// <i>über</i> dem Lerner, so wie die Notbremse: Der Lerner kennt sie nicht und lernt auch
    /// nicht mit ihr; sie hält ihn nur davon ab, in einen noch fallenden Kurs zurückzuspringen.
    /// </param>
    private TrainingLauf TrainingSpielen(BoersenStand s, IReadOnlyList<Kerze> kerzen, int von, int bis,
        BoersenQLernen q, double start, double einsatz, int stufen, double verlustPct, string typ,
        int maxLernen = 60, double verkaufAnteil = 100, int[]? grund = null, int pause = 0, int rueckblick = 10,
        double kaufFreude = 0)
    {
        var gebuehrAnteil = GebuehrAnteil(s, einsatz);
        var geld = start;
        double menge = 0, kosten = 0;
        var stufe = 0;
        BoersenQModell? modell = null;
        var zuletzt = int.MinValue;
        var takte = bis - von;
        // Begrenzte Zahl an Lerndurchgängen je Abschnitt – sonst dauert ein Training Minuten statt
        // Sekunden. Im Stundentakt sind es weniger, weil dort viel mehr Takte zusammenkommen.
        var neuAlle = Math.Clamp(q.NeuAlle, 1, 250);
        if (takte / neuAlle > maxLernen) neuAlle = (int)Math.Ceiling((double)takte / maxLernen);
        int kaeufe = 0, verkaeufe = 0, notbremsen = 0, lagen = 0;
        double spitze = start, rueckschlag = 0;
        var pauseBis = int.MinValue;            // bis zu diesem Takt darf nicht gekauft werden
        var pausiert = 0;                       // wie oft die Pause einen Kauf verhindert hat

        // ── Ist er zu früh wieder eingestiegen? ──
        // Nach jedem vollständigen Ausstieg wird der erste Rückkauf beobachtet: Stand der Kurs in
        // den nächsten „rueckblick“ Takten noch tiefer, war der Rückkauf verfrüht, und die Differenz
        // ist das, was Warten gebracht hätte. Das ist die Zahl, an der man sieht, ob eine Pause
        // überhaupt nötig ist – ohne sie wäre Feld 8 bloß ein Bauchgefühl.
        var letzterAusstieg = -1;
        int wiederEin = 0, zuFrueh = 0, abstandSumme = 0;
        double zuFruehSumme = 0, zuFruehSchlimmst = 0;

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
                if (neu is not null) { modell = neu; lagen = neu.Besuche.Count(b => b > 0); }
            }

            // Notbremse zuerst – genau wie im echten Agenten, wo Verkaufssätze Vorrang haben
            if (menge > Eps && verlustPct > 0 && kurs <= kosten / menge * (1 - verlustPct / 100))
            {
                Verkaufen();
                notbremsen++;
            }
            else if (modell is not null)
            {
                var haelt = menge > Eps;
                var gewinn = haelt ? (kurs - kosten / menge) / (kosten / menge) * 100 : 0;
                if (BoersenQAgent.Entscheiden(modell, kerzen, i, haelt, gewinn, grund, kaufFreude) is { } ent)
                {
                    // Kaufen will er, wenn seine wirkliche Lage „kaufen“ sagt – oder wenn er schon
                    // hält, nicht verkaufen will und das Kursbild zum Einstieg taugt. Das zweite
                    // ist das Nachkaufen in Stufen; warum es die eigene Frage braucht, steht in
                    // BoersenQAgent.WillRein.
                    var willKaufen = ent.Aktion == 1
                        || (haelt && ent.Aktion != 2
                            && BoersenQAgent.WillRein(modell, kerzen, i, grund, kaufFreude));
                    if (willKaufen && i < pauseBis) pausiert++;
                    else if (willKaufen && stufe < stufen)
                    {
                        var stueck = AgentStueck(s, einsatz, kurs, typ);
                        var brutto = stueck * kurs;
                        var gebuehr = Gebuehr(s, brutto);
                        if (stueck > Eps && brutto + gebuehr <= geld + 0.005)
                        {
                            geld -= brutto + gebuehr;
                            menge += stueck;
                            kosten += brutto + gebuehr;
                            stufe++; kaeufe++;
                            // Erster Kauf nach einem Ausstieg: nachsehen, wie es weiterging.
                            if (letzterAusstieg >= 0)
                            {
                                wiederEin++;
                                abstandSumme += i - letzterAusstieg;
                                letzterAusstieg = -1;
                                var tief = double.MaxValue;
                                for (var j = i + 1; j < Math.Min(i + 1 + rueckblick, bis); j++)
                                    if (kerzen[j].Low > 0) tief = Math.Min(tief, kerzen[j].Low);
                                if (tief < kurs && kurs > 0)
                                {
                                    var weiter = (1 - tief / kurs) * 100;
                                    zuFrueh++;
                                    zuFruehSumme += weiter;
                                    zuFruehSchlimmst = Math.Max(zuFruehSchlimmst, weiter);
                                }
                            }
                        }
                    }
                    else if (ent.Aktion == 2 && menge > Eps) Verkaufen();
                }
            }

            var wert = geld + menge * kurs;
            spitze = Math.Max(spitze, wert);
            if (spitze > 0) rueckschlag = Math.Max(rueckschlag, (spitze - wert) / spitze * 100);
            continue;

            // Verkauf nach dem eingestellten Anteil. Bleibt nur ein Krümel übrig, ist die Runde
            // trotzdem zu Ende – genau wie im echten Agenten.
            void Verkaufen()
            {
                var teil = menge * Math.Clamp(verkaufAnteil, 1, 100) / 100.0;
                // Rest zu klein für einen eigenen Verkauf → alles raus. Ohne das halbiert ein
                // Verkaufsanteil unter 100 Prozent den Bestand endlos weiter, und jeder dieser
                // Mini-Verkäufe kostet die volle feste Gebühr.
                if ((menge - teil) * kurs < Math.Max(1, einsatz / 20)) teil = menge;
                var bruttoV = teil * kurs;
                geld += bruttoV - Gebuehr(s, bruttoV);
                var kostenAnteil = kosten * Math.Min(1, teil / menge);
                var vorherMenge = menge;
                menge -= teil;
                kosten -= kostenAnteil;
                if (menge <= Eps) { menge = 0; kosten = 0; }
                if (menge <= vorherMenge * 0.05)
                {
                    stufe = 0;
                    letzterAusstieg = i;
                    if (pause > 0) pauseBis = i + pause;   // Ausstieg – ab jetzt gilt die Pause
                }
                // Teilverkauf: Die Stufen folgen dem Bestand. Blieben sie stehen, stünde ein Lerner,
                // der einmal alle Stufen gezogen und danach die Hälfte verkauft hat, für immer auf
                // „alle Stufen gezogen“ – er könnte nie wieder nachkaufen, und sein Handel endete
                // mitten im Zeitraum.
                else stufe = (int)Math.Floor(stufe * (menge / vorherMenge));
                verkaeufe++;
            }
        }

        var haltenStueck = (start - Gebuehr(s, start)) / kerzen[von].Close;
        return new TrainingLauf(geld + menge * kerzen[bis - 1].Close, haltenStueck * kerzen[bis - 1].Close,
            rueckschlag, kaeufe, verkaeufe, notbremsen, lagen, pausiert,
            wiederEin, zuFrueh,
            zuFrueh > 0 ? Math.Round(zuFruehSumme / zuFrueh, 2) : 0,
            Math.Round(zuFruehSchlimmst, 2),
            wiederEin > 0 ? Math.Round((double)abstandSumme / wiederEin, 1) : 0);
    }

    /// <summary>
    /// Holt die Kurse für Schnell-Training und Kurs-Analyse: mit Vorlauf für das größte Lernfenster,
    /// in der Spielwährung, im gewünschten Takt gebündelt – und sagt, wo der handelbare Teil beginnt
    /// (<c>Beginn</c>) und wo der Lernteil endet (<c>Grenze</c>, zwei Drittel). <b>Eine</b> Stelle für
    /// beide, damit die Analyse genau die Kurse sieht, mit denen danach trainiert wird.
    /// </summary>
    private async Task<(List<Kerze> Kerzen, BoersenMeta Meta, int Beginn, int Grenze, string? Hinweis)>
        TrainingKurseAsync(BoersenStand s, string sym, double jahre, BoersenTakt.Info takt, int maxLernfenster)
    {
        // Kurse holen: davor so viel Vorlauf, wie das größte Lernfenster braucht. Im Stundentakt
        // reicht der Kursdienst nur rund zwei Jahre zurück – dann wird der Zeitraum gekürzt statt
        // abgelehnt, und das steht als Hinweis im Ergebnis.
        var bis = DateTimeOffset.UtcNow;
        var von = bis.AddDays(-jahre * 365);
        // Wunsch: so viel Vorlauf, dass das größte Lernfenster vom ersten Takt an voll ist.
        // Muss: die 61 Takte, die der Lerner zum Erkennen der Lage braucht, plus etwas Luft. Reicht
        // der Kursdienst nicht so weit, wird nur das Muss erzwungen – das Lernfenster wächst dann
        // in den ersten Wochen eben mit, statt den ganzen Zeitraum zusammenzustreichen.
        var wunschVorlauf = (BoersenQAgent.Vorlauf + maxLernfenster + 1) * takt.KalenderSek;
        var mindestVorlauf = (BoersenQAgent.Vorlauf + 120) * takt.KalenderSek;
        var frueheste = bis.AddDays(-takt.MaxTageZurueck);
        string? hinweis = null;
        var holenAb = von.AddSeconds(-wunschVorlauf);
        if (holenAb < frueheste)
        {
            holenAb = frueheste;
            // Bleibt nach dem Mindestvorlauf zu wenig übrig, rückt auch der Start nach hinten.
            var frueherStart = frueheste.AddSeconds(mindestVorlauf);
            if (von < frueherStart)
            {
                von = frueherStart;
                hinweis = $"Im Takt „{takt.Name}“ reicht der Kursdienst nur rund {takt.MaxTageZurueck} Tage zurück – "
                    + "und davor braucht der Lerner noch seinen Vorlauf. Der Zeitraum wurde deshalb auf "
                    + $"{Fmt((bis - von).TotalDays, 0)} Tage gekürzt.";
            }
        }
        if (von >= bis.AddDays(-20))
            throw new BoersenFehler($"Im Takt „{takt.Name}“ bleibt für diesen Zeitraum zu wenig übrig – "
                + "kürzeren Zeitraum oder den Takt „1 Tag“ wählen");
        List<Kerze> kerzen;
        BoersenMeta meta;
        try
        {
            (kerzen, meta) = await BoersenKurse.VerlaufAsync(sym,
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
        // Ohne Vorlauf kann der Lerner die Lage nicht bestimmen – dann ein Stück später anfangen.
        if (beginn < BoersenQAgent.Vorlauf) beginn = Math.Min(BoersenQAgent.Vorlauf, Math.Max(0, kerzen.Count - 1));
        var handelbar = kerzen.Count - beginn;
        if (handelbar < 60)
            throw new BoersenFehler($"Für dieses Wertpapier gibt es im Takt „{takt.Name}“ zu wenige Kurse – "
                + "längeren Zeitraum oder gröberen Takt wählen");

        // Zwei Drittel lernen, ein Drittel prüfen
        var grenze = beginn + handelbar * 2 / 3;
        return (kerzen, meta, beginn, grenze, hinweis);
    }

    /// <summary>
    /// Nur die Kurs-Analyse, ohne zu trainieren: Sie schaut sich den Kursverlauf des Wertpapiers an
    /// und leitet daraus Startwerte ab (Verlustgrenze, Lernfenster, Durchgänge, Rat zum Takt).
    /// Gerechnet wird auf demselben Lernteil, den danach auch das Training benutzt – der Prüfteil
    /// bleibt ungesehen. Verändert nichts.
    /// </summary>
    public async Task<object> KursAnalyseAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        const int stufen = 4;
        var gesamt = Math.Clamp(Zahl(d["einsatz"], "Einsatz", pflicht: false) ?? 10_000, 4, 1e9);
        var einsatz = Math.Max(1, Math.Round(gesamt / stufen, 2));
        var liste = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;

        var (kerzen, meta, beginn, grenze, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, liste.Max(k => k.Lernfenster));
        var analyse = BoersenKursAnalyse.Rechnen(kerzen, beginn, grenze, takt,
            Gebuehr(s, einsatz) / einsatz, einsatz, s.Settings.FeeFixed, s.Settings.FeePct);

        return new
        {
            symbol = sym, name = meta.Name, typ = meta.Type,
            takt = takt.Schluessel, taktName = takt.Name,
            waehrung = s.Settings.Currency,
            von = kerzen[beginn].Ts, bis = kerzen[Math.Max(beginn, grenze - 1)].Ts,
            einsatz, stufen, hinweis,
            analyse,
        };
    }

    /// <summary>
    /// Schnell-Training: sucht auf dem Lernteil die beste Einstellung und prüft sie auf dem
    /// unberührten Prüfteil. Verändert nichts am Depot.
    /// </summary>
    public async Task<object> TrainingAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));

        var start = Pflicht(d["start"], "Startguthaben");
        if (start is < 100 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
        var gesamt = Pflicht(d["einsatz"], "Einsatz");
        if (gesamt < 4 || gesamt > start)
            throw new BoersenFehler("Der Einsatz muss mindestens 4 betragen und darf das Startguthaben nicht übersteigen");
        var verlust = Zahl(d["verlust"], "Verlustgrenze", pflicht: false) ?? 15;
        if (verlust is < 1 or > 90) throw new BoersenFehler("Die Verlustgrenze muss zwischen 1 und 90 Prozent liegen");
        var verkaufAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100;
        // Kauffreude: ein Daumen auf der Waagschale von „kaufen“, wenn der Lerner sonst gar nicht
        // handeln würde (BoersenQAgent.Beste). 0 = unverändert.
        var kaufFreude = Math.Clamp(Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) ?? 0, 0, 100);
        if (verkaufAnteil is < 1 or > 100)
            throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2, 0.5, 10);
        var charakter = Text(d, "charakter") ?? "auto";
        // Pause nach einem Ausstieg, in Takten. „-1“ heißt: nimm, was die Kurs-Analyse vorschlägt –
        // der Wert steht erst fest, wenn die Kurse da sind, deshalb unten.
        var pauseEin = (int)Math.Clamp(Zahl(d["pause"], "Pause", pflicht: false, positiv: false) ?? 0, -1, 500);
        // Takt aus Services/Boerse/BoersenTakt.cs – fest („1d“, „60m“) oder eigene Zahl („4h“, „3d“).
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        var taktSchluessel = takt.Schluessel;
        var kandidatenListe = takt.Tagesliste ? TrainingKandidatenTag : TrainingKandidatenStunde;

        const int stufen = 4;                       // der Einsatz wird immer auf vier Stufen verteilt
        var einsatz = Math.Round(gesamt / stufen, 2);
        if (einsatz < 1) throw new BoersenFehler("Der Einsatz ist zu klein – mindestens 4 je Training");

        var (kerzen, meta, beginn, grenze, hinweis) =
            await TrainingKurseAsync(s, sym, jahre, takt, kandidatenListe.Max(k => k.Lernfenster));

        // Die Lagen hängen nur an den Kursen – einmal für alle Läufe ausrechnen.
        var grund = BoersenQAgent.Grundlagen(kerzen);

        // ── Was die Kurse selbst sagen (Services/Boerse/BoersenKursAnalyse.cs) ──
        // Nur auf dem Lernteil: Sähe die Analyse den Prüfteil mit, wäre dessen Zahl nichts mehr wert.
        var analyse = BoersenKursAnalyse.Rechnen(kerzen, beginn, grenze, takt,
            Gebuehr(s, einsatz) / Math.Max(1, einsatz), einsatz, s.Settings.FeeFixed, s.Settings.FeePct);

        // Die Pause: entweder die eingestellte Zahl oder der aus den Kursen gemessene Vorschlag.
        var pause = pauseEin < 0 ? analyse.PauseTakte : pauseEin;

        // ── Lernteil: alle Einstellungen durchprobieren (oder nur die gewählte) ──
        // „vorsichtig“ heißt langes Gedächtnis, „mutig“ kurzes – die Grenzen hängen am Takt.
        var mitte = kandidatenListe[kandidatenListe.Length / 2].Lernfenster;
        var gewaehlteListe = charakter switch
        {
            "vorsichtig" => kandidatenListe.Where(k => k.Lernfenster > mitte).ToArray(),
            "ausgewogen" => kandidatenListe.Where(k => k.Lernfenster == mitte).ToArray(),
            "mutig" => kandidatenListe.Where(k => k.Lernfenster < mitte).ToArray(),
            _ => kandidatenListe,
        };
        if (gewaehlteListe.Length == 0) gewaehlteListe = kandidatenListe;
        var kandidaten = gewaehlteListe
            .Select(k => (k.Name, k.Lernfenster, k.Episoden, Abgeleitet: false)).ToArray();

        // Dazu die aus dem Kursverlauf abgeleiteten Einstellungen. Sie ersetzen die festen nicht,
        // sondern treten gegen sie an – nur so sieht man, ob die Ableitung überhaupt etwas taugt.
        // Zwei Nachbarn links und rechts, weil die abgeleitete Zahl eine Schätzung ist und kein Punkt.
        if (analyse.Lernfenster > 0)
        {
            var (unten, oben) = takt.Tagesliste ? (80, 500) : (400, 3000);
            var abgeleitet = new[]
            {
                ("aus den Kursen abgeleitet", analyse.Lernfenster, analyse.Episoden),
                ("abgeleitet, kürzeres Gedächtnis", (int)Math.Round(analyse.Lernfenster * 0.6), analyse.Episoden),
                ("abgeleitet, längeres Gedächtnis", (int)Math.Round(analyse.Lernfenster * 1.6), analyse.Episoden),
            }
                .Select(x => (Name: x.Item1, Lernfenster: Math.Clamp(x.Item2, unten, oben), Episoden: x.Item3))
                .GroupBy(x => x.Lernfenster).Select(g => g.First())      // doppelte Fenster nur einmal
                .Where(x => !kandidaten.Any(k => k.Lernfenster == x.Lernfenster && k.Episoden == x.Episoden))
                .Select(x => (x.Name, x.Lernfenster, x.Episoden, Abgeleitet: true))
                .ToArray();
            kandidaten = [.. abgeleitet, .. kandidaten];
        }

        var ergebnisse = new (string Name, int Lernfenster, int Episoden, bool Abgeleitet, TrainingLauf Lauf)[kandidaten.Length];
        // Gleiche Deckelung wie bei den Mischern: Ein Knopfdruck darf nicht den ganzen Server belegen.
        // Die Kandidatenliste ist um Größenordnungen kleiner als ein Mischer-Raster, das auf denselben
        // 16 Kernen in Sekunden durchläuft – hier bremst die Deckelung also kaum.
        Parallel.For(0, kandidaten.Length, new ParallelOptions { MaxDegreeOfParallelism = MischLast.Kerne }, idx =>
        {
            var k = kandidaten[idx];
            var q = new BoersenQLernen { Lernfenster = k.Lernfenster, Episoden = k.Episoden, NeuAlle = 20 };
            ergebnisse[idx] = (k.Name, k.Lernfenster, k.Episoden, k.Abgeleitet,
                TrainingSpielen(s, kerzen, beginn, grenze, q, start, einsatz, stufen, verlust, meta.Type ?? "",
                    takt.MaxLernen, verkaufAnteil, grund, pause, analyse.DipTakte, kaufFreude));
        });

        var beste = ergebnisse.OrderByDescending(e => e.Lauf.Endwert).First();
        var gewaehlt = new BoersenQLernen { Lernfenster = beste.Lernfenster, Episoden = beste.Episoden, NeuAlle = 20 };

        // ── Prüfteil: nur die gewählte Einstellung, einmal ──
        var pruef = TrainingSpielen(s, kerzen, grenze, kerzen.Count, gewaehlt, start, einsatz, stufen, verlust,
            meta.Type ?? "", takt.MaxLernen, verkaufAnteil, grund, pause, analyse.DipTakte, kaufFreude);

        // ── Die Gegenprobe zur Pause ──
        // Dieselbe Einstellung noch einmal auf dem Lernteil, aber mit der anderen Pause: Lief eben
        // mit Pause, läuft sie jetzt ohne – und umgekehrt mit dem gemessenen Vorschlag. Erst dieser
        // Vergleich sagt, ob die Pause bei diesem Papier überhaupt etwas bringt. Ein Lauf extra.
        var gegenPause = pause > 0 ? 0 : analyse.PauseTakte;
        var gegenprobe = gegenPause != pause
            ? TrainingSpielen(s, kerzen, beginn, grenze, gewaehlt, start, einsatz, stufen, verlust,
                meta.Type ?? "", takt.MaxLernen, verkaufAnteil, grund, gegenPause, analyse.DipTakte, kaufFreude)
            : (TrainingLauf?)null;

        // Der Lauf ohne Pause ist die Antwort auf „ist er in der Vergangenheit zu früh wieder
        // eingestiegen?“. Läuft das Training selbst schon mit Pause, liefert ihn die Gegenprobe.
        var ohnePause = pause > 0 && gegenprobe is { } gp ? gp : beste.Lauf;

        static double Proz(double wert, double basis) => basis > 0 ? (wert / basis - 1) * 100 : 0;
        var lernErtrag = Proz(beste.Lauf.Endwert, start);
        var pruefErtrag = Proz(pruef.Endwert, start);
        var pruefHalten = Proz(pruef.Halten, start);

        // Warnung, wenn der geprüfte Teil deutlich abfällt – dann hat die Wahl vor allem die
        // Vergangenheit auswendig gelernt.
        string? warnung = null;
        // Gar nicht gehandelt – dann ist der Lernteil kein Ergebnis, sondern nur das unangetastete
        // Startguthaben, und die „beste von acht“ war eine Wahl zwischen lauter Gleichständen.
        if (beste.Lauf.Kaeufe + beste.Lauf.Verkaeufe == 0)
        {
            var hinUndZurueck = einsatz > 0 ? Gebuehr(s, einsatz) / einsatz * 2 * 100 : 0;
            warnung = "Im Lernteil wurde kein einziges Mal gehandelt – der Lerner wollte in diesem "
                + "Abschnitt nie kaufen. Die Zahl für den Lernteil ist deshalb kein Ergebnis, sondern nur "
                + "das unangetastete Startguthaben, und „die beste von acht Einstellungen“ war eine Wahl "
                + "zwischen lauter Gleichständen.";
            if (analyse.KostenInTakten >= 1.5)
                warnung += $" Woran es liegt: Ein Hin und Zurück kostet bei {Fmt(einsatz)} "
                    + $"{s.Settings.Currency} je Stufe rund {Fmt(hinUndZurueck)} Prozent – so weit läuft "
                    + $"dieser Kurs im Takt „{takt.Name}“ erst in etwa {Fmt(analyse.KostenInTakten, 1)} "
                    + "gewöhnlichen Takten. Nicht zu handeln ist dann das einzig Richtige.";
            if (analyse.EinsatzMindestens > 0)
                warnung += $" Ab etwa {Fmt(analyse.EinsatzMindestens, 0)} {s.Settings.Currency} je Stufe "
                    + "bleibt die Gebühr unter einem halben Prozent; ein gröberer Takt hilft genauso.";
        }
        else if (pruefErtrag < 0 && lernErtrag > 0)
            warnung = "Im geprüften Teil hat diese Einstellung Geld verloren, obwohl sie im Lernteil vorn lag. "
                + "Das ist das übliche Zeichen dafür, dass sie eher zur Vergangenheit passt als zur Zukunft. "
                + "Mit echtem Geld würde ich sie so nicht laufen lassen.";
        else if (lernErtrag - pruefErtrag > 30)
            warnung = "Der geprüfte Teil fiel deutlich schwächer aus als der Lernteil. Die Einstellung passt "
                + "also gut zur Vergangenheit, aber nur eingeschränkt zu neuen Kursen – mit Vorsicht genießen.";
        else if (pruefErtrag < pruefHalten)
            warnung = "Im geprüften Teil wäre einfaches Liegenlassen besser gewesen als der Agent.";

        var satz = $"Verkaufen, wenn der Kurs {Fmt(verlust)} Prozent unter dem Einstand liegt";

        // Der Stundentakt hat im Test über alle Einstellungen hinweg bestenfalls die Null gehalten –
        // das gehört dazugesagt, sonst liest man ein gutes Ergebnis als Versprechen.
        if (takt.Fein)
            hinweis = (hinweis is null ? "" : hinweis + " ")
                + $"Im Takt „{takt.Name}“ kostet jeder Handel Gebühr, und es wird viel öfter gehandelt. In meinen "
                + "Messungen hat dort keine Einstellung verlässlich Geld verdient – sie haben nur den Rückschlag "
                + "klein gehalten. Der Lerner im laufenden Spiel rechnet ohnehin mit Tageskerzen.";

        return new
        {
            symbol = sym,
            name = meta.Name,
            takt = taktSchluessel,
            taktName = takt.Name,
            taktFein = takt.Fein,
            // Nur aus dem Tagestakt lässt sich die Einstellung 1:1 in einen echten Agenten übernehmen:
            // Der lernt im laufenden Spiel immer auf Tageskerzen.
            taktTag = takt.Schluessel == "1d",
            hinweis,
            waehrung = s.Settings.Currency,
            typ = meta.Type,
            von = kerzen[beginn].Ts,
            grenze = kerzen[Math.Min(grenze, kerzen.Count - 1)].Ts,
            bis = kerzen[^1].Ts,
            takteLernen = grenze - beginn,
            taktePruefen = kerzen.Count - grenze,
            start,
            einsatz,
            gesamt = einsatz * stufen,
            stufen,
            verlust,
            verkaufAnteil,
            kaufFreude,
            pause,
            pauseTage = Math.Round(pause * takt.KalenderSek / 86400, 1),
            satz,
            // Die gewählte Einstellung – genau diese Zahlen übernimmt der Agent
            gewaehlt = new { name = beste.Name, lernfenster = beste.Lernfenster, episoden = beste.Episoden, neuAlle = 20 },
            lern = new
            {
                endwert = beste.Lauf.Endwert, ertrag = lernErtrag,
                halten = beste.Lauf.Halten, haltenErtrag = Proz(beste.Lauf.Halten, start),
                rueckschlag = beste.Lauf.Rueckschlag, kaeufe = beste.Lauf.Kaeufe,
                verkaeufe = beste.Lauf.Verkaeufe, notbremsen = beste.Lauf.Notbremsen, lagen = beste.Lauf.Lagen,
                pausiert = beste.Lauf.Pausiert,
            },
            // Ist er in der Vergangenheit zu früh zurück in den Kurs? Gemessen am Lauf ohne Pause.
            frueh = new
            {
                ausstiege = ohnePause.WiederEin,
                zuFrueh = ohnePause.ZuFrueh,
                mittel = ohnePause.ZuFruehMittel,
                schlimmst = ohnePause.ZuFruehMax,
                abstand = ohnePause.AbstandMittel,
                fenster = analyse.DipTakte,
                ausGegenprobe = pause > 0,
            },
            // Dieselbe Einstellung mit der jeweils anderen Pause – nur zum Vergleich auf dem Lernteil.
            gegenprobe = gegenprobe is { } g ? new
            {
                pause = gegenPause,
                endwert = g.Endwert, ertrag = Proz(g.Endwert, start),
                rueckschlag = g.Rueckschlag, handel = g.Kaeufe + g.Verkaeufe, pausiert = g.Pausiert,
                besser = g.Endwert > beste.Lauf.Endwert,
            } : null,
            pruefung = new
            {
                endwert = pruef.Endwert, ertrag = pruefErtrag,
                halten = pruef.Halten, haltenErtrag = pruefHalten,
                rueckschlag = pruef.Rueckschlag, kaeufe = pruef.Kaeufe,
                verkaeufe = pruef.Verkaeufe, notbremsen = pruef.Notbremsen, lagen = pruef.Lagen,
            },
            warnung,
            // Was die Kurse selbst hergeben – und ob die Wahl daher kam
            analyse,
            abgeleitetGewonnen = beste.Abgeleitet,
            // Alle ausprobierten Einstellungen, damit man den Abstand zur zweitbesten sieht
            alle = ergebnisse.OrderByDescending(e => e.Lauf.Endwert).Select(e => new
            {
                name = e.Name, lernfenster = e.Lernfenster, episoden = e.Episoden, abgeleitet = e.Abgeleitet,
                ertrag = Proz(e.Lauf.Endwert, start), rueckschlag = e.Lauf.Rueckschlag,
                handel = e.Lauf.Kaeufe + e.Lauf.Verkaeufe,
            }).ToList(),
        };
    }
}
