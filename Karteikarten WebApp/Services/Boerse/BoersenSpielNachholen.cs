namespace Karteikarten_WebApp.Services.Boerse;

// Nachholen: War der Server aus, werden die Entscheidungen der Agenten aus den echten Kursen dieser
// Zeit nachgespielt und als Käufe und Verkäufe mit dem damaligen Zeitpunkt gebucht.
//
// ───── Die eine Regel, an der alles hängt ─────
// Kein Kurs aus der Zukunft. Entschieden wird auf der letzten abgeschlossenen Kerze, gehandelt zur
// Eröffnung der nächsten. Und der Lerner lernt für jeden Abschnitt nur aus Kerzen, die damals schon
// fertig waren – nähme man das heutige Modell, hätte es die Auszeit schon gesehen, und das
// Nachgeholte sähe besser aus, als es je hätte sein können.
//
// ───── Was anders ist als im laufenden Betrieb ─────
// Geprüft wird je Stundenkerze statt alle 20 Sekunden (bei Minutentakten je Kerze des Takts). Eine
// Notbremse greift deshalb erst zur nächsten Stunde. Agenten, die nur vorschlagen, werden nicht
// nachgeholt: Niemand hat damals zugestimmt.
public sealed partial class BoersenSpiel
{
    /// <summary>Ab so vielen Sekunden ohne Prüfung gilt es als Auszeit; ein Neustart dauert keine Minute.</summary>
    private const double AuszeitAb = 30 * 60;
    private const double HerzschlagAbstand = 600;
    private const int NachholVersuche = 15;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _herzschlag = new();
    private readonly Dictionary<string, (int Zahl, double Naechster)> _nachholVersuche = [];

    /// <summary>
    /// Die Uhr der Buchungen. Beim Nachholen steht sie auf dem damaligen Zeitpunkt. Sie gilt nur für
    /// den eigenen Faden und wird nur innerhalb einer Sperre ohne await gestellt.
    /// </summary>
    [ThreadStatic] private static double? _uhr;
    private static double Uhr() => _uhr ?? BoersenKurse.Jetzt();

    private static bool MussNachholen(BoersenAgent a, double jetzt) =>
        // Der Risiko-Agent hat nichts nachzuholen: Sein Ziel hängt nur an der Schwankung von jetzt.
        a.Active && a.Mode == "auto" && a.Art is not ("risiko" or "paket") && a.GeprueftBis > 0 && jetzt - a.GeprueftBis > AuszeitAb;

    /// <summary>Alles, was zum Nachspielen eines Agenten nötig ist – fertig geholt und gelernt.</summary>
    internal sealed class Luecke
    {
        public required string AgentId;
        public required double Von;
        /// <summary>Die Prüfreihe: Stundenkerzen, bei Minutentakten deren Kerzen.</summary>
        public required List<Kerze> Reihe;
        /// <summary>Die Kerzen im Takt des Agenten; leer, wenn er keinen Lerner benutzt.</summary>
        public required List<Kerze> Takte;
        public required BoersenTakt.Info Takt;
        public required Kurs Vorlage;
        public List<Kerze> Tage = [];
        public List<Kerze> Fx = [];
        public string? Zeitzone;
        /// <summary>Ab welchem Takt welches Modell gilt; jedes kennt nur Kerzen bis dorthin.</summary>
        public List<(int Ab, BoersenQModell? Q, BoersenLernModell? L)> Modelle = [];
        public int Kaeufe, Verkaeufe;
    }

    /// <summary>Wie lange es dauert, bis eine Kerze dieses Abstands sicher abgeschlossen ist.</summary>
    private static double KerzeFertig(string intervall, string? typ) => intervall switch
    {
        "5m" => 300, "15m" => 900, "60m" => 3600,
        // Tagesreihen tragen die Eröffnung als Zeit; die nächste liegt bei der Umstellung auf die
        // Sommerzeit nur 23 Stunden später. Krypto handelt durch, dort sind es volle 24.
        "1d" => typ is "CRYPTOCURRENCY" or "CURRENCY" ? 86400 : 82800,
        "1wk" => 7 * 86400, _ => 31 * 86400,
    };

