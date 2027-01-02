using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Data;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Fehler, deren Text der Spieler sehen darf (z. B. „Nicht genug Guthaben“).</summary>
public sealed class BoersenFehler(string nachricht) : Exception(nachricht);

/// <summary>
/// Börsenspiel (Paper-Trading mit echten Kursen): ein Depot je angemeldetem Nutzer.
/// Portiert aus dem Python-Börsenspiel (server.py). Die Spielstände liegen im Speicher und werden
/// nach jeder Änderung als JSON in der Tabelle „BoersenDepots“ gesichert. Der <see cref="BoersenMotor"/>
/// prüft offene Orders aller Nutzer alle 20 Sekunden anhand der 1-Minuten-Kerzen.
/// </summary>
public sealed partial class BoersenSpiel(IServiceScopeFactory scopes, ILogger<BoersenSpiel> logger)
{
    private const double Eps = 1e-9;
    private const double VerlaufAbstand = 300;    // Depotwert-Schnappschuss alle 5 Minuten
    private const int MaxVerlauf = 6000;
    private const int MaxOrders = 2000;
    private const int MaxOffeneOrders = 200;
    private const int MaxTransaktionen = 10000;
    private const int MaxWatchlist = 60;
    private static readonly string[] Waehrungen = ["EUR", "USD", "CHF", "GBP"];
    private static readonly string[] StandardWatchlist = ["EUNL.DE", "SAP.DE", "AAPL", "NVDA"];

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Was dieser Server kann. Die Oberfläche (wwwroot) geht schon mit dem Hauptzweig live, der
    /// Serverteil erst mit der nächsten Auslieferung – in diesem Zwischenraum darf die Seite keine
    /// Knöpfe zeigen, hinter denen noch nichts steht. Also fragt sie hier nach, statt zu raten.
    /// Neue Namen hier eintragen, sobald eine Oberfläche sie braucht; alte nur zusammen mit ihrer Funktion entfernen.
    /// </summary>
    public static readonly string[] Koennen = ["kiteam", "kihandel", "tagestraining", "fondsaufloesen", "kursbereiche", "coinanalyse", "satzfonds", "vorlagen", "kursanalyse", "korbtraining", "fonds", "pause", "fondskaufen", "firma", "autosaetze", "automatik", "fondsbearbeiten", "mitlauf", "risiko", "spargrenzen", "sparfein", "tiefkauf", "eigenestufen", "handelsquote", "stufenwahl", "kursstufen", "verkaufsuche", "seeds", "grundstock", "grundstockeinzel", "runden", "live", "liveindex", "livezeit", "livepruefen", "livekurz", "taktfein", "beenden", "liverahmen", "liveergebnis", "livemehrere", "handelsbild", "kitraining", "kipruefen", "liveeinmal", "wissen", "kimarathon", "eigeneindizes", "papierwahl", "zweiterlauf", "assistent", "livestrang", "kikrypto", "bremsesofort", "massentest", "tendenz", "massentestauto", "entwicklung", "kaufsuche", "fondshandeln", "paketagent", "paketfonds", "lage", "nachrichten"];

    private sealed class Eintrag
    {
        public BoersenStand? Stand;
        public long Version;
        public bool Geloescht;
    }

    private readonly ConcurrentDictionary<string, Eintrag> _cache = new();
    private readonly ConcurrentDictionary<string, long> _geschrieben = new();
    private readonly SemaphoreSlim _ladeSperre = new(1, 1);
    private readonly SemaphoreSlim _schreibSperre = new(1, 1);
    private bool _alleGeladen;

    // ───────────────────────────── Speicher ─────────────────────────────

    private async Task<Eintrag> EintragAsync(string nutzer)
    {
        if (_cache.TryGetValue(nutzer, out var e)) return e;
        await _ladeSperre.WaitAsync();
        try
        {
            if (_cache.TryGetValue(nutzer, out e)) return e;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var zeile = await db.BoersenDepots.AsNoTracking().FirstOrDefaultAsync(d => d.UserId == nutzer);
            e = new Eintrag
            {
                // Nachruesten: Agenten aus der Zeit vor den Sätzen bekommen ihre Sätze.
                Stand = zeile is null ? null
                    : BoersenAgentSatz.Nachruesten(JsonSerializer.Deserialize<BoersenStand>(zeile.Daten, Json)),
            };
            _cache[nutzer] = e;
            return e;
        }
        finally { _ladeSperre.Release(); }
    }

