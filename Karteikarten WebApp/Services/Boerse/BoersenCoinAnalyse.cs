using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Reiter „Coin-Analyse“ (coinanalyse.js, Wunsch vom 30.12.2026): je Münze erst messen, wie sie tickt, daraus ableiten, welche Regeln überhaupt in Frage kommen, unter diesen die beste
/// suchen und sie an den letzten vier Monaten im 4-Stunden-Takt prüfen. Die große Zahl ist der Abstand zum Halten in jedem der vier Abschnitte zu 30 Tagen, zusammengezählt und durch 4 geteilt.
///
/// <para><b>Die vier Monate sieht die Suche nie:</b> Analyse und Suche bekommen einen <see cref="SuchMarkt"/>, dessen Kurse davor enden. Erst die fertige Regel läuft über alle Kurse.</para>
///
/// <para><b>Gesucht wird nach Timing, gezeigt wird der Abstand zum Halten.</b> Fällt eine Münze, schlägt jede Regel das Halten, die einfach weniger Geld anlegt. Ausgesucht wird deshalb nach
/// Ertrag minus „immer gleich viel Geld gehalten“, mit dem mittleren Anteil aus der Lernzeit (dieselbe Falle wie in <see cref="BoersenKaufsuche"/>). Beide Zahlen stehen auf der Seite.</para>
///
/// <para>Die Ergebnisse liegen nur im Speicher; die Seite hebt den letzten fertigen Stand im Browser auf.</para>
/// </summary>
public sealed class BoersenCoinAnalyse(BoersenSpiel spiel, ILogger<BoersenCoinAnalyse> logger)
{
    public const int Hoechstens = 6;
    internal const int Abschnitte = 4, AbschnittTage = 30;
    private const double Tag = 86400, Startgeld = 10000;
    /// <summary>Gewürfelte Satzpaare je Münze; die besten werden danach Stufe für Stufe verbessert.</summary>
    private const int Wuerfe = 60_000, Verbessern = 6;
    /// <summary>So viele gewürfelte Regeln laufen zum Vergleich über dieselben vier Monate.</summary>
    private const int Vergleich = 300;
    private const int Faeden = 16, MindestFenster = 40;

    private sealed class Lauf
    {
        public required (string Symbol, string Name)[] Coins;
        public readonly CancellationTokenSource Ende = new();
        public readonly ConcurrentDictionary<string, object> Fertig = new();
        public long Beginn = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public volatile string Gerade = "", Schritt = "Wartet, bis eine andere Analyse fertig ist";
        /// <summary>Anteil der Münze, die gerade dran ist</summary>
        public double Anteil;
        public volatile bool Laeuft = true;
    }
    private readonly ConcurrentDictionary<string, Lauf> _laeufe = new();
    private readonly SemaphoreSlim _platz = new(1, 1);

    public object Stand(string nutzer)
    {
        if (!_laeufe.TryGetValue(nutzer, out var l)) return new { da = false, laeuft = false, hoechstens = Hoechstens };
        var fertig = l.Coins.Select(c => l.Fertig.GetValueOrDefault(c.Symbol)).OfType<object>().ToArray();
        return new
        {
            da = true, laeuft = l.Laeuft, hoechstens = Hoechstens, beginn = l.Beginn, gerade = l.Gerade, schritt = l.Schritt, abgebrochen = l.Ende.IsCancellationRequested,
            anteil = Math.Min(1, (fertig.Length + (l.Laeuft && fertig.Length < l.Coins.Length ? Volatile.Read(ref l.Anteil) : 0)) / l.Coins.Length), soll = l.Coins.Length, coins = fertig,
        };
    }

    internal IEnumerable<CockpitZeile> Cockpit() => _laeufe.Where(x => x.Value.Laeuft).Select(x => new CockpitZeile("🪙", "Coin-Analyse", x.Key, $"{x.Value.Gerade}: {x.Value.Schritt}".TrimStart(':', ' '),
        100.0 * Math.Min(1, (x.Value.Fertig.Count + Volatile.Read(ref x.Value.Anteil)) / x.Value.Coins.Length), x.Value.Beginn, x.Value.Gerade == "" ? "wartet" : "laeuft"));