    /// <summary>Alle wie viele Takte beim Nachholen neu gelernt wird: rund alle drei Tage.</summary>
    private static int NachholSchritt(BoersenTakt.Info t) =>
        Math.Max(1, (int)Math.Round(3 * BoersenTakt.TagSek / Math.Max(1, t.KalenderSek)));

    /// <summary>Lernt die Modelle für die Auszeit, jedes nur aus Kerzen, die damals fertig waren.</summary>
    internal static void LueckeLernen(Luecke l, BoersenQLernen? q, BoersenLernen? lernen, double gebuehr, double weite)
    {
        if (q is null && lernen is null || l.Takte.Count == 0) return;
        var fertig = KerzeFertig(l.Takt.Intervall, l.Vorlage.Type);
        // Der letzte Takt, der beim Ausschalten schon fertig war – ab da beginnt das Nachholen.
        var start = l.Takte.FindLastIndex(k => k.Ts + fertig <= l.Von);
        if (start < BoersenQAgent.Vorlauf + 60) start = BoersenQAgent.Vorlauf + 60;
        for (var i = start; i < l.Takte.Count; i += NachholSchritt(l.Takt))
        {
            var bis = l.Takte.GetRange(0, i + 1);
            var grund = q is null ? null : BoersenQAgent.Grundlagen(bis, weite, q.Fein, wissenWunsch: q.Wissen);
            l.Modelle.Add((i,
                q is null || BoersenQAgent.Lernen(bis, i, q, gebuehr, bis[i].Ts, grund: grund) is not { } eigen ? null
                    : BoersenGrundwissen.Mischen(eigen, BoersenGrundwissen.Fuer(bis, grund!, i, q, gebuehr)),
                lernen is null ? null : BoersenLernAgent.Lernen(bis, i, lernen, bis[i].Ts, schnell: true)));
        }
    }

    private static int LetzteBis(List<Kerze> k, double zeit)
    {
        int lo = 0, hi = k.Count - 1, treffer = -1;
        while (lo <= hi)
        {
            var m = (lo + hi) / 2;
            if (k[m].Ts <= zeit) { treffer = m; lo = m + 1; } else hi = m - 1;
        }
        return treffer;
    }