    /// <summary>Lädt beim Start alle Depots, damit der Motor auch Orders von Nutzern prüft, die gerade nicht online sind.</summary>
    public async Task AlleLadenAsync()
    {
        if (_alleGeladen) return;
        await _ladeSperre.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var zeile in await db.BoersenDepots.AsNoTracking().ToListAsync())
            {
                if (_cache.ContainsKey(zeile.UserId)) continue;
                try
                {
                    _cache[zeile.UserId] = new Eintrag
                    {
                        Stand = BoersenAgentSatz.Nachruesten(JsonSerializer.Deserialize<BoersenStand>(zeile.Daten, Json)),
                    };
                }
                catch (JsonException ex)
                {
                    logger.LogError(ex, "Börsenspiel: Depot eines Nutzers ist beschädigt und wird übersprungen.");
                }
            }
            _alleGeladen = true;
        }
        finally { _ladeSperre.Release(); }
    }

    /// <summary>Nur innerhalb von lock(eintrag) aufrufen; gibt den Schreibauftrag zurück.</summary>
    private (string Json, long Version) Vormerken(Eintrag e)
    {
        e.Version++;
        return (JsonSerializer.Serialize(e.Stand, Json), e.Version);
    }

    private async Task SchreibenAsync(string nutzer, Eintrag e, (string Json, long Version) auftrag)
    {
        await _schreibSperre.WaitAsync();
        try
        {
            if (e.Geloescht) return;
            if (_geschrieben.TryGetValue(nutzer, out var zuletzt) && zuletzt >= auftrag.Version) return;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var jetzt = DateTime.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""BoersenDepots"" (""UserId"", ""Daten"", ""Geaendert"") VALUES ({nutzer}, {auftrag.Json}, {jetzt})
                ON CONFLICT(""UserId"") DO UPDATE SET ""Daten"" = excluded.""Daten"", ""Geaendert"" = excluded.""Geaendert""");
            _geschrieben[nutzer] = auftrag.Version;
        }
        finally { _schreibSperre.Release(); }
    }

    /// <summary>Beim Löschen eines Kontos: Depot aus dem Speicher nehmen und laufende Schreibvorgänge abwarten.
    /// Die Zeile in der Datenbank löscht danach die Konto-Löschung selbst.</summary>
    public async Task VergessenAsync(string nutzer)
    {
        if (_cache.TryRemove(nutzer, out var e))
            lock (e) e.Geloescht = true;
        Interlocked.Increment(ref RanglistenStand);
        await _schreibSperre.WaitAsync();
        _geschrieben.TryRemove(nutzer, out _);
        _schreibSperre.Release();
    }

    // ───────────────────────────── Hilfen ─────────────────────────────

    private static string NeueId(int laenge = 10) => Guid.NewGuid().ToString("N")[..laenge];

    private static string Fmt(double x, int d = 2) => x.ToString("N" + d, CultureInfo.GetCultureInfo("de-DE"));

    /// <summary>
    /// Die Ordergebühr: fix plus Prozent, nach unten durch die Mindest- und nach oben durch die
    /// Höchstgebühr begrenzt. Der Deckel ist neu (25.12.2026) – ohne ihn rechnete das Spiel bei
    /// großen Orders viel zu teuer, denn jede Direktbank deckelt.
    /// </summary>
    private static double Gebuehr(BoersenStand s, double betrag)
    {
        var g = Math.Max(s.Settings.FeeFixed + betrag * s.Settings.FeePct / 100.0, s.Settings.FeeMin);
        return s.Settings.FeeMax > 0 ? Math.Min(g, s.Settings.FeeMax) : g;
    }

    private static double ReserviertesGeld(BoersenStand s) =>
        s.Orders.Where(o => o.Status == "open" && o.Side == "buy").Sum(o => o.Reserved);

    private static double ReservierteStuecke(BoersenStand s, string sym)
    {
        var gruppen = new Dictionary<string, double>();
        foreach (var o in s.Orders)
        {
            if (o.Status != "open" || o.Side != "sell" || o.Symbol != sym) continue;
            var g = o.Oco ?? o.Id;
            gruppen[g] = Math.Max(gruppen.GetValueOrDefault(g), o.Qty);
        }
        return gruppen.Values.Sum();
    }

    private static double? Zahl(JsonNode? v, string name, bool pflicht = true, bool positiv = true)
    {
        double x;
        if (v is null || (v is JsonValue jv && jv.TryGetValue<string>(out var leer) && string.IsNullOrWhiteSpace(leer)))
        {
            if (pflicht) throw new BoersenFehler($"{name} fehlt");
            return null;
        }
        if (v is JsonValue w && w.TryGetValue<double>(out var d)) x = d;
        else if (v is JsonValue t && t.TryGetValue<string>(out var s)
                 && double.TryParse(s.Trim().Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) x = p;
        else throw new BoersenFehler($"{name} ist keine Zahl");
        if (double.IsNaN(x) || double.IsInfinity(x)) throw new BoersenFehler($"{name} ist keine Zahl");
        if (positiv && x <= 0) throw new BoersenFehler($"{name} muss größer 0 sein");
        return x;
    }

    private static double Pflicht(JsonNode? v, string name) => Zahl(v, name)!.Value;

    private static string? Text(JsonObject d, string name) =>
        d[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool? Wahr(JsonObject d, string name) =>
        d[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static BoersenOrder NeueOrder(string sym, string name, string? waehrung, string seite, string typ, double stueck,
        double? limit = null, double? stop = null, double? trailPct = null, double? trailRef = null, double? gueltigBis = null,
        BoersenAnhang? anhang = null, string? oco = null, string? eltern = null, double reserviert = 0)
    {
        var jetzt = Uhr();
        return new BoersenOrder
        {
            Id = NeueId(), Created = jetzt, Symbol = sym, Name = name, Currency = waehrung, Side = seite, Type = typ, Qty = stueck,
            Limit = limit, Stop = stop, TrailPct = trailPct, TrailRef = trailRef, ValidUntil = gueltigBis, Attach = anhang,
            Oco = oco, Parent = eltern, Reserved = reserviert, LastChecked = jetzt,
        };
    }

    // ───────────────────────────── Order-Ausführung ─────────────────────────────

    /// <summary>Führt eine Order zum Preis (Handelswährung) aus. Rückgabe true bei Erfolg.</summary>
    private static bool Ausfuehren(BoersenStand s, BoersenOrder o, double preis, double ts, double fx)
    {
        var basis = s.Settings.Currency;
        var stueck = o.Qty;
        var brutto = stueck * preis * fx;
        var gebuehr = Gebuehr(s, brutto);
        var sym = o.Symbol;
        s.Positions.TryGetValue(sym, out var pos);
        double gesamt;
        double? realisiert = null;
        if (o.Side == "buy")
        {
            gesamt = brutto + gebuehr;
            var verfuegbar = s.Cash - (ReserviertesGeld(s) - o.Reserved);
            if (gesamt > verfuegbar + 0.005)
            {
                o.Status = "rejected";
                o.Reason = $"Nicht genug Guthaben ({Fmt(gesamt)} {basis} benötigt)";
                o.ClosedAt = ts;
                o.Reserved = 0;
                return false;
            }
            s.Cash -= gesamt;
            if (pos is null)
                s.Positions[sym] = pos = new BoersenPosition { Symbol = sym, Name = o.Name, Currency = o.Currency, Opened = ts };
            pos.Qty += stueck;
            pos.Cost += gesamt;
        }
        else
        {
            if (pos is null || pos.Qty + Eps < stueck)
            {
                o.Status = "rejected";
                o.Reason = "Nicht genug Stücke im Depot";
                o.ClosedAt = ts;
                return false;
            }
            var schnitt = pos.Cost / pos.Qty;
            var erloes = brutto - gebuehr;
            realisiert = erloes - schnitt * stueck;
            s.Cash += erloes;
            pos.Qty -= stueck;
            pos.Cost -= schnitt * stueck;
            if (pos.Qty < 1e-7) s.Positions.Remove(sym);
            gesamt = erloes;
        }
        o.Status = "filled";
        o.FilledPrice = preis;
        o.ClosedAt = ts;
        o.Reserved = 0;
        s.Transactions.Add(new BoersenTransaktion
        {
            Id = NeueId(), Ts = ts, OrderId = o.Id, Symbol = sym, Name = o.Name, Side = o.Side, Type = o.Type, Qty = stueck,
            Price = preis, Currency = o.Currency, Fx = fx, Gross = brutto, Fee = gebuehr, Total = gesamt, Realized = realisiert,
        });
        // OCO: Partner-Orders streichen
        if (o.Oco is not null)
            foreach (var andere in s.Orders)
                if (andere != o && andere.Oco == o.Oco && andere.Status == "open")
                {
                    andere.Status = "cancelled";
                    andere.Reason = "OCO – Gegenorder ausgeführt";
                    andere.ClosedAt = ts;
                }
        // Angehängte Stop-Loss / Take-Profit erzeugen
        if (o.Side == "buy" && o.Attach is { } a)
        {
            var gruppe = a.Sl is not null && a.Tp is not null ? NeueId(8) : null;
            if (a.Sl is double sl)
            {
                BoersenOrder kind;
                if (a.SlMode == "trail")
                {
                    kind = NeueOrder(sym, o.Name, o.Currency, "sell", "trailing", stueck, trailPct: sl, trailRef: preis, eltern: o.Id, oco: gruppe);
                    kind.Stop = preis * (1 - sl / 100);
                }
                else
                {
                    var stop = a.SlMode == "pct" ? preis * (1 - sl / 100) : sl;
                    kind = NeueOrder(sym, o.Name, o.Currency, "sell", "stop", stueck, stop: Math.Round(stop, 6), eltern: o.Id, oco: gruppe);
                }
                s.Orders.Add(kind);
            }
            if (a.Tp is double tp)
            {
                var limit = a.TpMode == "pct" ? preis * (1 + tp / 100) : tp;
                s.Orders.Add(NeueOrder(sym, o.Name, o.Currency, "sell", "limit", stueck, limit: Math.Round(limit, 6), eltern: o.Id, oco: gruppe));
            }
        }
        return true;
    }

    /// <summary>Prüft eine Kerze gegen die Order. Gibt den Ausführungspreis zurück oder null.</summary>
    private static double? KerzePruefen(BoersenOrder o, Kerze c)
    {
        var kauf = o.Side == "buy";
        switch (o.Type)
        {
            case "market":
                return c.Open;
            case "limit":
            {
                var l = o.Limit!.Value;
                if (kauf && c.Low <= l) return Math.Min(c.Open, l);
                if (!kauf && c.High >= l) return Math.Max(c.Open, l);
                return null;
            }
            case "stop":
            {
                var st = o.Stop!.Value;
                if (kauf && c.High >= st) return Math.Max(c.Open, st);
                if (!kauf && c.Low <= st) return Math.Min(c.Open, st);
                return null;
            }
            case "stoplimit":
            {
                double st = o.Stop!.Value, l = o.Limit!.Value, bezug = c.Open;
                if (!o.Triggered)
                {
                    if ((kauf && c.High >= st) || (!kauf && c.Low <= st))
                    {
                        o.Triggered = true;
                        o.TriggeredAt = c.Ts;
                        bezug = kauf ? Math.Max(c.Open, st) : Math.Min(c.Open, st);
                    }
                    else return null;
                }
                if (kauf && c.Low <= l) return Math.Min(bezug, l);
                if (!kauf && c.High >= l) return Math.Max(bezug, l);
                return null;
            }
            case "trailing":
            {
                var p = o.TrailPct!.Value / 100.0;
                var bezug = o.TrailRef ?? c.Open;
                if (!kauf)
                {
                    bezug = Math.Max(bezug, c.Open);
                    var ausloeser = bezug * (1 - p);
                    if (c.Low <= ausloeser) return Math.Min(c.Open, ausloeser);
                    bezug = Math.Max(bezug, c.High);
                    o.TrailRef = bezug;
                    o.Stop = bezug * (1 - p);
                }
                else
                {
                    bezug = Math.Min(bezug, c.Open);
                    var ausloeser = bezug * (1 + p);
                    if (c.High >= ausloeser) return Math.Max(c.Open, ausloeser);
                    bezug = Math.Min(bezug, c.Low);
                    o.TrailRef = bezug;
                    o.Stop = bezug * (1 + p);
                }
                return null;
            }
        }
        return null;
    }

    private static void OrderVerarbeiten(BoersenStand s, BoersenOrder o, IEnumerable<Kerze> kerzen, double fx)
    {
        var gueltig = o.ValidUntil;
        var zuletzt = o.LastChecked;
        foreach (var c in kerzen)
        {
            if (c.Ts < zuletzt) continue;
            if (gueltig is double g && c.Ts > g) break;
            if (o.Status != "open") return;
            var preis = KerzePruefen(o, c);
            if (c.Ts > o.LastChecked && !c.Pseudo) o.LastChecked = c.Ts;
            if (preis is double px)
            {
                Ausfuehren(s, o, px, Math.Max(c.Ts, o.Created), fx);
                return;
            }
        }
    }

    private static void Kuerzen(BoersenStand s)
    {
        if (s.Orders.Count > MaxOrders)
        {
            var zuViel = s.Orders.Count - MaxOrders;
            var alt = s.Orders.Where(o => o.Status != "open").OrderBy(o => o.Created).Take(zuViel).ToHashSet();
            s.Orders.RemoveAll(alt.Contains);
        }
        if (s.Transactions.Count > MaxTransaktionen)
            s.Transactions.RemoveRange(0, s.Transactions.Count - MaxTransaktionen);
        if (s.History.Count > MaxVerlauf)
        {
            var haelfte = s.History.Count / 2;
            s.History = s.History.Take(haelfte).Where((_, i) => i % 2 == 0).Concat(s.History.Skip(haelfte)).ToList();
        }
    }

    // ───────────────────────────── Motor (vom BoersenMotor aufgerufen) ─────────────────────────────

    /// <summary>Prüft alle offenen Orders aller Nutzer einmal.</summary>
    public async Task MotorDurchlaufAsync()
    {
        await AlleLadenAsync();
        // Zuerst die Auszeit nachholen: Was damals gekauft worden wäre, kommt vor dem, was jetzt ansteht.
        try { await AgentenNachholenAsync(); }
        catch (KursdienstPause) { }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Börsenspiel: Nachholen fehlgeschlagen."); }
        try { await SparplaeneAusfuehrenAsync(); }
        catch (KursdienstPause) { }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Börsenspiel: Sparpläne fehlgeschlagen."); }
        try { await AgentenAusfuehrenAsync(); }
        catch (KursdienstPause) { }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Börsenspiel: KI-Agenten fehlgeschlagen."); }
        try { await KiTeamNachrechnenAsync(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Börsenspiel: KI-Team-Depots fehlgeschlagen."); }
        try { await DividendenPruefenAsync(); }
        catch (KursdienstPause) { }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Börsenspiel: Dividenden fehlgeschlagen."); }
        var jetzt = BoersenKurse.Jetzt();
        // Je Symbol der früheste noch nicht geprüfte Zeitpunkt und die Spielwährungen
        var symbole = new Dictionary<string, double>();
        var waehrungen = new Dictionary<string, HashSet<string>>();
        foreach (var e in _cache.Values)
            lock (e)
            {
                if (e.Stand is null) continue;
                foreach (var o in e.Stand.Orders.Where(o => o.Status == "open"))
                {
                    symbole[o.Symbol] = Math.Min(symbole.GetValueOrDefault(o.Symbol, jetzt), o.LastChecked);
                    (waehrungen.TryGetValue(o.Symbol, out var w) ? w : waehrungen[o.Symbol] = []).Add(e.Stand.Settings.Currency);
                }
            }

        var daten = new Dictionary<string, (List<Kerze> Kerzen, Dictionary<string, Kurs> Kurse)>();
        foreach (var (sym, seit) in symbole)
        {
            try
            {
                var kerzen = await BoersenKurse.KerzenAsync(sym, seit);
                var kurse = new Dictionary<string, Kurs>();
                foreach (var w in waehrungen[sym])
                    kurse[w] = await BoersenKurse.KursAsync(sym, w);
                daten[sym] = (kerzen, kurse);
            }
            catch (KursdienstPause) { break; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Börsenspiel: Kurse für {Symbol} nicht verfügbar.", sym);
            }
        }

        foreach (var (nutzer, e) in _cache)
        {
            (string, long)? auftrag = null;
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var geaendert = false;
                foreach (var o in s.Orders.ToList())
                {
                    if (o.Status != "open") continue;
                    if (daten.TryGetValue(o.Symbol, out var d) && d.Kurse.TryGetValue(s.Settings.Currency, out var q) && q.Price is double preis)
                    {
                        var live = new List<Kerze>(d.Kerzen);
                        if (q.Open || s.Settings.AfterHours)
                            live.Add(new Kerze(jetzt, preis, preis, preis, preis, Pseudo: true));
                        var vorher = (o.Status, o.TrailRef, o.Triggered);
                        OrderVerarbeiten(s, o, live, q.Fx);
                        if ((o.Status, o.TrailRef, o.Triggered) != vorher) geaendert = true;
                    }
                    if (o.Status == "open" && o.ValidUntil is double g && jetzt > g)
                    {
                        o.Status = "expired";
                        o.Reason = "Gültigkeit abgelaufen";
                        o.ClosedAt = jetzt;
                        o.Reserved = 0;
                        geaendert = true;
                    }
                }
                if (geaendert)
                {
                    Kuerzen(s);
                    auftrag = Vormerken(e);
                }
            }
            if (auftrag is { } a) await SchreibenAsync(nutzer, e, a);
        }

        foreach (var (nutzer, e) in _cache)
        {
            try { await SchnappschussAsync(nutzer, e, erzwingen: false); }
            catch (KursdienstPause) { break; }
        }
    }

    private async Task SchnappschussAsync(string nutzer, Eintrag e, bool erzwingen)
    {
        List<string> symbole;
        string basis;
        lock (e)
        {
            if (e.Stand is not { } s || e.Geloescht) return;
            if (!erzwingen && (s.Positions.Count == 0 && KiTeamWert(s) == 0 || (s.History.Count > 0 && BoersenKurse.Jetzt() - s.History[^1][0] < VerlaufAbstand)))
                return;
            symbole = s.Positions.Keys.ToList();
            basis = s.Settings.Currency;
        }
        var kurse = await BoersenKurse.KurseAsync(symbole, basis);
        (string, long) auftrag;
        lock (e)
        {
            if (e.Stand is not { } s || e.Geloescht) return;
            var wert = s.Cash + KiTeamWert(s);
            foreach (var (sym, p) in s.Positions)
                wert += kurse.TryGetValue(sym, out var q) && q.PriceBase is double pb ? p.Qty * pb : p.Cost;
            s.History.Add([BoersenKurse.Jetzt(), Math.Round(wert, 2)]);
            Kuerzen(s);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    // ───────────────────────────── API ─────────────────────────────

    private async Task<(Eintrag E, BoersenStand S)> SpielAsync(string nutzer)
    {
        var e = await EintragAsync(nutzer);
        var s = e.Stand ?? throw new BoersenFehler("Noch kein Spiel gestartet");
        return (e, s);
    }

    public async Task<string> BasisWaehrungAsync(string nutzer) => (await EintragAsync(nutzer)).Stand?.Settings.Currency ?? "EUR";

    /// <summary>Die Spieleinstellungen (Währung und Gebühren) – mehr braucht ein Training vom Spielstand nicht.</summary>
    internal async Task<BoersenEinstellungen> EinstellungenAsync(string nutzer) => (await SpielAsync(nutzer)).S.Settings;

    /// <summary>Ein Spiel ohne Datenbank, nur zum Rechnen (Rechenprogramm des Tiefentrainings, BoersenTief).</summary>
    internal static BoersenSpiel NurRechnen(string nutzer, BoersenEinstellungen einstellungen)
    {
        var spiel = new BoersenSpiel(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<BoersenSpiel>.Instance);
        spiel._cache[nutzer] = new Eintrag { Stand = new BoersenStand { Settings = einstellungen } };
        return spiel;
    }

    public async Task NeuesSpielAsync(string nutzer, JsonObject d)
    {
        var kapital = Zahl(d["startCapital"], "Startkapital", pflicht: false, positiv: false) ?? 10000;
        if (kapital <= 0) throw new BoersenFehler("Startkapital muss größer 0 sein");
        if (kapital > 1e12) throw new BoersenFehler("Startkapital ist zu groß");
        var waehrung = (Text(d, "currency") ?? "EUR").ToUpperInvariant();
        if (!Waehrungen.Contains(waehrung)) throw new BoersenFehler("Unbekannte Währung");
        var einst = GebuehrenLesen(d, new BoersenEinstellungen { Currency = waehrung, FeeFixed = 1 });
        einst.Fractional = Wahr(d, "fractional") ?? true;
        einst.AfterHours = Wahr(d, "afterHours") ?? false;
        var e = await EintragAsync(nutzer);
        lock (e)
        {
            einst.PlayerName = e.Stand?.Settings.PlayerName;
            einst.Ranking = e.Stand?.Settings.Ranking ?? false;
        }
        (string, long) auftrag;
        lock (e)
        {
            if (e.Geloescht) throw new BoersenFehler("Konto wurde gelöscht");
            var jetzt = BoersenKurse.Jetzt();
            e.Stand = new BoersenStand
            {
                Created = jetzt, Settings = einst, Cash = kapital,
                Deposits = [new BoersenEinzahlung { Ts = jetzt, Amount = kapital, Note = "Startkapital" }],
                Watchlist = e.Stand?.Watchlist ?? [.. StandardWatchlist],
                History = [[jetzt, kapital]],
                Plans = e.Stand?.Plans ?? [],
                Bereiche = e.Stand?.Bereiche ?? [],
                DivChecked = [],
            };
            foreach (var plan in e.Stand.Plans)
            {
                plan.Next = NaechsterTermin(plan, jetzt);
                (plan.Angespart, plan.AngespartSeit, plan.Sofort) = (0, 0, false);
            }
            Interlocked.Increment(ref RanglistenStand);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    private static BoersenEinstellungen GebuehrenLesen(JsonObject d, BoersenEinstellungen st)
    {
        foreach (var (feld, setzen) in new (string, Action<double>)[]
                 { ("feeFixed", v => st.FeeFixed = v), ("feePct", v => st.FeePct = v), ("feeMin", v => st.FeeMin = v),
                   ("feeMax", v => st.FeeMax = v) })
        {
            if (!d.ContainsKey(feld)) continue;
            var v = Zahl(d[feld], "Gebühr", pflicht: false, positiv: false) ?? 0;
            if (v < 0) throw new BoersenFehler("Gebühren dürfen nicht negativ sein");
            if (v > 1e6) throw new BoersenFehler("Gebühr ist zu hoch");
            setzen(v);
        }
        return st;
    }

    public async Task<object> OrderAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var seite = Text(d, "side");
        var typ = Text(d, "type");
        if (seite is not ("buy" or "sell")) throw new BoersenFehler("Ungültige Richtung");
        if (typ is not ("market" or "limit" or "stop" or "stoplimit" or "trailing" or "oco")) throw new BoersenFehler("Ungültiger Ordertyp");
        string basis;
        bool bruchstuecke;
        lock (e) { basis = s.Settings.Currency; bruchstuecke = s.Settings.Fractional; }
        var q = await BoersenKurse.KursAsync(sym, basis);
        var kurs = q.Price!.Value;
        // Kryptowährungen gibt es immer in Bruchteilen (1 Bitcoin kostet oft mehr als das Startkapital).
        if (q.Type == "CRYPTOCURRENCY") bruchstuecke = true;
        var stueck = Pflicht(d["qty"], "Stückzahl");
        if (!bruchstuecke && Math.Abs(stueck - Math.Round(stueck)) > 1e-9)
            throw new BoersenFehler("Nur ganze Stücke erlaubt (Bruchstücke in den Einstellungen aktivierbar)");
        stueck = Math.Round(stueck, 6);
        if (stueck <= 0 || stueck > 1e9) throw new BoersenFehler("Ungültige Stückzahl");
        double? limit = null, stop = null, trail = null;
        if (typ is "limit" or "stoplimit" or "oco") limit = Pflicht(d["limit"], "Limit");
        if (typ is "stop" or "stoplimit" or "oco") stop = Pflicht(d["stop"], "Stop-Kurs");
        if (typ == "trailing")
        {
            trail = Pflicht(d["trailPct"], "Trailing-Abstand %");
            if (trail >= 100) throw new BoersenFehler("Trailing-Abstand muss unter 100 % liegen");
        }
        if (typ == "oco")
        {
            if (seite != "sell") throw new BoersenFehler("OCO gibt es nur für Verkäufe (Stop-Loss + Take-Profit)");
            if (!(stop < kurs && kurs < limit))
                throw new BoersenFehler("OCO: Stop-Loss muss unter, Take-Profit über dem aktuellen Kurs liegen");
        }
        var gueltigBis = Zahl(d["validUntil"], "Gültigkeit", pflicht: false);
        if (gueltigBis is double gb && gb < BoersenKurse.Jetzt()) throw new BoersenFehler("Gültigkeitsdatum liegt in der Vergangenheit");

        BoersenAnhang? anhang = null;
        if (seite == "buy" && (d["sl"] is not null || d["tp"] is not null))
        {
            anhang = new BoersenAnhang();
            if (d["sl"] is not null)
            {
                anhang.Sl = Pflicht(d["sl"], "Stop-Loss");
                anhang.SlMode = Text(d, "slMode") is "pct" or "trail" ? Text(d, "slMode")! : "price";
                if (anhang.SlMode is "pct" or "trail" && anhang.Sl >= 100) throw new BoersenFehler("Stop-Loss-Prozent muss unter 100 liegen");
            }
            if (d["tp"] is not null)
            {
                anhang.Tp = Pflicht(d["tp"], "Take-Profit");
                anhang.TpMode = Text(d, "tpMode") == "pct" ? "pct" : "price";
            }
        }

        var ergebnis = new List<object>();
        var ausgefuehrt = false;
        (string, long) auftrag;
        lock (e)
        {
            if (e.Geloescht || e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            if (s.Orders.Count(o => o.Status == "open") >= MaxOffeneOrders)
                throw new BoersenFehler($"Höchstens {MaxOffeneOrders} offene Orders gleichzeitig");
            double reserve = 0;
            if (seite == "buy")
            {
                var bezug = typ switch
                {
                    "market" => kurs * 1.005, // kleiner Puffer für Kursbewegung
                    "limit" => limit!.Value,
                    "stop" => stop!.Value,
                    "stoplimit" => Math.Max(stop ?? 0, limit ?? 0),
                    _ => kurs * (1 + (trail ?? 0) / 100),
                };
                var schaetzung = stueck * bezug * q.Fx;
                reserve = schaetzung + Gebuehr(s, schaetzung);
                var verfuegbar = s.Cash - ReserviertesGeld(s);
                if (reserve > verfuegbar + 0.005)
                    throw new BoersenFehler($"Nicht genug verfügbares Guthaben: benötigt ca. {Fmt(reserve)} {basis}, verfügbar {Fmt(verfuegbar)} {basis}");
            }
            else
            {
                var vorhanden = s.Positions.TryGetValue(sym, out var pos) ? pos.Qty : 0;
                var frei = vorhanden - ReservierteStuecke(s, sym);
                if (stueck > frei + Eps)
                    throw new BoersenFehler($"Nicht genug freie Stücke: im Depot {Fmt(vorhanden, 4)}, davon frei {Fmt(Math.Max(frei, 0), 4)} (Rest durch offene Verkaufsorders gebunden)");
            }

            var neue = new List<BoersenOrder>();
            var name = q.Name ?? sym;
            if (typ == "oco")
            {
                var gruppe = NeueId(8);
                neue.Add(NeueOrder(sym, name, q.Currency, "sell", "stop", stueck, stop: stop, gueltigBis: gueltigBis, oco: gruppe));
                neue.Add(NeueOrder(sym, name, q.Currency, "sell", "limit", stueck, limit: limit, gueltigBis: gueltigBis, oco: gruppe));
            }
            else
            {
                var o = NeueOrder(sym, name, q.Currency, seite, typ, stueck, limit, stop, trail,
                    typ == "trailing" ? kurs : null, gueltigBis, anhang, reserviert: reserve);
                if (typ == "trailing")
                    o.Stop = seite == "sell" ? kurs * (1 - trail!.Value / 100) : kurs * (1 + trail!.Value / 100);
                neue.Add(o);
            }
            s.Orders.AddRange(neue);
            if (q.Open || s.Settings.AfterHours)
            {
                var pseudo = new Kerze(BoersenKurse.Jetzt(), kurs, kurs, kurs, kurs, Pseudo: true);
                foreach (var o in neue)
                    if (o.Status == "open") OrderVerarbeiten(s, o, [pseudo], q.Fx);
            }
            ausgefuehrt = neue.Any(o => o.Status == "filled");
            foreach (var o in neue)
                ergebnis.Add(new { id = o.Id, status = o.Status, reason = o.Reason, filledPrice = o.FilledPrice });
            Kuerzen(s);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        if (ausgefuehrt)
        {
            try { await SchnappschussAsync(nutzer, e, erzwingen: true); } catch (KursdienstPause) { }
        }
        return new { orders = ergebnis, marketOpen = q.Open };
    }

    public async Task StreichenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            var o = s.Orders.FirstOrDefault(o => o.Id == id && o.Status == "open")
                ?? throw new BoersenFehler("Order nicht gefunden oder nicht mehr offen");
            o.Status = "cancelled";
            o.Reason = "Vom Nutzer gestrichen";
            o.ClosedAt = BoersenKurse.Jetzt();
            o.Reserved = 0;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    public async Task AendernAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");
        string sym, basis;
        bool kauf;
        lock (e)
        {
            var o = s.Orders.FirstOrDefault(o => o.Id == id && o.Status == "open")
                ?? throw new BoersenFehler("Order nicht gefunden oder nicht mehr offen");
            (sym, kauf, basis) = (o.Symbol, o.Side == "buy", s.Settings.Currency);
        }
        var fx = kauf ? (await BoersenKurse.KursAsync(sym, basis)).Fx : 1;
        (string, long) auftrag;
        lock (e)
        {
            var o = s.Orders.FirstOrDefault(o => o.Id == id && o.Status == "open")
                ?? throw new BoersenFehler("Order nicht gefunden oder nicht mehr offen");
            double? limit = o.Limit, stop = o.Stop, trail = o.TrailPct;
            if (d.ContainsKey("limit") && o.Type is "limit" or "stoplimit") limit = Pflicht(d["limit"], "Limit");
            if (d.ContainsKey("stop") && o.Type is "stop" or "stoplimit") stop = Pflicht(d["stop"], "Stop-Kurs");
            if (d.ContainsKey("trailPct") && o.Type == "trailing")
            {
                trail = Pflicht(d["trailPct"], "Trailing-Abstand");
                if (trail >= 100) throw new BoersenFehler("Trailing-Abstand muss unter 100 % liegen");
            }
            var reserve = o.Reserved;
            if (o.Side == "buy")
            {
                var bezug = Math.Max(limit ?? 0, stop ?? 0);
                if (bezug > 0)
                {
                    var schaetzung = o.Qty * bezug * fx;
                    reserve = schaetzung + Gebuehr(s, schaetzung);
                    var verfuegbar = s.Cash - ReserviertesGeld(s) + o.Reserved;
                    if (reserve > verfuegbar + 0.005) throw new BoersenFehler("Nicht genug Guthaben für das geänderte Limit");
                }
            }
            (o.Limit, o.Stop, o.TrailPct, o.Reserved) = (limit, stop, trail, reserve);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    public async Task WatchlistAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var entfernen = Text(d, "action") == "remove";
        if (!entfernen) await BoersenKurse.MetaAsync(sym); // prüft, ob es das Wertpapier gibt
        (string, long) auftrag;
        lock (e)
        {
            if (entfernen) s.Watchlist.Remove(sym);
            else if (!s.Watchlist.Contains(sym))
            {
                if (s.Watchlist.Count >= MaxWatchlist) throw new BoersenFehler($"Höchstens {MaxWatchlist} Einträge auf der Watchlist");
                s.Watchlist.Add(sym);
            }
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    public async Task EinstellungenAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            var neu = GebuehrenLesen(d, new BoersenEinstellungen
            {
                Currency = s.Settings.Currency, FeeFixed = s.Settings.FeeFixed, FeePct = s.Settings.FeePct,
                FeeMin = s.Settings.FeeMin, FeeMax = s.Settings.FeeMax,
                Fractional = Wahr(d, "fractional") ?? s.Settings.Fractional,
                AfterHours = Wahr(d, "afterHours") ?? s.Settings.AfterHours,
                PlayerName = d.ContainsKey("playerName") ? SpielernamePruefen(Text(d, "playerName")) : s.Settings.PlayerName,
                Ranking = Wahr(d, "ranking") ?? s.Settings.Ranking,
            });
            s.Settings = neu;
            auftrag = Vormerken(e);
            Interlocked.Increment(ref RanglistenStand);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    public async Task GeldAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var betrag = Zahl(d["amount"], "Betrag", positiv: false)!.Value;
        if (betrag == 0) throw new BoersenFehler("Betrag fehlt");
        if (Math.Abs(betrag) > 1e12) throw new BoersenFehler("Betrag ist zu groß");
        (string, long) auftrag;
        lock (e)
        {
            if (betrag < 0 && -betrag > s.Cash - ReserviertesGeld(s) + 0.005)
                throw new BoersenFehler("Auszahlung höher als verfügbares Guthaben");
            s.Cash += betrag;
            s.Deposits.Add(new BoersenEinzahlung { Ts = BoersenKurse.Jetzt(), Amount = betrag, Note = betrag > 0 ? "Einzahlung" : "Auszahlung" });
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        try { await SchnappschussAsync(nutzer, e, erzwingen: true); } catch (KursdienstPause) { }
    }

    // ───────────────────────────── Spielername ─────────────────────────────

    public const int MaxSpielername = 30;

    private static string? SpielernamePruefen(string? name)
    {
        name = System.Text.RegularExpressions.Regex.Replace((name ?? "").Trim(), @"\s+", " ");
        if (name.Length == 0) return null;
        if (name.Length > MaxSpielername) throw new BoersenFehler($"Der Spielername darf höchstens {MaxSpielername} Zeichen haben");
        if (name.Any(char.IsControl)) throw new BoersenFehler("Der Spielername enthält ungültige Zeichen");
        return name;
    }

    internal static string AnzeigeName(string nutzer, BoersenStand s) => s.Settings.PlayerName ?? nutzer;

    // ───────────────────────────── Sparpläne ─────────────────────────────

    private const int MaxSparplaene = 30;
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    /// <summary>Nächster Ausführungstermin nach <paramref name="nach"/>: 10:00 Uhr deutscher Zeit am gewählten Tag.</summary>
    internal static double NaechsterTermin(BoersenSparplan p, double nach)
    {
        if (p.Interval == "takt") return nach + p.Takt * 3600;
        var lokal = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds((long)(nach * 1000)), Berlin).DateTime;
        DateTime kandidat;
        if (p.Interval == "weekly")
        {
            var ziel = (DayOfWeek)(p.Day % 7);
            kandidat = lokal.Date.AddHours(10);
            while (kandidat.DayOfWeek != ziel || kandidat <= lokal) kandidat = kandidat.AddDays(1);
        }
        else
        {
            kandidat = new DateTime(lokal.Year, lokal.Month, p.Day, 10, 0, 0);
            if (kandidat <= lokal) kandidat = kandidat.AddMonths(1);
        }
        return new DateTimeOffset(kandidat, Berlin.GetUtcOffset(kandidat)).ToUnixTimeMilliseconds() / 1000.0;
    }

    public async Task<object> SparplanAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");
        var betrag = Pflicht(d["amount"], "Sparrate");
        if (betrag < 1) throw new BoersenFehler("Die Sparrate muss mindestens 1 betragen");
        if (betrag > 1e9) throw new BoersenFehler("Sparrate ist zu groß");
        var intervall = Text(d, "interval") is "weekly" or "takt" ? Text(d, "interval")! : "monthly";
        var takt = SparTaktLesen(d["takt"], pflicht: intervall == "takt" && id is null);
        var tag = (int)(Zahl(d["day"], "Tag", pflicht: false) ?? 1);
        if (intervall == "monthly" && tag is < 1 or > 28) throw new BoersenFehler("Tag im Monat: 1 bis 28");
        if (intervall == "weekly" && tag is < 1 or > 5) throw new BoersenFehler("Wochentag: Montag bis Freitag");
        var aktiv = Wahr(d, "active") ?? true;
        // Fehlen diese Felder, bleiben die Grenzen des Plans, wie sie sind.
        var grenzen = GrenzenLesen(d["grenzen"]);
        var geduld = GeduldLesen(d["geduld"]);
        var alleGrenzen = Wahr(d, "alle");
        string? sym = null, name = null;
        if (id is null)
        {
            sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
            var meta = await BoersenKurse.MetaAsync(sym);
            name = meta.Name;
        }
        (string, long) auftrag;
        BoersenSparplan plan;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var jetzt = BoersenKurse.Jetzt();
            if (id is null)
            {
                if (s.Plans.Count >= MaxSparplaene) throw new BoersenFehler($"Höchstens {MaxSparplaene} Sparpläne");
                plan = new BoersenSparplan { Id = NeueId(), Symbol = sym!, Name = name!, Created = jetzt };
                s.Plans.Add(plan);
            }
            else plan = s.Plans.FirstOrDefault(p => p.Id == id) ?? throw new BoersenFehler("Sparplan nicht gefunden");
            if (intervall == "takt" && takt is null && plan.Takt <= 0) throw new BoersenFehler("Bitte angeben, wie oft gekauft werden soll");
            // Ein Takt zählt ab dem letzten Kauf. Wer nur die Rate ändert oder pausiert, darf ihn nicht neu anstoßen –
            // ein 90-Tage-Plan käme sonst nie dran.
            var taktBleibt = plan.Interval == "takt" && intervall == "takt" && (takt is null || Math.Abs(takt.Value - plan.Takt) < 1e-6) && plan.Next > jetzt;
            if (takt is double tk) plan.Takt = tk;
            (plan.Amount, plan.Interval, plan.Day, plan.Active) = (Math.Round(betrag, 2), intervall, tag, aktiv);
            if (!taktBleibt) plan.Next = NaechsterTermin(plan, jetzt);
            if (grenzen is not null)
            {
                plan.Grenzen = grenzen;
                plan.Stand = [];
                plan.Pruefen = 0;
                // Ohne Grenzen gibt es kein Warten: Bereits Angespartes kauft der nächste Durchlauf.
                if (grenzen.Count == 0 && plan.Angespart > 0) plan.Sofort = true;
            }
            if (geduld is double gd) plan.Geduld = gd;
            if (alleGrenzen is bool ag) plan.Alle = ag;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = plan.Id, next = plan.Next };
    }

    public async Task SparplanLoeschenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            if (s.Plans.RemoveAll(p => p.Id == id) == 0) throw new BoersenFehler("Sparplan nicht gefunden");
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    /// <summary>Sparplan sofort einmal ausführen (der Motor führt ihn im nächsten Durchlauf aus, ≤ 20 s).</summary>
    public async Task SparplanJetztAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        lock (e)
        {
            var p = s.Plans.FirstOrDefault(p => p.Id == id) ?? throw new BoersenFehler("Sparplan nicht gefunden");
            if (!p.Active) throw new BoersenFehler("Der Sparplan ist pausiert");
            p.Next = BoersenKurse.Jetzt();
            p.Sofort = p.Grenzen.Count > 0 || p.Interval == "takt";
        }
        await SparplaeneAusfuehrenAsync();
    }

    /// <summary>Fällige Sparpläne aller Nutzer: legt je Plan eine Market-Kauforder an (die der Motor dann ausführt).</summary>
    private async Task SparplaeneAusfuehrenAsync()
    {
        var jetzt = BoersenKurse.Jetzt();
        var faellig = new List<(string Nutzer, Eintrag E, string Plan, string Symbol, string Basis, bool Grenzen)>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                foreach (var p in s.Plans.Where(p => p.Active && PlanDran(p, jetzt)))
                    faellig.Add((nutzer, e, p.Id, p.Symbol, s.Settings.Currency, p.Grenzen.Count > 0));
            }
        foreach (var (nutzer, e, planId, sym, basis, mitGrenzen) in faellig)
        {
            Kurs q;
            try { q = await BoersenKurse.KursAsync(sym, basis); }
            catch (KursdienstPause) { throw; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Börsenspiel: Kurs für Sparplan {Symbol} nicht verfügbar.", sym);
                continue;   // beim nächsten Durchlauf erneut versuchen
            }
            if (q.Price is not double kurs || kurs <= 0) continue;
            List<Kerze>? tage = null;
            if (mitGrenzen)
            {
                try { tage = FertigeTage(await BoersenKurse.TageskerzenAsync(sym)); }
                catch (KursdienstPause) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Börsenspiel: Tageskurse für Sparplan {Symbol} nicht verfügbar.", sym);
                    continue;
                }
            }
            (string, long)? auftrag = null;
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var p = s.Plans.FirstOrDefault(x => x.Id == planId);
                if (p is null || !p.Active || !PlanDran(p, jetzt)) continue;
                // Takt bei geschlossener Börse: Es wird nicht für die Nacht vorgekauft, eine Rate folgt zur Öffnung.
                if (p.Interval == "takt" && p.Next <= jetzt && !p.Sofort && !q.Open && !s.Settings.AfterHours)
                {
                    p.Next = jetzt + 300;
                    p.LastNote = "Börse geschlossen – kauft nach der Öffnung";
                    auftrag = Vormerken(e);
                    goto Schreiben;
                }
                // Angespartes (nur mit Grenzen) wird zusammen mit der neuen Rate gekauft.
                var betrag = p.Angespart + (p.Next <= jetzt ? p.Amount : 0);
                if (p.Next <= jetzt)
                {
                    if (p.Angespart <= 0) p.AngespartSeit = jetzt;
                    // Beim Takt vom Termin aus weiterzählen, damit er sich nicht mit jedem Durchlauf verschiebt
                    var imTakt = p.Interval == "takt" ? NaechsterTermin(p, p.Next) : 0;
                    p.Next = imTakt > jetzt ? imTakt : NaechsterTermin(p, jetzt);
                }
                if (p.Grenzen.Count > 0 && !PlanDarfKaufen(s, p, q, tage, betrag, jetzt))
                {
                    auftrag = Vormerken(e);
                    goto Schreiben;
                }
                p.LastRun = jetzt;
                p.Pruefen = jetzt + SparPruefAbstand;
                var gebuehr = Gebuehr(s, betrag);
                var netto = betrag - gebuehr;
                var bruch = s.Settings.Fractional || q.Type == "CRYPTOCURRENCY";
                // kleiner Puffer (0,5 %) für die Kursbewegung bis zur Ausführung
                var stueck = netto / (kurs * 1.005 * q.Fx);
                stueck = bruch ? Math.Floor(stueck * 1e6) / 1e6 : Math.Floor(stueck);
                var verfuegbar = s.Cash - ReserviertesGeld(s);
                if (netto <= 0 || stueck <= 0)
                    p.LastNote = bruch ? "Sparrate deckt die Gebühr nicht" : "Sparrate reicht nicht für 1 Stück (Bruchstücke in den Einstellungen erlauben)";
                else if (betrag > verfuegbar + 0.005)
                    p.LastNote = $"Nicht genug Guthaben ({Fmt(betrag)} {s.Settings.Currency} benötigt)";
                else
                {
                    var o = NeueOrder(sym, p.Name, q.Currency, "buy", "market", stueck, reserviert: betrag);
                    o.Plan = p.Id;
                    s.Orders.Add(o);
                    if (q.Open || s.Settings.AfterHours)
                        OrderVerarbeiten(s, o, [new Kerze(BoersenKurse.Jetzt(), kurs, kurs, kurs, kurs, Pseudo: true)], q.Fx);
                    p.Runs++;
                    p.LastNote = o.Status == "filled"
                        ? $"{Fmt(stueck, 6).TrimEnd('0').TrimEnd(',')} Stück gekauft"
                        : o.Status == "open" ? "Kauforder angelegt – wird zur Börsenöffnung ausgeführt" : o.Reason;
                    if (o.Status is "filled" or "open") betrag = 0;
                }
                // Mit Grenzen geht keine Rate verloren: Was nicht gekauft werden konnte, wartet weiter.
                p.Angespart = p.Grenzen.Count > 0 ? betrag : 0;
                p.Sofort = false;           // auch nach einem Fehlschlag, sonst liefe er alle 20 Sekunden wieder
                Kuerzen(s);
                auftrag = Vormerken(e);
            }
            Schreiben:
            if (auftrag is { } a) await SchreibenAsync(nutzer, e, a);
        }
    }

    /// <summary>So oft (Sekunden) werden die Grenzen eines wartenden Plans geprüft.</summary>
    private const double SparPruefAbstand = 1800;

    private static bool PlanDran(BoersenSparplan p, double jetzt) =>
        p.Next <= jetzt || p.Angespart > 0 && (p.Sofort || p.Pruefen <= jetzt);

    /// <summary>
    /// Passt der Kurs zu den Grenzen, ist die Wartezeit um oder will der Nutzer es sofort? Sonst wird der
    /// Betrag zum Ansparen vermerkt. Aufruf unter lock(e).
    /// </summary>
    private static bool PlanDarfKaufen(BoersenStand s, BoersenSparplan p, Kurs q, List<Kerze>? tage, double betrag, double jetzt)
    {
        var (passt, zeilen) = GrenzenStand(tage ?? [], p.Grenzen, p.Alle, q.Fx);
        p.Stand = zeilen;
        p.Pruefen = jetzt + SparPruefAbstand;
        var zeitUm = p.Geduld > 0 && jetzt - p.AngespartSeit >= p.Geduld * 30.44 * 86400;
        var offen = q.Open || s.Settings.AfterHours;
        if (p.Sofort || (passt || zeitUm) && offen) return true;
        p.Angespart = betrag;
        p.LastRun = jetzt;
        p.LastNote = passt || zeitUm
            ? $"{Fmt(betrag)} {s.Settings.Currency} angespart – Kauf, sobald die Börse öffnet"
            : zeilen.Any(z => z.Schwelle is null)
                ? $"{Fmt(betrag)} {s.Settings.Currency} angespart – für eine Grenze reicht die Kursgeschichte nicht"
                : $"{Fmt(betrag)} {s.Settings.Currency} angespart – wartet auf passende Kurse";
        return false;
    }

    // ───────────────────────────── Dividenden ─────────────────────────────

    private double _dividendenZuletzt;

    /// <summary>Einmal pro Stunde: echte Dividenden der gehaltenen Aktien am Ex-Tag gutschreiben (Stückzahl am Ex-Tag).</summary>
    private async Task DividendenPruefenAsync()
    {
        var jetzt = BoersenKurse.Jetzt();
        if (jetzt - _dividendenZuletzt < 3600) return;
        _dividendenZuletzt = jetzt;
        var grenze = jetzt - 14 * 86400;
        var symbole = new Dictionary<string, HashSet<string>>();   // Symbol → Spielwährungen
        foreach (var e in _cache.Values)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                foreach (var sym in s.Positions.Keys.Concat(s.Transactions.Where(t => t.Ts >= grenze).Select(t => t.Symbol)))
                    (symbole.TryGetValue(sym, out var w) ? w : symbole[sym] = []).Add(s.Settings.Currency);
            }
        var daten = new Dictionary<string, (List<(double Ex, double Betrag)> Liste, Dictionary<string, Kurs> Kurse)>();
        foreach (var (sym, waehrungen) in symbole)
        {
            if (sym.EndsWith("-EUR") || sym.EndsWith("-USD")) continue;   // Krypto zahlt keine Dividende
            try
            {
                var liste = await BoersenKurse.DividendenAsync(sym);
                if (liste.Count == 0) continue;
                var kurse = new Dictionary<string, Kurs>();
                foreach (var w in waehrungen) kurse[w] = await BoersenKurse.KursAsync(sym, w);
                daten[sym] = (liste, kurse);
            }
            catch (KursdienstPause) { _dividendenZuletzt = 0; throw; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Börsenspiel: Dividenden für {Symbol} nicht verfügbar.", sym);
            }
        }
        if (daten.Count == 0) return;
        foreach (var (nutzer, e) in _cache)
        {
            (string, long)? auftrag = null;
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var geaendert = false;
                foreach (var (sym, (liste, kurse)) in daten)
                {
                    if (!kurse.TryGetValue(s.Settings.Currency, out var q)) continue;
                    var geprueft = s.DivChecked.GetValueOrDefault(sym, s.Created);
                    foreach (var (ex, betrag) in liste.Where(x => x.Ex > geprueft && x.Ex <= jetzt))
                    {
                        // Stückzahl am Ex-Tag: alles, was vor dem Ex-Tag gekauft und danach nicht verkauft wurde
                        var stueck = s.Positions.TryGetValue(sym, out var pos) ? pos.Qty : 0;
                        foreach (var t in s.Transactions.Where(t => t.Symbol == sym && t.Ts >= ex))
                            stueck += t.Side == "buy" ? -t.Qty : t.Qty;
                        if (stueck > 1e-9)
                        {
                            var gutschrift = Math.Round(stueck * betrag * q.Fx, 2);
                            s.Cash += gutschrift;
                            s.Dividends.Add(new BoersenDividende
                            {
                                Ts = ex, Symbol = sym, Name = pos?.Name ?? q.Name ?? sym, Qty = stueck, PerShare = betrag,
                                Currency = q.Currency, Fx = q.Fx, Amount = gutschrift,
                            });
                        }
                        geprueft = ex;
                        geaendert = true;
                    }
                    if (geaendert) s.DivChecked[sym] = geprueft;
                }
                if (geaendert) auftrag = Vormerken(e);
            }
            if (auftrag is { } a) await SchreibenAsync(nutzer, e, a);
        }
    }

    // ───────────────────────────── Rangliste & Gruppen (Daten für BoersenGemeinschaft) ─────────────────────────────

    /// <summary>Kopie der für Ranglisten nötigen Daten eines Spielers.</summary>
    public sealed record SpielerDaten(string Nutzer, string Name, bool Rangliste, double Erstellt, double Wert,
        List<double[]> Verlauf, List<BoersenEinzahlung> Einzahlungen)
    {
        /// <summary>Depotwert zum Zeitpunkt t (letzter Verlaufspunkt davor).</summary>
        public double WertBei(double t)
        {
            if (t >= BoersenKurse.Jetzt()) return Wert;
            double w = Verlauf.Count > 0 ? Verlauf[0][1] : Wert;
            foreach (var p in Verlauf) { if (p[0] > t) break; w = p[1]; }
            return w;
        }
        public double EinsatzBei(double t) => Einzahlungen.Where(d => d.Ts <= t).Sum(d => d.Amount);

        /// <summary>Gewinn und Rendite (in %) zwischen <paramref name="von"/> und <paramref name="bis"/>, bereinigt um Ein-/Auszahlungen.</summary>
        public (double Gewinn, double Prozent) Ergebnis(double von, double bis)
        {
            von = Math.Max(von, Erstellt);
            var start = WertBei(von);
            var gewinn = (WertBei(bis) - EinsatzBei(bis)) - (start - EinsatzBei(von));
            // Bei Spielbeginn ist der Startwert das Startkapital
            return (gewinn, start > 0 ? gewinn / start * 100 : 0);
        }
    }

    internal async Task<List<SpielerDaten>> AlleSpielerAsync()
    {
        await AlleLadenAsync();
        var liste = new List<SpielerDaten>();
        foreach (var (nutzer, e) in _cache)
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht) continue;
                var wert = s.Positions.Count == 0 && KiTeamWert(s) == 0 || s.History.Count == 0 ? s.Cash : s.History[^1][1];
                liste.Add(new SpielerDaten(nutzer, AnzeigeName(nutzer, s), s.Settings.Ranking, s.Created, wert,
                    [.. s.History], [.. s.Deposits]));
            }
        return liste;
    }

    /// <summary>Steigt bei jeder Änderung, die Ranglisten betrifft (Einstellungen, neues Spiel, Konto gelöscht).</summary>
    internal long RanglistenStand;

    internal async Task<bool> HatSpielAsync(string nutzer) => (await EintragAsync(nutzer)).Stand is not null;

    /// <summary>Gesamter Spielstand mit aktuellen Kursen für die Oberfläche.</summary>
    public async Task<object> ZustandAsync(string nutzer)
    {
        var e = await EintragAsync(nutzer);
        BoersenStand s;
        lock (e)
        {
            if (e.Stand is null) return new { initialized = false };
            // Tiefe Kopie, damit die Berechnung ohne Sperre laufen kann
            s = JsonSerializer.Deserialize<BoersenStand>(JsonSerializer.Serialize(e.Stand, Json), Json)!;
        }
        // Die eingefrorenen Tabellen braucht nur der Server; die Oberfläche holt diesen Stand ständig.
        foreach (var f in s.Fonds)
        {
            if (f.Gemeinsam is { } g) (g.Q, g.Besuche) = ([], []);
            foreach (var p in f.Papiere) p.Grenzen = [];
        }
        var basis = s.Settings.Currency;
        var heuteGrenze = BoersenKurse.Jetzt() - 36 * 3600;
        var symbole = s.Positions.Keys.Concat(s.Watchlist).Concat(s.Orders.Where(o => o.Status == "open").Select(o => o.Symbol))
            .Concat(s.Transactions.Where(t => t.Ts >= heuteGrenze).Select(t => t.Symbol))
            // Der Reiter „KI-Agent“ zeigt zu jedem Agenten den aktuellen Kurs – auch solange er
            // noch nichts gekauft hat und das Wertpapier sonst nirgends vorkommt.
            .Concat(s.Agents.Select(a => a.Symbol));
        var kurse = await BoersenKurse.KurseAsync(symbole, basis);
        var posWert = KiTeamWert(s);
        var positionen = new List<(BoersenPosition P, Kurs Q, double Wert)>();
        foreach (var (sym, p) in s.Positions)
        {
            var q = kurse.GetValueOrDefault(sym) ?? new Kurs { Symbol = sym, Error = "Kurs nicht verfügbar" };
            var wert = q.PriceBase is double pb ? p.Qty * pb : p.Cost;
            posWert += wert;
            positionen.Add((p, q, wert));
        }
        var tagAenderung = TagesAenderung(s, kurse);
        var gesamt = s.Cash + posWert;
        var einsatz = s.Deposits.Sum(d => d.Amount);
        var verlauf = s.History;
        if (verlauf.Count > 1500)
        {
            var schritt = verlauf.Count / 1500.0;
            verlauf = Enumerable.Range(0, 1500).Select(i => verlauf[(int)(i * schritt)]).Append(verlauf[^1]).ToList();
        }
        var jetzt = BoersenKurse.Jetzt();
        verlauf = [.. verlauf, [jetzt, Math.Round(gesamt, 2)]];
        var reserviert = ReserviertesGeld(s);
        return new
        {
            initialized = true, settings = s.Settings, created = s.Created,
            cash = s.Cash, reserved = reserviert, available = s.Cash - reserviert,
            kiTeam = KiTeamWert(s), kiTeamGewinn = s.KiDepots.Sum(x => x.Gewinn), positionsValue = posWert, total = gesamt, deposits = s.Deposits, netDeposits = einsatz,
            pnl = gesamt - einsatz, pnlPct = einsatz != 0 ? (gesamt - einsatz) / einsatz * 100 : 0,
            realized = s.Transactions.Sum(t => t.Realized ?? 0), unrealized = positionen.Sum(x => x.Wert - x.P.Cost),
            fees = s.Transactions.Sum(t => t.Fee), dayChange = tagAenderung,
            positions = positionen.OrderByDescending(x => x.Wert).Select(x => new
            {
                // Hat ein Fonds zuerst gekauft, heißt die Position sonst „Fonds 25: Zcash“, auch wenn später andere dazukaufen.
                symbol = x.P.Symbol, name = System.Text.RegularExpressions.Regex.Replace(x.P.Name, @"^Fonds \d+: ", ""), currency = x.P.Currency, qty = x.P.Qty, cost = x.P.Cost, opened = x.P.Opened,
                avg = x.P.Cost / x.P.Qty, value = x.Wert, pnl = x.Wert - x.P.Cost,
                pnlPct = x.P.Cost != 0 ? (x.Wert - x.P.Cost) / x.P.Cost * 100 : 0, quote = x.Q,
                weight = gesamt != 0 ? x.Wert / gesamt * 100 : 0,
            }),
            orders = s.Orders.OrderByDescending(o => o.Created).Take(400),
            transactions = s.Transactions.OrderByDescending(t => t.Ts),
            watchlist = s.Watchlist.Select(w => kurse.GetValueOrDefault(w) ?? new Kurs { Symbol = w, Error = "?" }),
            quotes = kurse, history = verlauf, now = jetzt, rateLimit = BoersenKurse.PauseSekunden(),
            plans = s.Plans, agents = s.Agents, vorlagen = s.Vorlagen, fonds = s.Fonds, koennen = Koennen, dividends = s.Dividends.OrderByDescending(x => x.Ts), dividendsTotal = s.Dividends.Sum(x => x.Amount),
            playerName = AnzeigeName(nutzer, s),
        };
    }

    /// <summary>
    /// „Heute“: Wertänderung seit Beginn der Handelssitzung. Stücke, die schon vorher im Depot lagen, zählen ab dem
    /// Vortagesschluss; heute gekaufte Stücke erst ab ihrem Kaufpreis; heute verkaufte Stücke bis zum Verkaufspreis.
    /// Gebühren zählen nicht mit (die stehen unter „Realisiert“).
    /// </summary>
    internal static double TagesAenderung(BoersenStand s, IReadOnlyDictionary<string, Kurs> kurse)
    {
        var jetzt = BoersenKurse.Jetzt();
        double summe = 0;
        var heuteGehandelt = s.Transactions.Where(t => t.Ts >= jetzt - 36 * 3600).Select(t => t.Symbol);
        foreach (var sym in s.Positions.Keys.Concat(heuteGehandelt).Distinct())
        {
            if (kurse.GetValueOrDefault(sym) is not { PriceBase: double preis, PrevClose: double vortag } q) continue;
            // Sitzungsbeginn; vor Börsenöffnung (Beginn liegt in der Zukunft) gilt Mitternacht deutscher Zeit
            var beginn = q.Start is double st && st <= jetzt ? st : MitternachtBerlin(jetzt);
            var heute = s.Transactions.Where(t => t.Symbol == sym && t.Ts >= beginn).ToList();
            double gekauft = 0, verkauft = 0, kaufBetrag = 0, verkaufBetrag = 0;
            foreach (var t in heute)
                if (t.Side == "buy") { gekauft += t.Qty; kaufBetrag += t.Gross; }
                else { verkauft += t.Qty; verkaufBetrag += t.Gross; }
            var jetztStueck = s.Positions.TryGetValue(sym, out var p) ? p.Qty : 0;
            var startStueck = Math.Max(0, jetztStueck - gekauft + verkauft);
            summe += jetztStueck * preis + verkaufBetrag - startStueck * vortag * q.Fx - kaufBetrag;
        }
        return summe;
    }

    private static double MitternachtBerlin(double jetzt)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var lokal = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds((long)jetzt), zone);
        var mitternacht = new DateTimeOffset(lokal.Date, zone.GetUtcOffset(lokal.Date));
        return mitternacht.ToUnixTimeSeconds();
    }
}

public sealed class BoersenMotor(BoersenSpiel spiel, ILogger<BoersenMotor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var takt = new PeriodicTimer(TimeSpan.FromSeconds(20));
        do
        {
            try { await spiel.MotorDurchlaufAsync(); }
            catch (KursdienstPause) { }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Börsenspiel: Order-Prüfung fehlgeschlagen.");
            }
        } while (await takt.WaitForNextTickAsync(stoppingToken));
    }

}