    /// <param name="d">„coins“: je Eintrag symbol und name</param>
    public async Task<object> StartenAsync(string nutzer, JsonObject d)
    {
        static string T(JsonObject x, string f) => x[f] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
        var coins = (d["coins"] as JsonArray ?? []).OfType<JsonObject>().Select(x => (Symbol: BoersenKurse.SymbolPruefen(T(x, "symbol")), Name: T(x, "name")))
            .DistinctBy(x => x.Symbol).Select(x => (x.Symbol, x.Name.Length > 0 ? x.Name[..Math.Min(80, x.Name.Length)] : x.Symbol)).ToArray();
        if (coins.Length == 0) throw new BoersenFehler("Wähle mindestens eine Münze");
        if (coins.Length > Hoechstens) throw new BoersenFehler($"Höchstens {Hoechstens} Münzen auf einmal");
        if (coins.FirstOrDefault(x => !x.Symbol.EndsWith("-EUR") && !x.Symbol.EndsWith("-USD")) is { Symbol: not null } falsch) throw new BoersenFehler($"{falsch.Item2} ist keine Kryptowährung");
        var gebuehr = (await spiel.SuchKontenAsync()).FirstOrDefault(x => x.Nutzer == nutzer)?.Gebuehr ?? throw new BoersenFehler("Starte zuerst ein Spiel");
        var neu = new Lauf { Coins = coins };
        lock (_laeufe)
        {
            if (_laeufe.TryGetValue(nutzer, out var alt) && alt.Laeuft) throw new BoersenFehler("Es läuft schon eine Analyse. Warte kurz oder brich sie ab.");
            _laeufe[nutzer] = neu;
        }
        _ = Task.Run(() => LaufenAsync(neu, gebuehr));
        return new { ok = true };
    }

    public object Abbrechen(string nutzer)
    {
        if (_laeufe.TryGetValue(nutzer, out var l) && l.Laeuft) l.Ende.Cancel();
        return new { ok = true };
    }

    private async Task LaufenAsync(Lauf l, Func<double, double> gebuehr)
    {
        var dran = false;
        try
        {
            await _platz.WaitAsync(l.Ende.Token);
            dran = true;
            foreach (var (symbol, name) in l.Coins)
            {
                (l.Gerade, l.Schritt) = (name, "Kurse werden geholt");
                Volatile.Write(ref l.Anteil, 0);
                l.Fertig[symbol] = await EineAsync(symbol, name, gebuehr, (s, a) => { l.Schritt = s; Volatile.Write(ref l.Anteil, a); }, l.Ende.Token);
            }
        }
        catch (OperationCanceledException) when (l.Ende.IsCancellationRequested) { }
        catch (Exception ex) { logger.LogError(ex, "Coin-Analyse fehlgeschlagen"); }
        finally
        {
            if (dran) _platz.Release();
            l.Laeuft = false;
        }
    }

    private async Task<object> EineAsync(string symbol, string name, Func<double, double> gebuehr, Action<string, double> stand, CancellationToken ende)
    {
        object Fehlt(string hinweis) => new { symbol, name, bereit = false, hinweis };
        try
        {
            double jetzt = BoersenKurse.Jetzt(), heute = Math.Floor(jetzt / Tag) * Tag;
            var takt = BoersenKrypto.Takt(BoersenTakt.Lesen("60m"), symbol);
            var stunden = (await BoersenKrypto.VerlaufAsync(symbol, heute - takt.MaxTageZurueck * Tag, heute, "60m")).Kerzen;
            // Tageskurse nur als Vorlauf für lange Schnitte; gelernt wird allein im 4-Stunden-Takt.
            var tage = (await BoersenKurse.VerlaufAsync(symbol, heute - (takt.MaxTageZurueck + SuchMarkt.Vorlauf + 60) * Tag, heute, "1d")).Kerzen;
            ende.ThrowIfCancellationRequested();
            return await Task.Run(() => Rechnen(symbol, name, tage, stunden, heute, gebuehr, stand, ende), ende) ?? Fehlt("Zu wenige oder lückenhafte Kurse. Nötig sind gut anderthalb Jahre im Stundentakt.");
        }
        catch (ArgumentException) { return Fehlt("Für diese Münze gibt es keine Stundenkurse."); }
        catch (Exception ex) when (ex is KursdienstPause or HttpRequestException or InvalidOperationException or JsonException || ex is TaskCanceledException && !ende.IsCancellationRequested)
        { return Fehlt("Der Kursdienst antwortet gerade nicht. Versuch es in ein paar Minuten noch einmal."); }
    }