    /// <summary>
    /// Spielt die Auszeit aller übergebenen Agenten eines Depots in zeitlicher Reihenfolge nach –
    /// gemeinsam, weil sie sich ein Guthaben teilen. Aufruf immer unter lock(e).
    /// </summary>
    internal static void LueckenSpielen(BoersenStand s, List<Luecke> luecken)
    {
        // Die letzte Kerze der Reihe läuft vielleicht noch; um sie kümmert sich der normale Betrieb.
        var ablauf = luecken.SelectMany((l, n) => Enumerable.Range(1, Math.Max(0, l.Reihe.Count - 2))
                .Where(j => l.Reihe[j].Ts > l.Von).Select(j => (l.Reihe[j].Ts, N: n, J: j)))
            .OrderBy(x => x.Ts).ThenBy(x => x.N);
        var zuletztTakt = new int[luecken.Count];
        var vortag = luecken.Select(Vortagsschluesse).ToArray();
        for (var n = 0; n < luecken.Count; n++)
            zuletztTakt[n] = LetzteBis(luecken[n].Takte,
                luecken[n].Von - KerzeFertig(luecken[n].Takt.Intervall, luecken[n].Vorlage.Type));
        try
        {
            foreach (var (ts, n, j) in ablauf)
            {
                var l = luecken[n];
                if (s.Agents.FirstOrDefault(x => x.Id == l.AgentId) is not { } a) continue;
                _uhr = ts;
                var (vor, dran) = (l.Reihe[j - 1], l.Reihe[j]);
                var tagFertig = KerzeFertig("1d", l.Vorlage.Type);
                var fxI = LetzteBis(l.Fx, ts - KerzeFertig("1d", "CURRENCY"));
                var fx = fxI >= 0 ? l.Fx[fxI].Close : l.Vorlage.Fx;
                if (vor.Close <= 0 || dran.Open <= 0 || fx <= 0) continue;

                // Eigene Order, die beim Ausschalten auf die Eröffnung wartete
                foreach (var o in s.Orders.Where(o => o.Status == "open" && o.Type == "market" && a.OpenOrders.Contains(o.Id)).ToList())
                    OrderVerarbeiten(s, o, [dran], fx);
                AgentNachtragen(s, a);

                double? h52 = null, t52 = null;
                if (l.Tage.Count > 0)
                {
                    var bis = LetzteBis(l.Tage, ts - tagFertig);
                    for (var i = bis; i >= 0 && l.Tage[i].Ts > ts - 365 * 86400; i--)
                    {
                        h52 = Math.Max(h52 ?? 0, l.Tage[i].High);
                        t52 = Math.Min(t52 ?? double.MaxValue, l.Tage[i].Low);
                    }
                }
                Kurs KursZu(double preis) => new()
                {
                    Symbol = l.Vorlage.Symbol, Name = l.Vorlage.Name, Currency = l.Vorlage.Currency, Type = l.Vorlage.Type,
                    Price = preis, PriceBase = preis * fx, Fx = fx, Open = true, W52h = h52, W52l = t52,
                    ChangePct = vortag[n][j - 1] is double v && v > 0 ? (vor.Close - v) / v * 100 : null,
                };

                // Der Lerner wird nur gefragt, wenn seit dem letzten Mal ein Takt fertig geworden ist.
                var takt = LetzteBis(l.Takte, ts - KerzeFertig(l.Takt.Intervall, l.Vorlage.Type));
                BoersenQModell? qm = null;
                if (l.Modelle.Count > 0 && takt >= 0)
                {
                    var m = l.Modelle.LastOrDefault(x => x.Ab <= takt);
                    if (takt > zuletztTakt[n]) qm = m.Q;
                    a.Lernen.Stand = m.L is { } lm ? BoersenLernAgent.Schaetzen(lm, l.Takte, takt) : null;
                }
                zuletztTakt[n] = Math.Max(takt, zuletztTakt[n]);

                double? KursVor(double sek)
                {
                    var i = Math.Min(LetzteBis(l.Reihe, vor.Ts - sek), j - 1);
                    return i >= 0 ? l.Reihe[i].Close : null;
                }
                var kurs = vor.Close * fx;
                var schritt = AgentEntscheiden(s, a, kurs, KursZu(vor.Close), KursVor, qm,
                    l.Takte.Count > 0 ? l.Takte : null, takt, null, l.Takt, ts);
                if (schritt is not { } tun || a.OpenOrders.Count > 0 || a.Auslaufen && tun.Seite == "buy") continue;
                if (tun.Seite == "buy" && AgentEinsatz(a, tun.Regel, kurs) <= 0) continue;
                if (tun.Regel is { } r) { r.Treffer++; r.Zuletzt = ts; }
                var anteil = tun.Regel is { Side: "sell" } rr && rr.Anteil < 100
                    ? rr.Anteil : Math.Clamp(a.VerkaufAnteil, 1, 100);
                if (tun.Regel is null) anteil = BoersenStufen.VerkaufAnteil(a.Stufenprofil, anteil, a.KursAbstand);
                if (a.TaktPause > 0) anteil = BoersenStufen.Anteil(a.HeldQty, anteil, kurs, a.Amount);   // kleine Reste gehen mit raus, wie in der Prüfung
                var (k0, v0) = (a.Buys, a.Sells);
                AgentHandeln(s, a, tun.Seite, dran.Open * fx, KursZu(dran.Open), tun.Grund + " · nachgeholt",
                    AgentEinsatz(a, tun.Regel, kurs), anteil);
                l.Kaeufe += a.Buys - k0;
                l.Verkaeufe += a.Sells - v0;
            }
        }
        finally { _uhr = null; }
    }

