using System.Globalization;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Probelauf des KI-Agenten auf alten Kursen („Rückspiel“, Reiter „KI-Agent“).
//
// Der Agent bekommt denselben Code zu sehen wie im Ernstfall: AgentSchritt prüft seine Sätze,
// Stück für Stück. Nur die Kurse kommen aus der Vergangenheit.
//
// ───── Warum der Agent nicht in die Zukunft sehen kann ─────
// Entscheidend ist, dass das Ergebnis nicht geschönt wird. Deshalb bekommt der Agent nie die
// Kursreihe in die Hand, sondern je Takt genau einen zusammengebauten Kurs-Schnappschuss
// (BoersenKurse.Kurs), der ausschließlich aus den Kerzen 0..i stammt:
//
//   • Kurs            = Schlusskurs der Kerze i (mehr weiß er nicht, auch nicht Hoch/Tief danach)
//   • Tagesveränderung= gegen den letzten Schlusskurs eines früheren Kalendertags
//   • Zeitraum-Sätze  = gegen eine bereits gesehene Kerze („in den letzten 3 Tagen“); damit solche
//                       Sätze vom ersten Takt an greifen können, werden vor dem Zeitraum zusätzlich
//                       so viele Kerzen geholt, wie der längste Satz braucht (Vorlauf). In dieser
//                       Vorlaufzeit wird nur geschaut, nicht gehandelt.
//   • 52-Wochen-Hoch/-Tief = Höchst-/Tiefstwert der bereits gesehenen Kerzen der letzten 365 Tage
//
// Gehandelt wird zum Schlusskurs derselben Kerze – also zu dem Kurs, den der Agent im Moment der
// Entscheidung vor sich hatte. Kein einziger Wert aus der Zukunft geht in eine Entscheidung ein.
//
// ───── Taktung ─────
// Einmal je Kerze wird der Agent gefragt. Der Takt ist der Kerzenabstand und steht im Ergebnis:
// „1 Tag“ heißt einmal je Börsentag zum Schlusskurs, „5 Minuten“ alle fünf Minuten. Neben den
// festen Abständen des Kursdienstes sind auch eigene Zahlen möglich („4h“, „3d“) – die baut
// BoersenTakt.Buendeln aus mehreren Kerzen zusammen. Im laufenden Spiel fragt der Motor den
// Agenten alle 20 Sekunden; feiner als fünf Minuten gibt es historisch keine Kurse, deshalb ist
// 5 Minuten der feinste Probelauf.
//
// Der Probelauf rührt das Depot nicht an: Er legt weder Orders an noch speichert er etwas. Der
// Spielstand wird nur gelesen, um mit denselben Gebühren und derselben Währung zu rechnen.

public sealed partial class BoersenSpiel
{
    private const int MaxKerzen = 20_000;
    private const int MaxPunkte = 400;
    private const int MaxHandel = 300;

    /// <summary>Ein Handel im Probelauf – genau wie eine Zeile im Tagebuch, nur eben rückblickend.</summary>
    private sealed class ProbeHandel
    {
        public double Ts { get; init; }
        public string Side { get; init; } = "";
        public double Price { get; init; }
        public double Qty { get; init; }
        public double Amount { get; init; }
        public double Fee { get; init; }
        public double? Round { get; init; }
        public string Satz { get; init; } = "";
        public string Reason { get; init; } = "";
        public int Step { get; init; }
    }

    /// <summary>
    /// Lässt die Sätze eines Agenten auf einem alten Zeitraum laufen und gibt zurück, was dabei
    /// herausgekommen wäre. Verändert nichts.
    /// </summary>
    public async Task<object> ProbelaufAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var waehrung = s.Settings.Currency;