    /// <summary>Was eine Regel in der Lernzeit brachte, in Prozentpunkten je 30 Tage. Timing = Ertrag minus gleich viel Geld gehalten</summary>
    private readonly record struct Note(double Timing, double Ertrag, double Halten, double ImMarkt);
    /// <summary>Ein Abschnitt der Prüfung, alles in Prozent</summary>
    internal sealed record Abschnitt(double Von, double Bis, double Ertrag, double Halten, double Abstand, double Timing, int Kaeufe, int Verkaeufe);

    /// <summary>null, wenn die Kurse nicht reichen. <paramref name="heute"/> ist Mitternacht (Weltzeit): Dort beginnt auch jede 4-Stunden-Kerze, keine reicht über einen Schnitt.</summary>
    internal static object? Rechnen(string symbol, string name, IReadOnlyList<Kerze> tage, IReadOnlyList<Kerze> stunden, double heute, Func<double, double> gebuehr, Action<string, double> stand, CancellationToken ende)
    {
        var schnitt = heute - Abschnitte * AbschnittTage * Tag;
        var m = new SuchMarkt([.. tage.Where(k => k.Ts < schnitt)], [.. stunden.Where(k => k.Ts < schnitt)]);
        if (m.FeinAb >= m.K.Length) return null;
        var fenster = new List<(int Von, int Bis)>();
        for (var b = schnitt; b - AbschnittTage * Tag >= m.K[m.FeinAb].Ts; b -= 7 * Tag)
            if ((Von: Vor(m, b - AbschnittTage * Tag), Bis: Vor(m, b)) is var f && Voll(f)) fenster.Add(f);
        var voll = new SuchMarkt([.. tage.Where(k => k.Ts < heute)], [.. stunden.Where(k => k.Ts < heute)]);
        var pruef = Enumerable.Range(0, Abschnitte).Select(i => (Von: Vor(voll, schnitt + i * AbschnittTage * Tag), Bis: Vor(voll, schnitt + (i + 1) * AbschnittTage * Tag))).ToArray();
        if (fenster.Count < MindestFenster || !pruef.All(Voll)) return null;

        // ── 1. Wie tickt die Münze? Nur aus der Lernzeit ──
        stand("Die Münze wird ausgemessen", 0.05);
        var geb = gebuehr(Startgeld) / Startgeld;
        // Krypto wird rund um die Uhr gehandelt: Ein Takt dauert wirklich vier Stunden.
        var a = BoersenKursAnalyse.Rechnen(m.K, m.FeinAb, m.K.Length, BoersenTakt.Lesen("4h") with { KalenderSek = 14400 }, geb, Startgeld, 0, 0);
        var (trend, unsicher) = Trendmass(m);
        var art = trend > 1 + unsicher ? "trend" : trend < 1 - unsicher ? "zurueck" : "offen";
        string[] mit = ["stieg", "ueber", "tief", "ausbruch", "serieauf", "rsiauf", "bandoben", "schnittauf", "macdauf", "stochauf", "steigt", "kreuzauf"], gegen = ["fall", "unter", "hoch", "boden", "serieab", "rsiab", "bandunten", "stochab", "wendeauf"];
        // Immer das ganze Geld: Nur dann ist der Vergleich mit dem Halten sauber.
        var p = new SuchProfil("Coin-Analyse", "", art == "trend" ? mit : art == "zurueck" ? gegen : [.. mit, .. gegen], [1.0], 0.2, false);
        // Eine Verlustgrenze enger als die gewöhnliche Gegenbewegung risse ständig, eine viel weitere nie.
        var (eng, weit) = (Math.Max(2, a.Dip90 * 0.5), Math.Max(10, a.Dip90 * 2.5));
        bool Erlaubt(SuchPaket s) => p.Passt(s) && s.Verkauf[0] is var v && (v.Art is not ("verlust" or "nachzug" or "gewinn") || v.Zahl >= eng && v.Zahl <= weit);