    /// <summary>Zu jeder Kerze der Schlusskurs des vorigen Handelstags, gerechnet in der Zeitzone der Börse.</summary>
    private static double?[] Vortagsschluesse(Luecke l)
    {
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(l.Zeitzone ?? "UTC"); }
        catch (Exception) { zone = TimeZoneInfo.Utc; }
        var aus = new double?[l.Reihe.Count];
        DateTime? tag = null;
        double? schluss = null;
        for (var i = 0; i < aus.Length; i++)
        {
            var d = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds((long)l.Reihe[i].Ts), zone).Date;
            if (tag is not null && d != tag) schluss = l.Reihe[i - 1].Close;
            tag = d;
            aus[i] = schluss;
        }
        return aus;
    }

    private async Task AgentenNachholenAsync()
    {
        var jetzt = BoersenKurse.Jetzt();
        foreach (var (nutzer, e) in _cache)
        {
            var offen = new List<(string Id, string Symbol, string Basis, double Von, BoersenTakt.Info Takt, double Fenster,
                bool Hoch52, BoersenQLernen? Q, BoersenLernen? L, double Gebuehr, double Weite)>();
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                foreach (var a in s.Agents)
                {
                    // Wer angehalten ist, soll nach dem Einschalten nicht die Pause nachholen.
                    if (!a.Active) { a.GeprueftBis = 0; continue; }
                    if (!MussNachholen(a, jetzt)
                        || _nachholVersuche.TryGetValue(a.Id, out var v) && v.Naechster > jetzt) continue;
                    var aktiv = a.Regeln.Where(r => r.Aktiv).ToList();
                    offen.Add((a.Id, a.Symbol, s.Settings.Currency, a.GeprueftBis, TaktOder(a.Takt),
                        aktiv.Where(r => r.Mass == "zeitraum").Select(r => r.Fenster).DefaultIfEmpty(0).Max(),
                        aktiv.Any(r => r.Mass is "hoch52" or "tief52"),
                        a.Art == "q" ? QAbschrift(a.Q) : null,
                        a.Lernen.Aktiv && aktiv.Any(r => r.Mass == "zuversicht") ? LernAbschrift(a.Lernen) : null,
                        GebuehrAnteil(s, a.Amount), a.RasterWeite > 0 ? a.RasterWeite : 1));
                }
            }
            if (offen.Count == 0) continue;

            var bereit = new List<(Luecke L, BoersenQLernen? Q, BoersenLernen? Lern, double Gebuehr, double Weite)>();
            var aufgegeben = new List<string>();
            foreach (var x in offen)
            {
                try
                {
                    var q = await BoersenKurse.KursAsync(x.Symbol, x.Basis);
                    var fein = x.Takt.Intervall is "5m" or "15m" ? x.Takt.Intervall : "60m";
                    var ab = Math.Max(x.Von - Math.Max(10 * 86400, x.Fenster + 5 * 86400), jetzt - (fein == "60m" ? 700 : 55) * 86400.0);
                    var (reihe, meta) = await BoersenKurse.VerlaufAsync(x.Symbol, ab, jetzt + 86400, fein, ttl: 60);
                    var l = new Luecke
                    {
                        AgentId = x.Id, Von = x.Von, Reihe = reihe, Takt = x.Takt, Vorlage = q, Zeitzone = meta.Zeitzone,
                        Takte = x.Q is null && x.L is null ? [] : await BoersenKurse.TaktkerzenAsync(x.Symbol, x.Takt),
                    };
                    if (x.Hoch52) l.Tage = await BoersenKurse.TageskerzenAsync(x.Symbol);
                    if (q.Currency is { Length: > 0 } w && w != x.Basis)
                        l.Fx = (await BoersenKurse.VerlaufAsync($"{w}{x.Basis}=X", ab, jetzt + 86400, "1d", ttl: 3600)).Kerzen;
                    bereit.Add((l, x.Q, x.L, x.Gebuehr, x.Weite));
                    _nachholVersuche.Remove(x.Id);
                }
                catch (KursdienstPause) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Börsenspiel: Kurse zum Nachholen für {Symbol} nicht verfügbar.", x.Symbol);
                    var zahl = _nachholVersuche.GetValueOrDefault(x.Id).Zahl + 1;
                    _nachholVersuche[x.Id] = (zahl, jetzt + 60);
                    if (zahl >= NachholVersuche) { aufgegeben.Add(x.Id); _nachholVersuche.Remove(x.Id); }
                }
            }
            if (bereit.Count == 0 && aufgegeben.Count == 0) continue;

            // Das Lernen ist der teure Teil. Höchstens vier Fäden, damit die Website flott bleibt.
            await Task.Run(() => Parallel.ForEach(bereit, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                b => LueckeLernen(b.L, b.Q, b.Lern, b.Gebuehr, b.Weite)));

            (string, long) auftrag;
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                // Wurde ein Agent inzwischen gelöscht, angehalten oder umgestellt, bleibt er außen vor.
                var luecken = bereit.Select(b => b.L)
                    .Where(l => s.Agents.Any(a => a.Id == l.AgentId && a.GeprueftBis == l.Von && MussNachholen(a, jetzt))).ToList();
                // Erst auf einer Abschrift: Bräche es mittendrin ab, wären sonst einige Käufe gebucht,
                // und der nächste Durchlauf buchte sie ein zweites Mal.
                try
                {
                    var probe = System.Text.Json.JsonSerializer.Deserialize<BoersenStand>(
                        System.Text.Json.JsonSerializer.Serialize(s, Json), Json)!;
                    LueckenSpielen(probe, luecken);
                    foreach (var l in luecken) l.Kaeufe = l.Verkaeufe = 0;
                    LueckenSpielen(s, luecken);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Börsenspiel: Nachholen abgebrochen, es wurde nichts gebucht.");
                    aufgegeben.AddRange(luecken.Select(l => l.AgentId));
                    luecken.Clear();
                }
                foreach (var l in luecken)
                {
                    var a = s.Agents.First(a => a.Id == l.AgentId);
                    a.LastRun = a.GeprueftBis = BoersenKurse.Jetzt();
                    AgentNotiz(a, "info", $"Der Server war aus ({Wann(l.Von)} bis {Wann(jetzt)}). Nachgeholt: "
                        + $"{l.Kaeufe} Käufe, {l.Verkaeufe} Verkäufe zu den damaligen Kursen."
                        + (l.Reihe.Count > 0 && l.Reihe[0].Ts > l.Von + 86400
                            ? $" Kurse gab es erst ab {Wann(l.Reihe[0].Ts)}, davor fehlt etwas." : ""));
                }
                foreach (var a in s.Agents.Where(a => aufgegeben.Contains(a.Id)))
                {
                    AgentNotiz(a, "info", $"Der Server war aus ({Wann(a.GeprueftBis)} bis {Wann(jetzt)}), aber das "
                        + "Nachholen ist gescheitert, meist wegen fehlender Kurse. Es wurde nichts gebucht.");
                    a.GeprueftBis = BoersenKurse.Jetzt();
                }
                Kuerzen(s);
                auftrag = Vormerken(e);
            }
            await SchreibenAsync(nutzer, e, auftrag);
        }
    }

    private static string Wann(double ts) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds((long)ts), Berlin).ToString("dd.MM. HH:mm");
}