        // ── Eingaben ──
        var regeln = BoersenAgentSatz.LesenAlle(d["saetze"] switch
        {
            JsonArray arr => arr.Select(x => x?.GetValue<string>() ?? "").ToList(),
            JsonValue v when v.TryGetValue<string>(out var text) => text.Split('\n').ToList(),
            _ => [],
        }, pflicht: Text(d, "art") != "q");
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var betrag = Pflicht(d["amount"], "Einsatz je Stufe");
        if (betrag is < 1 or > 1e9) throw new BoersenFehler("Der Einsatz je Stufe muss zwischen 1 und 1.000.000.000 liegen");
        var start = Zahl(d["start"], "Startguthaben", pflicht: false) ?? Math.Max(betrag * 4, 10000);
        if (start is < 1 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 1 und 1.000.000.000 liegen");
        var stufen = (int)(Zahl(d["maxSteps"], "Stufen", pflicht: false) ?? 3);
        if (stufen is < 1 or > 10) throw new BoersenFehler("Stufen: 1 bis 10");

        var art = Text(d, "art") == "q" ? "q" : "saetze";
        var qEin = QLesen(d["q"]) ?? new BoersenQLernen();
        var lernen = LernenLesen(d["lernen"]) ?? new BoersenLernen();
        var lernSaetze = regeln.Any(r => r.Mass == "zuversicht");
        if (lernSaetze && !lernen.Aktiv)
            throw new BoersenFehler("Ein Satz spricht von der Zuversicht – dafür muss das Lernen eingeschaltet sein");

        // Der Takt kommt aus Services/Boerse/BoersenTakt.cs – auch eigene Zahlen wie „4h“ oder „3d“.
        var takt = BoersenTakt.Lesen(Text(d, "takt"));
        var taktSchluessel = takt.Schluessel;

        var von = Datum(d, "von") ?? DateTimeOffset.UtcNow.AddYears(-1);
        var bis = Datum(d, "bis") ?? DateTimeOffset.UtcNow;
        if (bis <= von) throw new BoersenFehler("Das Ende des Zeitraums muss nach dem Anfang liegen");
        if (von < new DateTimeOffset(1970, 1, 2, 0, 0, 0, TimeSpan.Zero))
            throw new BoersenFehler("So weit zurück gibt es keine Kurse");
        if (bis > DateTimeOffset.UtcNow) bis = DateTimeOffset.UtcNow;
        // Vorlauf: so weit muss die Kursreihe vor dem Zeitraum beginnen – für Sätze mit Zeitraum,
        // und für den Lern-Agenten, der erst einmal eine Vergangenheit zum Lernen braucht.
        var vorlauf = regeln.Where(r => r.Mass == "zeitraum").Select(r => r.Fenster).DefaultIfEmpty(0).Max();
        var lernTakte = lernen.Aktiv
            ? BoersenLernAgent.Vorlauf + Math.Clamp(lernen.Lernfenster, 60, 4000) + Math.Clamp(lernen.Horizont, 1, 60)
            : 0;
        if (art == "q")
            lernTakte = Math.Max(lernTakte, BoersenQAgent.Vorlauf + Math.Clamp(qEin.Lernfenster, 60, 4000) + 1);
        var lernVorlauf = lernTakte * takt.KalenderSek;
        vorlauf = Math.Max(vorlauf, lernVorlauf);
        var holenAb = von.AddSeconds(-vorlauf);

        var tageZurueck = (DateTimeOffset.UtcNow - holenAb).TotalDays;
        if (tageZurueck > takt.MaxTageZurueck)
        {
            // Dazusagen, woher der Vorlauf kommt und ab wann es ginge. Vorher stand hier nur, dass
            // „deine Sätze“ ihn brauchen – meistens braucht ihn aber das Lernfenster des Lerners,
            // und dann sucht man den Fehler an der falschen Stelle.
            var woher = lernTakte > 0 && lernVorlauf >= vorlauf
                ? $"der Lerner mit seinem Lernfenster ({lernTakte} Takte)"
                : "deine Sätze mit Zeitraum";
            var frueheste = DateTimeOffset.UtcNow.AddDays(-takt.MaxTageZurueck).AddSeconds(vorlauf);
            throw new BoersenFehler($"Im Takt „{takt.Name}“ reicht der Kursdienst nur rund "
                + $"{takt.MaxTageZurueck} Tage zurück"
                + (vorlauf > 0 ? $", und davor braucht {woher} noch rund {Fmt(vorlauf / 86400.0, 0)} Tage Vorlauf" : "")
                + $". In diesem Takt kann der Probelauf frühestens am "
                + $"{frueheste.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)} beginnen: Wähle einen späteren Anfang"
                + (lernTakte > 0 ? ", ein kleineres Lernfenster" : "")
                + " oder den Takt „1 Tag“, „1 Woche“ oder „1 Monat“.");
        }

        // ── Kurse holen (einmal, danach sieht sie nur noch die Schleife) ──
        List<Kerze> kerzen;
        BoersenMeta meta;
        try
        {
            (kerzen, meta) = await BoersenKurse.VerlaufAsync(sym, holenAb.ToUnixTimeSeconds(), bis.ToUnixTimeSeconds(), takt.Intervall);
        }
        catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        if (kerzen.Count < 5)
            throw new BoersenFehler("Für diesen Zeitraum und Takt gibt es zu wenige Kurse – längeren Zeitraum oder gröberen Takt wählen");
        if (kerzen.Count > MaxKerzen * takt.Buendel) kerzen = kerzen.Skip(kerzen.Count - MaxKerzen * takt.Buendel).ToList();
        // Eigener Takt („alle 4 Stunden“): mehrere Kerzen des Kursdienstes zu einer zusammenfassen.
        kerzen = BoersenTakt.Buendeln(kerzen, takt.Buendel);
        if (kerzen.Count < 5)
            throw new BoersenFehler($"Im Takt „{takt.Name}“ bleiben für diesen Zeitraum zu wenige Kurse übrig – "
                + "längeren Zeitraum oder kleineren Takt wählen");
        var fx = await BoersenKurse.FxAsync(meta.Currency, waehrung);

        // Ab hier wird gehandelt; davor liegt nur der Vorlauf, den die Zeitraum-Sätze brauchen.
        var vonTs = von.ToUnixTimeSeconds();
        var beginn = kerzen.FindIndex(k => k.Ts >= vonTs);
        if (beginn < 0) beginn = 0;
        if (kerzen.Count - beginn < 5)
            throw new BoersenFehler("Für diesen Zeitraum und Takt gibt es zu wenige Kurse – längeren Zeitraum oder gröberen Takt wählen");

        // ── Der Agent, wie er in diesem Probelauf gelebt hätte ──
        var agent = new BoersenAgent
        {
            Id = "probe", Symbol = sym, Name = meta.Name, Currency = meta.Currency,
            Amount = Math.Round(betrag, 2), MaxSteps = stufen, Mode = "auto", Active = true,
            Regeln = regeln, RefPrice = kerzen[beginn].Close * fx, RefAt = kerzen[beginn].Ts,
            Lernen = lernen, Art = art, Q = qEin,
            KaufFreude = Math.Clamp(Zahl(d["kauffreude"], "Kauffreude", pflicht: false, positiv: false) ?? 0, 0, 100),
            VerkaufAnteil = Math.Clamp(Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100, 1, 100),
        };

        // Rollendes Lernen: Das Modell wird alle „NeuAlle“ Takte neu gelernt – immer nur an Proben,
        // deren Ausgang zu diesem Takt schon feststand (BoersenLernAgent.Lernen).
        var neuAlle = Math.Clamp(lernen.NeuAlle, 1, 250);
        if (lernen.Aktiv && (kerzen.Count - beginn) / neuAlle > 500)
            neuAlle = (int)Math.Ceiling((kerzen.Count - beginn) / 500.0);
        BoersenLernModell? modell = null;
        BoersenQModell? qModell = null;
        BoersenGrundlage? qGrund = null;
        BoersenQModell? qWissen = null;
        var qZuletztGelernt = int.MinValue;
        // Rechenzeit im Griff behalten: höchstens 60 Lerndurchgänge je Probelauf. Einmal wird voll
        // gelernt, danach nur noch nachgelernt (das Modell wird mitgeschoben, nicht neu gebaut).
        var qNeuAlle = Math.Clamp(qEin.NeuAlle, 1, 250);
        if (art == "q" && (kerzen.Count - beginn) / qNeuAlle > 60)
            qNeuAlle = (int)Math.Ceiling((kerzen.Count - beginn) / 60.0);
        var qDurchgaenge = 0;
        var qGebuehr = GebuehrAnteil(s, betrag);
        var qAktionen = new int[BoersenQAgent.Aktionen];
        var qOhneErfahrung = 0;
        var zuletztGelernt = int.MinValue;
        var lernDurchgaenge = 0;
        double grundrateSumme = 0, genauigkeitSumme = 0;
        // Spanne der Zuversicht: damit der Nutzer sieht, wo seine Schwelle überhaupt sinnvoll liegt
        double zuvMin = double.MaxValue, zuvMax = double.MinValue, zuvSumme = 0;
        var zuvAnzahl = 0;
        var signale = new List<int>();          // Takte, an denen ein Zuversichts-Satz zum Kauf führte

        var geld = start;
        var gebuehren = 0.0;
        var handel = new List<ProbeHandel>();
        var punkte = new List<double[]>();          // [Ts, Depotwert, Kurs]
        var runden = new List<double>();
        var uebersprungen = 0;
        string? letzterHinweis = null;

        double hoch52 = 0, tief52 = 0;
        var fenster = new Queue<Kerze>();           // nur gesehene Kerzen der letzten 365 Tage
        double? vortagSchluss = null;
        var vortagTag = DateTimeOffset.FromUnixTimeSeconds((long)kerzen[0].Ts).UtcDateTime.Date;
        var jetztIndex = 0;                          // bis hierher darf der Agent schauen

        // Der Kurs von vor so vielen Sekunden – gesucht wird ausschließlich in den Kerzen, die der
        // Agent bis zu diesem Takt gesehen hat. Reicht der Vorlauf nicht, kommt null zurück und der
        // Satz greift einfach nicht.
        double? KursVor(double sekunden)
        {
            var ziel = kerzen[jetztIndex].Ts - sekunden;
            int lo = 0, hi = jetztIndex, gefunden = -1;
            while (lo <= hi)
            {
                var m = (lo + hi) / 2;
                if (kerzen[m].Ts <= ziel) { gefunden = m; lo = m + 1; }
                else hi = m - 1;
            }
            return gefunden >= 0 ? kerzen[gefunden].Close : null;
        }
        var bruch = s.Settings.Fractional || meta.Type == "CRYPTOCURRENCY";
        var pauseAb = -1;                   // Kerze des letzten vollständigen Ausstiegs (-1 = keiner)

        for (var i = 0; i < kerzen.Count; i++)
        {
            var k = kerzen[i];
            var kurs = k.Close * fx;
            if (kurs <= 0) continue;
            jetztIndex = i;

            // 52-Wochen-Fenster: ausschließlich aus bereits gesehenen Kerzen
            fenster.Enqueue(k);
            while (fenster.Count > 0 && k.Ts - fenster.Peek().Ts > 365 * 86400) fenster.Dequeue();
            hoch52 = fenster.Max(x => x.High);
            tief52 = fenster.Min(x => x.Low);

            // Tagesveränderung: gegen den letzten Schlusskurs eines früheren Kalendertags
            var tag = DateTimeOffset.FromUnixTimeSeconds((long)k.Ts).UtcDateTime.Date;
            if (tag != vortagTag)
            {
                vortagSchluss = i > 0 ? kerzen[i - 1].Close : null;
                vortagTag = tag;
            }
            else if (i == 0) vortagSchluss = null;

            var q = new Kurs
            {
                Symbol = sym, Name = meta.Name, Currency = meta.Currency, Type = meta.Type,
                Price = k.Close, PriceBase = kurs, Fx = fx, Open = true, Time = k.Ts,
                PrevClose = vortagSchluss,
                Change = vortagSchluss is double vs ? k.Close - vs : null,
                ChangePct = vortagSchluss is double vs2 && vs2 != 0 ? (k.Close - vs2) / vs2 * 100 : null,
                W52h = hoch52 > 0 ? hoch52 : null,
                W52l = tief52 > 0 ? tief52 : null,
            };

            // Im Vorlauf nur schauen, nicht handeln
            if (i < beginn) continue;

            // Lern-Agent: Modell mitschieben und Zuversicht für genau diesen Takt schätzen
            if (lernen.Aktiv)
            {
                if (modell is null || i - zuletztGelernt >= neuAlle)
                {
                    var neu = BoersenLernAgent.Lernen(kerzen, i, lernen, k.Ts);
                    zuletztGelernt = i;
                    if (neu is not null)
                    {
                        modell = neu;
                        lernDurchgaenge++;
                        grundrateSumme += neu.Grundrate;
                        genauigkeitSumme += neu.Treffgenauigkeit;
                    }
                }
                agent.Lernen.Stand = modell is null ? null : BoersenLernAgent.Schaetzen(modell, kerzen, i);
                if (agent.Lernen.Stand is double zv)
                {
                    zuvMin = Math.Min(zuvMin, zv);
                    zuvMax = Math.Max(zuvMax, zv);
                    zuvSumme += zv;
                    zuvAnzahl++;
                }
                if (modell is not null)
                {
                    agent.Lernen.Proben = modell.Anzahl;
                    agent.Lernen.Grundrate = modell.Grundrate;
                    agent.Lernen.Treffgenauigkeit = modell.Treffgenauigkeit;
                }
            }

            // Q-Lerner: Tabelle mitschieben und für genau diese Lage entscheiden
            (int Aktion, double[] Werte, int Lage, string Text, int Besuche)? qEnt = null;
            if (art == "q")
            {
                if (qModell is null || i - qZuletztGelernt >= qNeuAlle)
                {
                    var neuQ = BoersenQAgent.Lernen(kerzen, i, qEin, qGebuehr, k.Ts,
                        weiter: qModell?.Eigen ?? qModell, episodenUeberschreiben: qModell is null ? null : Math.Max(5, qEin.Episoden / 8),
                        grund: qGrund ??= BoersenQAgent.Grundlagen(kerzen, 1, qEin.Fein, i, qEin.Wissen));
                    qZuletztGelernt = i;
                    if (neuQ is not null) { qModell = BoersenGrundwissen.Mischen(neuQ, qWissen ??= BoersenGrundwissen.Fuer(kerzen, qGrund, i, qEin, qGebuehr)); qDurchgaenge++; }
                }
                if (qModell is not null)
                {
                    var haelt = agent.HeldQty > Eps;
                    var gewinn = haelt && agent.HeldQty > 0 ? (kurs - agent.HeldCost / agent.HeldQty) / (agent.HeldCost / agent.HeldQty) * 100 : 0;
                    agent.KursAbstand = BoersenStufen.Abstand(kerzen, i);
                    qEnt = BoersenQAgent.Entscheiden(qModell, kerzen, i, haelt, gewinn,
                        kaufFreude: agent.KaufFreude);
                    if (qEnt is { } qx)
                    {
                        qAktionen[qx.Aktion]++;
                        if (qx.Besuche == 0) qOhneErfahrung++;
                        (agent.Q.Lage, agent.Q.Aktion, agent.Q.Werte, agent.Q.Besuche)
                            = (qx.Text, BoersenQAgent.AktionNamen[qx.Aktion], qx.Werte, qx.Besuche);
                    }
                }
            }

            // Genau dieselbe Prüfung wie im Ernstfall
            // Die Pause nach dem Ausstieg gilt hier genauso wie im Ernstfall – sonst zeigte der
            // Probelauf ein anderes Verhalten als der Agent später wirklich hat. Gezählt wird in
            // Kerzen, also in Börsentagen.
            var pausiert = agent.PauseTage > 0 && pauseAb >= 0 && i - pauseAb < agent.PauseTage;
            if (AgentSchritt(s, agent, kurs, q, KursVor, qEnt, pausiert) is { } schritt)
            {
                var regel = schritt.Regel;
                if (regel is not null)
                {
                    regel.Treffer++;
                    regel.Zuletzt = k.Ts;
                }
                if (schritt.Seite == "buy")
                {
                    if (regel?.Mass == "zuversicht") signale.Add(i);
                    var einsatz = AgentEinsatz(agent, regel, kurs);
                    var stueck = AgentStueck(s, einsatz, kurs, meta.Type);
                    var brutto = stueck * kurs;
                    var gebuehr = Gebuehr(s, brutto);
                    if (stueck <= Eps)
                    {
                        uebersprungen++;
                        letzterHinweis = bruch ? "Einsatz deckt die Gebühr nicht"
                            : "Einsatz reichte nicht für ein ganzes Stück (Bruchstücke in den Einstellungen erlauben)";
                    }
                    else if (brutto + gebuehr > geld + 0.005)
                    {
                        uebersprungen++;
                        letzterHinweis = "Guthaben reichte für einen Nachkauf nicht aus";
                    }
                    else
                    {
                        geld -= brutto + gebuehr;
                        gebuehren += gebuehr;
                        agent.HeldQty += stueck;
                        agent.HeldCost += brutto + gebuehr;
                        agent.LastBuyPrice = kurs;
                        agent.Steps++;
                        agent.Buys++;
                        if (handel.Count < MaxHandel)
                            handel.Add(new ProbeHandel
                            {
                                Ts = k.Ts, Side = "buy", Price = kurs, Qty = stueck, Amount = brutto + gebuehr,
                                Fee = gebuehr, Satz = regel?.Satz ?? "Q-Lerner", Reason = schritt.Grund, Step = agent.Steps,
                            });
                    }
                }
                else
                {
                    var anteilPct = regel is { Anteil: < 100 } ? regel.Anteil : Math.Clamp(agent.VerkaufAnteil, 1, 100);
                    if (regel is null) anteilPct = BoersenStufen.VerkaufAnteil(agent.Stufenprofil, anteilPct, agent.KursAbstand);
                    var gewollt = agent.HeldQty * anteilPct / 100.0;
                    if (agent.HeldQty - gewollt <= Eps) gewollt = agent.HeldQty;
                    var vorherQty = agent.HeldQty;
                    var menge = bruch ? Math.Floor(gewollt * 1e6) / 1e6 : Math.Floor(gewollt);
                    if (menge <= Eps) { uebersprungen++; letzterHinweis = "Der Anteil ergab weniger als ein ganzes Stück"; }
                    else
                    {
                        var brutto = menge * kurs;
                        var gebuehr = Gebuehr(s, brutto);
                        var erloes = brutto - gebuehr;
                        var kosten = agent.HeldCost * Math.Min(1, menge / agent.HeldQty);
                        var runde = erloes - kosten;
                        geld += erloes;
                        gebuehren += gebuehr;
                        agent.Realized += runde;
                        agent.HeldQty -= menge;
                        agent.HeldCost -= kosten;
                        agent.Sells++;
                        runden.Add(runde);
                        // Wie im Ernstfall: Bleibt weniger als ein Zwanzigstel übrig, ist die Runde zu Ende.
                        if (agent.HeldQty <= Eps || agent.HeldQty <= vorherQty * RundenRest)
                        {
                            if (agent.HeldQty <= Eps) { agent.HeldQty = 0; agent.HeldCost = 0; }
                            agent.Steps = 0;
                            agent.LastBuyPrice = null; agent.RefPrice = kurs; agent.RefAt = k.Ts;
                            if (agent.PauseTage > 0) pauseAb = i;      // Ausstieg: ab hier die Pause
                        }
                        // Teilverkauf: Die Runde läuft weiter, aber die Stufen folgen dem Bestand –
                        // genau wie im Ernstfall (AgentVerkaufBuchen).
                        else if (vorherQty > Eps)
                            agent.Steps = (int)Math.Floor(agent.Steps * (agent.HeldQty / vorherQty));
                        if (handel.Count < MaxHandel)
                            handel.Add(new ProbeHandel
                            {
                                Ts = k.Ts, Side = "sell", Price = kurs, Qty = menge, Amount = erloes,
                                Fee = gebuehr, Round = runde, Satz = regel?.Satz ?? "Q-Lerner", Reason = schritt.Grund,
                            });
                    }
                }
            }

            punkte.Add([k.Ts, geld + agent.HeldQty * kurs, kurs]);
        }

        // ── Auswertung ──
        if (punkte.Count == 0) throw new BoersenFehler("Für diesen Zeitraum gibt es keine brauchbaren Kurse");
        var letzter = punkte[^1];
        var endwert = letzter[1];
        var ersterKurs = punkte[0][2];
        var letzterKurs = letzter[2];
        // Nur-Halten zum Vergleich: am ersten Takt alles hinein, Gebühr wie üblich, bis zum Ende liegen lassen
        var haltenStueck = (start - Gebuehr(s, start)) / ersterKurs;
        var haltenEnde = haltenStueck * letzterKurs;

        // Größter Rückschlag der Depotkurve
        double spitze = punkte[0][1], rueckschlag = 0;
        foreach (var pkt in punkte)
        {
            spitze = Math.Max(spitze, pkt[1]);
            if (spitze > 0) rueckschlag = Math.Max(rueckschlag, (spitze - pkt[1]) / spitze * 100);
        }

        // ── Nachträgliche Bewertung des Lern-Agenten ──
        // Das hier schaut bewusst in die Zukunft – aber erst NACH dem Lauf und nur zur Bewertung,
        // nie für eine Entscheidung: Wie oft ist das Ziel nach einem Kaufsignal wirklich erreicht
        // worden, und wie oft wäre es ohne jedes Modell erreicht worden (Grundrate)?
        object? lernErgebnis = null;
        if (lernen.Aktiv)
        {
            var h = Math.Clamp(lernen.Horizont, 1, 60);
            int Erreicht(int i)
            {
                if (i + h >= kerzen.Count || kerzen[i].Close <= 0) return -1;
                var marke = kerzen[i].Close * (1 + lernen.Ziel / 100);
                for (var j = i + 1; j <= i + h; j++) if (kerzen[j].High >= marke) return 1;
                return 0;
            }
            var getroffen = signale.Select(Erreicht).Where(x => x >= 0).ToList();
            var alle = Enumerable.Range(beginn, Math.Max(0, kerzen.Count - beginn)).Select(Erreicht).Where(x => x >= 0).ToList();
            lernErgebnis = new
            {
                verfahren = lernen.Verfahren == "nachbarn" ? "ähnlichste Lagen von früher" : "gewichtete Merkmale",
                horizont = lernen.Horizont,
                ziel = lernen.Ziel,
                lernfenster = lernen.Lernfenster,
                neuAlle,
                durchgaenge = lernDurchgaenge,
                proben = agent.Lernen.Proben,
                grundrateLernen = lernDurchgaenge > 0 ? grundrateSumme / lernDurchgaenge : 0,
                genauigkeitLernen = lernDurchgaenge > 0 ? genauigkeitSumme / lernDurchgaenge : 0,
                zuversichtVon = zuvAnzahl > 0 ? zuvMin : (double?)null,
                zuversichtBis = zuvAnzahl > 0 ? zuvMax : (double?)null,
                zuversichtSchnitt = zuvAnzahl > 0 ? zuvSumme / zuvAnzahl : (double?)null,
                signale = signale.Count,
                signaleBewertbar = getroffen.Count,
                signalTreffer = getroffen.Count > 0 ? getroffen.Average() * 100 : (double?)null,
                grundrate = alle.Count > 0 ? alle.Average() * 100 : (double?)null,
                gewichte = modell is null ? [] : BoersenLernAgent.GewichteLesen(modell)
                    .Select(g => new { name = g.Name, gewicht = g.Wert }),
                hinweis = "„Trefferquote der Signale“ gegen „Grundrate“ lesen: Liegt die Trefferquote nicht "
                    + "deutlich über der Grundrate, hat das Modell nichts gefunden, was es nicht ohnehin gäbe. "
                    + "Die Treffgenauigkeit im Lernfenster sagt für sich genommen gar nichts – sie misst nur, "
                    + "wie gut das Modell seine eigenen Lerndaten auswendig kann.",
            };
        }

        object? qErgebnis = art != "q" ? null : new
        {
            lernfenster = qEin.Lernfenster,
            episoden = qEin.Episoden,
            neuAlle = qNeuAlle,
            durchgaenge = qDurchgaenge,
            lagenGesamt = BoersenQAgent.Lagen,
            lagenGelernt = qModell?.Lagen ?? 0,
            schritte = qModell?.Schritte ?? 0,
            gehalten = qAktionen[0],
            gekauft = qAktionen[1],
            verkauft = qAktionen[2],
            ohneErfahrung = qOhneErfahrung,
            letzteLage = agent.Q.Lage,
            letzteAktion = agent.Q.Aktion,
            letzteWerte = agent.Q.Werte,
            hinweis = "Der Q-Lerner hat keine Vorhersage gelernt, sondern eine Gewohnheit: zu jeder Lage drei "
                + "Zahlen, wie gut halten, kaufen und verkaufen dort bisher waren – Gebühren schon abgezogen. "
                + "Kannte er eine Lage nicht (Spalte „ohne Erfahrung“), hat er gehalten. Je mehr Lagen bei wenig "
                + "Kursverlauf gelernt werden, desto eher merkt er sich Zufall; vergleiche daher immer mit „nur halten“.",
        };

        return new
        {
            symbol = sym,
            name = meta.Name,
            currency = waehrung,
            handelswaehrung = meta.Currency,
            fx,
            takt = takt.Name,
            taktSchluessel,
            taktFein = takt.Fein,
            von = punkte[0][0],
            bis = letzter[0],
            schritte = punkte.Count,
            // So wurde gerechnet – gehört zum Ergebnis, damit niemand es für einen Blick in die Zukunft hält
            hinweis = $"Der Agent wurde {punkte.Count:N0} Mal gefragt (einmal je {takt.Name}) und sah dabei "
                + "immer nur die Kurse bis zum jeweiligen Zeitpunkt. Gehandelt wurde zum Schlusskurs des Takts, "
                + "Gebühren und Währung nach deinen Einstellungen. Dein Depot bleibt unberührt."
                + (vorlauf > 0 ? $" Vor dem Zeitraum wurden zusätzlich {BoersenAgentSatz.FensterText(vorlauf)} Kurse "
                    + "geladen, damit die Sätze mit Zeitraum vom ersten Takt an etwas zum Vergleichen haben; "
                    + "gehandelt wurde darin nicht." : ""),
            start,
            endwert,
            rendite = start > 0 ? (endwert - start) / start * 100 : 0,
            halten = haltenEnde,
            haltenRendite = start > 0 ? (haltenEnde - start) / start * 100 : 0,
            kursRendite = ersterKurs > 0 ? (letzterKurs - ersterKurs) / ersterKurs * 100 : 0,
            geld,
            bestand = agent.HeldQty,
            bestandWert = agent.HeldQty * letzterKurs,
            einstand = agent.HeldQty > Eps ? agent.HeldCost / agent.HeldQty : (double?)null,
            realisiert = agent.Realized,
            kaeufe = agent.Buys,
            verkaeufe = agent.Sells,
            gebuehren,
            uebersprungen,
            letzterHinweis,
            rueckschlag,
            runden = runden.Count,
            gewinnRunden = runden.Count(x => x > 0),
            besteRunde = runden.Count > 0 ? runden.Max() : (double?)null,
            schlechtesteRunde = runden.Count > 0 ? runden.Min() : (double?)null,
            regeln = agent.Regeln.Select(r => new
            {
                satz = r.Satz, klartext = r.Klartext, side = r.Side, treffer = r.Treffer,
            }),
            handel = handel.Select(h => new
            {
                ts = h.Ts, side = h.Side, price = h.Price, qty = h.Qty, amount = h.Amount,
                fee = h.Fee, round = h.Round, satz = h.Satz, reason = h.Reason, step = h.Step,
            }),
            handelGekuerzt = agent.Buys + agent.Sells > handel.Count,
            art,
            lernen = lernErgebnis,
            q = qErgebnis,
            punkte = Ausduennen(punkte),
        };
    }

    /// <summary>Die Depotkurve auf höchstens <see cref="MaxPunkte"/> Punkte eindampfen.</summary>
    private static List<double[]> Ausduennen(List<double[]> punkte)
    {
        if (punkte.Count <= MaxPunkte) return punkte;
        var schritt = (double)punkte.Count / MaxPunkte;
        var aus = new List<double[]>(MaxPunkte + 1);
        for (var i = 0; i < MaxPunkte; i++) aus.Add(punkte[(int)(i * schritt)]);
        aus.Add(punkte[^1]);
        return aus;
    }

    /// <summary>Ein Datum „JJJJ-MM-TT“ aus der Anfrage.</summary>
    private static DateTimeOffset? Datum(JsonObject d, string name)
    {
        var text = Text(d, name);
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t))
            throw new BoersenFehler($"„{text}“ ist kein Datum in der Form JJJJ-MM-TT");
        return new DateTimeOffset(t, TimeSpan.Zero);
    }
}