        // ── 2. Suchen ──
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Faeden, CancellationToken = ende };
        long probiert = 0;
        (SuchPaket P, Note N)?[] Alle(IReadOnlyList<SuchPaket> l, Action<double>? melden = null)
        {
            var aus = new (SuchPaket, Note)?[l.Count];
            var fertig = 0;
            Parallel.For(0, l.Count, opt, () => (SuchMarkt.Plan?)null, (i, _, platz) =>
            {
                platz = m.Planen(l[i], platz);
                if (Bewerten(m, platz, fenster, gebuehr) is { } n) aus[i] = (l[i], n);
                if (Interlocked.Increment(ref fertig) % 2000 == 0) melden?.Invoke(fertig / (double)l.Count);
                return platz;
            }, _ => { });
            probiert += l.Count;
            return aus;
        }
        // Fester Zufall: dieselbe Münze am selben Tag ergibt dasselbe Ergebnis.
        var zufall = new Random(symbol.Aggregate(17, (h, c) => h * 31 + c));
        var wuerfe = new List<SuchPaket>(Wuerfe);
        while (wuerfe.Count < Wuerfe) if (p.Wuerfeln(zufall) is var s && Erlaubt(s)) wuerfe.Add(s);
        stand("Regeln werden ausprobiert", 0.1);
        var erste = Alle(wuerfe, x => stand("Regeln werden ausprobiert", 0.1 + 0.4 * x)).OfType<(SuchPaket P, Note N)>().ToArray();
        // Von verschiedenen Kaufsätzen aus weiter, sonst enden alle am selben Gipfel.
        var spitze = erste.OrderByDescending(x => x.N.Timing).DistinctBy(x => x.P.Kauf[0].Art).Take(Verbessern).ToArray();
        for (var i = 0; i < spitze.Length; i++)
        {
            int[] schritte = [.. Enumerable.Range(0, SuchProfil.Ablauf.Length).Where(x => SuchProfil.Ablauf[x].Stelle is 0 or 1 or SuchProfil.PauseStelle)];
            for (int ohne = 0, n = 0; ohne < schritte.Length && n < 5 * schritte.Length; n++)
            {
                stand("Die besten werden verfeinert", 0.5 + 0.45 * (i + Math.Min(0.95, n / 15.0)) / spitze.Length);
                var bester = Alle([.. p.Reihe(spitze[i].P, schritte[n % schritte.Length]).Where(Erlaubt)]).OfType<(SuchPaket P, Note N)>().DefaultIfEmpty(spitze[i]).MaxBy(x => x.N.Timing);
                if (bester.N.Timing > spitze[i].N.Timing + 1e-9) (spitze[i], ohne) = (bester, 0); else ohne++;
            }
        }

        // ── 3. Prüfen: hier zum ersten Mal die letzten vier Monate ──
        stand("Prüfung an den letzten vier Monaten", 0.97);
        Abschnitt[] Pruefen(SuchPaket s, double imMarkt, List<SuchMarkt.Handel>? buch = null)
        {
            var plan = voll.Planen(s);
            return [.. pruef.Select(f =>
            {
                var mein = new List<SuchMarkt.Handel>();
                var (e, h, _) = voll.Spielen(plan, f, Startgeld, gebuehr, new int[2 * SuchMarkt.Plaetze], mein);
                buch?.AddRange(mein);
                return new Abschnitt(voll.K[f.Von + 1].Ts, voll.K[f.Bis].Ts + 14400, e * 100, h * 100, (e - h) * 100, (e - imMarkt * h) * 100, mein.Count(x => x.Kauf), mein.Count(x => !x.Kauf));
            })];
        }
        var halten = pruef.Select(f => (voll.K[f.Bis].Close / voll.K[f.Von + 1].Open - 1) * 100).ToArray();
        object? regel = null, gewuerfelt = null;
        var urteil = "nichts";
        if (spitze.Length > 0 && spitze.MaxBy(x => x.N.Timing) is var sieger && sieger.N.Timing > 0)
        {
            var buch = new List<SuchMarkt.Handel>();
            var teile = Pruefen(sieger.P, sieger.N.ImMarkt, buch);
            var (abstand, timing, besser) = (teile.Sum(x => x.Abstand) / Abschnitte, teile.Sum(x => x.Timing) / Abschnitte, teile.Count(x => x.Abstand > 0));
            regel = new
            {
                kaufen = SuchMarkt.Text(sieger.P.Kauf[0]), verkaufen = SuchMarkt.Text(sieger.P.Verkauf[0]), pause = sieger.P.Pause, abstand, timing, besser, ertrag = teile.Average(x => x.Ertrag), abschnitte = teile,
                gelernt = new { timing = sieger.N.Timing, abstand = sieger.N.Ertrag - sieger.N.Halten, imMarkt = sieger.N.ImMarkt * 100 }, handel = buch,
            };
            var andere = erste.Take(Vergleich).AsParallel().WithDegreeOfParallelism(Faeden).Select(x => Pruefen(x.P, x.N.ImMarkt).Average(y => y.Abstand)).ToArray();
            var schlechter = 100.0 * andere.Count(x => x < abstand) / andere.Length;
            gewuerfelt = new { zahl = andere.Length, abstand = andere.Average(), schlechter };
            // In fallenden Monaten schlagen auch gewürfelte Regeln das Halten. „besser“ heißt deshalb: in drei von vier Abschnitten, mit gutem Timing und klar vor den gewürfelten.
            urteil = buch.Count == 0 ? "nie" : abstand <= 0 ? "halten" : timing <= 0 ? "weniger" : besser >= 3 && schlechter >= 75 ? "besser" : "gemischt";
        }
        return new
        {
            symbol, name, bereit = true, urteil, stand = heute, lernVon = m.K[m.FeinAb].Ts, lernBis = schnitt, zeitraeume = fenster.Count, probiert, gebuehr = geb * 100,
            halten = halten.Average(), haltenTeile = halten, regel, gewuerfelt,
            tickt = new { jahr = a.SchwankungJahr, dip75 = a.Dip75, dip90 = a.Dip90, dipMax = a.DipMax, dipTage = a.DipTakte / 6.0, trend, unsicher, art, eng, weit },
            kurve = voll.K[pruef[0].Von..].Select(k => new[] { k.Ts, k.Close }).ToArray(),
        };
    }

    /// <summary>Die letzte Kerze, die vor dieser Zeit beginnt</summary>
    private static int Vor(SuchMarkt m, double ts)
    {
        int a = 0, b = m.K.Length;
        while (a < b) { var x = (a + b) / 2; if (m.K[x].Ts < ts) a = x + 1; else b = x; }
        return a - 1;
    }
    /// <summary>Von 180 Kerzen dürfen einige fehlen, aber nicht viele.</summary>
    private static bool Voll((int Von, int Bis) f) => f.Von >= 0 && f.Bis - f.Von >= AbschnittTage * 6 * 0.8;

    /// <summary>null, wenn die Regel zu selten kauft (in weniger als einem Drittel der Zeiträume), kaum je Geld anlegt oder ihr Verkaufssatz fast nie drankommt.</summary>
    private static Note? Bewerten(SuchMarkt m, SuchMarkt.Plan plan, List<(int Von, int Bis)> fenster, Func<double, double> gebuehr)
    {
        Span<int> genutzt = stackalloc int[2 * SuchMarkt.Plaetze];
        genutzt.Clear();
        double e = 0, h = 0, im = 0;
        var (n, gekauft) = (fenster.Count, 0);
        for (var i = 0; i < n; i++)
        {
            var (x, y, z) = m.Spielen(plan, fenster[i], Startgeld, gebuehr, genutzt);
            e += x; h += y; im += z;
            if (z > 0) gekauft++;
            else if ((gekauft + n - 1 - i) * 3 < n) return null;
        }
        (e, h, im) = (e / n, h / n, im / n);
        return im < 0.2 || genutzt[SuchMarkt.Plaetze] * 20 < n ? null : new Note((e - im * h) * 100, e * 100, h * 100, im);
    }

    /// <summary>Schwankt die Münze über eine Woche mehr (Bewegungen setzen sich fort, über 1) oder weniger (sie kehrt um, unter 1), als es die Schwankung je vier Stunden erwarten lässt?
    /// Dazu die Unsicherheit bei reinem Zufall (zwei Standardfehler): Innerhalb davon ist nichts zu erkennen.</summary>
    private static (double Mass, double Unsicher) Trendmass(SuchMarkt m)
    {
        const int k = 42;
        var r = new double[m.K.Length - m.FeinAb - 1];
        for (var i = 0; i < r.Length; i++) r[i] = Math.Log(m.K[m.FeinAb + i + 1].Close / m.K[m.FeinAb + i].Close);
        var mittel = r.Average();
        double eins = r.Sum(x => (x - mittel) * (x - mittel)) / r.Length, woche = 0, lang = 0;
        for (var i = 0; i < r.Length; i++)
        {
            woche += r[i] - mittel;
            if (i >= k) woche -= r[i - k] - mittel;
            if (i >= k - 1) lang += woche * woche;
        }
        return eins <= 0 ? (1, 1) : (lang / (r.Length - k + 1) / (k * eins), 2 * Math.Sqrt(2.0 * (2 * k - 1) * (k - 1) / (3.0 * k * r.Length)));
    }
}
