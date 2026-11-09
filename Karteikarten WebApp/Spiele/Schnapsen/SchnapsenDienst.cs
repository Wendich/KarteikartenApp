using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace Karteikarten_WebApp.Spiele.Schnapsen;

public sealed class SchnapsenRaum
{
    public required string Code { get; init; }
    public string Name => $"Schnapsen-Tisch-{Code}";
    public required string Besitzer { get; init; }
    public readonly object Sync = new();
    public SchnapsenSpiel Spiel { get; } = new();
    public string? HostId { get; set; }
    public DateTime LetzteAktivitaet { get; set; } = DateTime.UtcNow;
}

public sealed record KarteDto(string Id, string Farbe, string Rang, int Augen, string Text);

public sealed record SchnapsenSpielerInfo(string Id, string Name, bool Bot, string? Stufe, int Spielpunkte, int Stiche, int Handkarten, bool AmZug, bool Getrennt, bool Host, bool Geber);

public sealed record HeiratInfo(string Farbe, int Punkte);

public sealed record StichKarte(KarteDto Karte, string SpielerId);

public sealed record SchnapsenZustand(
    string Phase,
    string Code,
    string RaumName,
    bool IstHost,
    string MeineId,
    List<SchnapsenSpielerInfo> Spieler,
    List<KarteDto> Hand,
    List<bool> Spielbar,
    string? Atout,
    KarteDto? OffeneAtout,
    int TalonVersteckt,
    bool Zugedreht,
    string? ZugedrehtVonId,
    List<StichKarte> Stich,
    int MeineAugen,
    int MeineVorgemerkt,
    bool KannTauschen,
    bool KannZudrehen,
    bool Kann66,
    List<HeiratInfo> Heiraten,
    string? HeiratFarbe,
    int? ZugRestMs,
    string? ErgebnisText,
    int? ErgebnisPunkte,
    string? GewinnerId,
    string? PartieSiegerId,
    int? GegnerAugen,
    List<string> Log,
    int ZielPunkte);

/// <summary>
/// Verwaltet Räume (zwei Plätze, Bots in drei Stufen), Sitzungen und den zeitlichen Ablauf (Bots, Zeitlimit, Aufräumen).
/// Jeder Raum hat eine eigene Sperre; versendet wird immer außerhalb der Sperre.
/// </summary>
public sealed class SchnapsenDienst
{
    public const int MaxRaeume = 100;
    public const int MaxRaeumeProBesitzer = 3;
    private static readonly TimeSpan GetrenntLobby = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GetrenntSpiel = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OhneMenschen = TimeSpan.FromMinutes(5);
    private static readonly string[] BotNamen = { "Anni", "Franz", "Resi", "Sepp", "Liesl", "Hans", "Gerti", "Fritz" };

    private readonly IHubContext<SchnapsenHub> _hub;
    private readonly ILogger<SchnapsenDienst> _log;
    private readonly ConcurrentDictionary<string, SchnapsenRaum> _raeume = new();
    private readonly ConcurrentDictionary<string, (SchnapsenRaum Raum, SchnapsenSpieler Spieler)> _verbindungen = new();
    private readonly ConcurrentDictionary<string, (SchnapsenRaum Raum, SchnapsenSpieler Spieler)> _tokens = new();

    public SchnapsenDienst(IHubContext<SchnapsenHub> hub, ILogger<SchnapsenDienst> log)
    {
        _hub = hub;
        _log = log;
    }

    public static string? NameBereinigen(string? name)
    {
        if (name is null)
            return null;
        var sauber = string.Join(' ', new string(name.Where(c => !char.IsControl(c)).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return sauber.Length is >= 1 and <= 20 ? sauber : null;
    }

    private static SchnapsenStufe StufeAus(string? stufe) => stufe?.ToLowerInvariant() switch
    {
        "leicht" => SchnapsenStufe.Leicht,
        "schwer" => SchnapsenStufe.Schwer,
        _ => SchnapsenStufe.Mittel,
    };

    private static SchnapsenSpieler NeuerBot(SchnapsenSpiel spiel, SchnapsenStufe stufe)
    {
        var frei = BotNamen.Where(n => spiel.Spieler.All(s => s.Name != "Bot " + n)).ToList();
        var name = "Bot " + (frei.Count > 0 ? frei[Random.Shared.Next(frei.Count)] : Random.Shared.Next(100, 1000).ToString());
        return new SchnapsenSpieler { Id = Guid.NewGuid().ToString("N"), Name = name, IstBot = true, Stufe = stufe };
    }

    // ---------- Einstieg ----------

    public async Task RaumErstellenAsync(string verbindung, string besitzer, string? name, string? botStufe, bool sofortStarten)
    {
        var sauber = NameBereinigen(name);
        if (sauber is null)
        {
            await FehlerAsync(verbindung, "Bitte gib einen Namen mit 1 bis 20 Zeichen ein.");
            return;
        }
        if (_verbindungen.ContainsKey(verbindung))
        {
            await FehlerAsync(verbindung, "Du bist schon in einem Raum. Verlasse ihn zuerst.");
            return;
        }
        if (_raeume.Count >= MaxRaeume)
        {
            await FehlerAsync(verbindung, "Es sind gerade zu viele Räume offen. Bitte versuche es später noch einmal.");
            return;
        }
        if (_raeume.Values.Count(r => r.Besitzer == besitzer) >= MaxRaeumeProBesitzer)
        {
            await FehlerAsync(verbindung, $"Du kannst höchstens {MaxRaeumeProBesitzer} Räume gleichzeitig angelegt haben.");
            return;
        }

        SchnapsenRaum raum;
        do
        {
            raum = new SchnapsenRaum { Code = Random.Shared.Next(100000, 1000000).ToString(), Besitzer = besitzer };
        } while (!_raeume.TryAdd(raum.Code, raum));

        var spieler = new SchnapsenSpieler { Id = Guid.NewGuid().ToString("N"), Name = sauber, Verbindung = verbindung };
        lock (raum.Sync)
        {
            raum.Spiel.Spieler.Add(spieler);
            raum.HostId = spieler.Id;
            if (botStufe is not null)
            {
                raum.Spiel.Spieler.Add(NeuerBot(raum.Spiel, StufeAus(botStufe)));
                if (sofortStarten)
                    raum.Spiel.Starten(DateTime.UtcNow);
            }
        }
        _verbindungen[verbindung] = (raum, spieler);
        _tokens[spieler.Token] = (raum, spieler);
        await _hub.Clients.Client(verbindung).SendAsync("Sitzung", spieler.Token);
        await PushAsync(raum);
    }

    public async Task BeitretenAsync(string verbindung, string? code, string? name)
    {
        var sauber = NameBereinigen(name);
        if (sauber is null)
        {
            await FehlerAsync(verbindung, "Bitte gib einen Namen mit 1 bis 20 Zeichen ein.");
            return;
        }
        if (_verbindungen.ContainsKey(verbindung))
        {
            await FehlerAsync(verbindung, "Du bist schon in einem Raum. Verlasse ihn zuerst.");
            return;
        }
        if (code is null || !_raeume.TryGetValue(code.Trim(), out var raum))
        {
            await FehlerAsync(verbindung, "Diesen Raum gibt es nicht.");
            return;
        }

        string? fehler = null;
        SchnapsenSpieler? spieler = null;
        lock (raum.Sync)
        {
            var spiel = raum.Spiel;
            if (spiel.Phase != SchnapsenPhase.Lobby)
                fehler = "Das Spiel hat schon begonnen.";
            else if (spiel.Spieler.Count >= 2)
                fehler = "Der Raum ist voll.";
            else if (spiel.Spieler.Any(s => string.Equals(s.Name, sauber, StringComparison.CurrentCultureIgnoreCase)))
                fehler = "Dieser Name ist in dem Raum schon vergeben.";
            else
            {
                spieler = new SchnapsenSpieler { Id = Guid.NewGuid().ToString("N"), Name = sauber, Verbindung = verbindung };
                spiel.Spieler.Add(spieler);
                raum.LetzteAktivitaet = DateTime.UtcNow;
            }
        }
        if (fehler is not null || spieler is null)
        {
            await FehlerAsync(verbindung, fehler ?? "Beitreten nicht möglich.");
            return;
        }
        _verbindungen[verbindung] = (raum, spieler);
        _tokens[spieler.Token] = (raum, spieler);
        await _hub.Clients.Client(verbindung).SendAsync("Sitzung", spieler.Token);
        await PushAsync(raum);
    }

    public async Task WiederverbindenAsync(string verbindung, string? token)
    {
        if (token is null || !_tokens.TryGetValue(token, out var z))
        {
            await _hub.Clients.Client(verbindung).SendAsync("SitzungUngueltig");
            return;
        }

        bool vorhanden;
        lock (z.Raum.Sync)
        {
            vorhanden = z.Raum.Spiel.Spieler.Contains(z.Spieler);
            if (vorhanden)
            {
                if (z.Spieler.Verbindung is { } alt && alt != verbindung)
                    _verbindungen.TryRemove(alt, out _);
                z.Spieler.Verbindung = verbindung;
                z.Spieler.GetrenntSeit = null;
                z.Raum.LetzteAktivitaet = DateTime.UtcNow;
            }
        }
        if (!vorhanden)
        {
            _tokens.TryRemove(token, out _);
            await _hub.Clients.Client(verbindung).SendAsync("SitzungUngueltig");
            return;
        }
        _verbindungen[verbindung] = z;
        await _hub.Clients.Client(verbindung).SendAsync("Sitzung", token);
        await PushAsync(z.Raum);
    }

    public async Task GetrenntAsync(string verbindung)
    {
        if (!_verbindungen.TryRemove(verbindung, out var z))
            return;
        var geaendert = false;
        lock (z.Raum.Sync)
        {
            if (z.Spieler.Verbindung == verbindung)
            {
                z.Spieler.Verbindung = null;
                z.Spieler.GetrenntSeit = DateTime.UtcNow;
                geaendert = true;
            }
        }
        if (geaendert)
            await PushAsync(z.Raum);
    }

    // ---------- Aktionen im Raum ----------

    private async Task AktionAsync(string verbindung, Func<SchnapsenRaum, SchnapsenSpieler, DateTime, List<string>, string?> aktion)
    {
        if (!_verbindungen.TryGetValue(verbindung, out var z))
        {
            await FehlerAsync(verbindung, "Du bist keinem Raum zugeordnet.");
            return;
        }

        string? fehler;
        var benachrichtigen = new List<string>();
        lock (z.Raum.Sync)
        {
            if (!z.Raum.Spiel.Spieler.Contains(z.Spieler))
                fehler = "Du bist nicht mehr in diesem Raum.";
            else
            {
                var jetzt = DateTime.UtcNow;
                z.Raum.LetzteAktivitaet = jetzt;
                fehler = aktion(z.Raum, z.Spieler, jetzt, benachrichtigen);
            }
        }
        if (fehler is not null)
            await FehlerAsync(verbindung, fehler);
        foreach (var v in benachrichtigen)
            await SendeSicherAsync(v, "Entfernt");
        if (_raeume.ContainsKey(z.Raum.Code))
            await PushAsync(z.Raum);
    }

    public Task BotHinzufuegenAsync(string verbindung, string? stufe) => AktionAsync(verbindung, (raum, spieler, _, _) =>
    {
        if (raum.HostId != spieler.Id) return "Nur der Gastgeber kann einen Bot hinzufügen.";
        if (raum.Spiel.Phase != SchnapsenPhase.Lobby) return "Ein Bot kann nur vor dem Start hinzugefügt werden.";
        if (raum.Spiel.Spieler.Count >= 2) return "Der Raum ist voll.";
        raum.Spiel.Spieler.Add(NeuerBot(raum.Spiel, StufeAus(stufe)));
        return null;
    });

    public Task BotEntfernenAsync(string verbindung) => AktionAsync(verbindung, (raum, spieler, _, _) =>
    {
        if (raum.HostId != spieler.Id) return "Nur der Gastgeber kann den Bot entfernen.";
        if (raum.Spiel.Phase != SchnapsenPhase.Lobby) return "Der Bot kann nur vor dem Start entfernt werden.";
        var bot = raum.Spiel.Spieler.FirstOrDefault(s => s.IstBot);
        if (bot is null) return "Hier gibt es keinen Bot.";
        raum.Spiel.Spieler.Remove(bot);
        return null;
    });

    public Task StartenAsync(string verbindung) => AktionAsync(verbindung, (raum, spieler, jetzt, _) =>
    {
        if (raum.HostId != spieler.Id) return "Nur der Gastgeber kann das Spiel starten.";
        if (raum.Spiel.Phase != SchnapsenPhase.Lobby) return "Das Spiel läuft bereits.";
        return raum.Spiel.Starten(jetzt);
    });

    /// <summary>Nächste Hand oder neue Partie (nach dem Ende einer Hand bzw. der Partie).</summary>
    public Task WeiterAsync(string verbindung) => AktionAsync(verbindung, (raum, _, jetzt, _) =>
        raum.Spiel.Phase is SchnapsenPhase.HandEnde or SchnapsenPhase.PartieEnde
            ? raum.Spiel.Starten(jetzt)
            : "Gerade gibt es nichts weiterzuspielen.");

    public Task SpielenAsync(string verbindung, int index) =>
        AktionAsync(verbindung, (raum, spieler, jetzt, _) => raum.Spiel.Spielen(spieler, index, jetzt));

    public Task TauschenAsync(string verbindung) =>
        AktionAsync(verbindung, (raum, spieler, jetzt, _) => raum.Spiel.Tauschen(spieler, jetzt));

    public Task ZudrehenAsync(string verbindung) =>
        AktionAsync(verbindung, (raum, spieler, jetzt, _) => raum.Spiel.Zudrehen(spieler, jetzt));

    public Task Sagen66Async(string verbindung) =>
        AktionAsync(verbindung, (raum, spieler, jetzt, _) => raum.Spiel.Sagen66(spieler, jetzt));

    public Task HeiratAsync(string verbindung, string? farbe) => AktionAsync(verbindung, (raum, spieler, jetzt, _) =>
        Enum.TryParse<Farbe>(farbe, true, out var f) && Enum.IsDefined(f)
            ? raum.Spiel.HeiratAnsagen(spieler, f, jetzt)
            : "Unbekannte Farbe.");

    public Task VerlassenAsync(string verbindung) => AktionAsync(verbindung, (raum, spieler, jetzt, benachrichtigen) =>
    {
        SpielerEntfernen(raum, spieler, benachrichtigen);
        return null;
    });

    // ---------- Aufräumen und zeitlicher Ablauf ----------

    /// <summary>Muss unter der Raumsperre aufgerufen werden.</summary>
    private void SpielerEntfernen(SchnapsenRaum raum, SchnapsenSpieler spieler, List<string> benachrichtigen)
    {
        raum.Spiel.Entfernen(spieler);
        if (spieler.Verbindung is { } v)
        {
            _verbindungen.TryRemove(v, out _);
            benachrichtigen.Add(v);
            spieler.Verbindung = null;
        }
        _tokens.TryRemove(spieler.Token, out _);
        if (raum.HostId == spieler.Id)
            raum.HostId = raum.Spiel.Spieler.FirstOrDefault(s => !s.IstBot)?.Id;
        if (raum.HostId is null)
            RaumLoeschen(raum);
    }

    private void RaumLoeschen(SchnapsenRaum raum)
    {
        _raeume.TryRemove(raum.Code, out _);
        foreach (var s in raum.Spiel.Spieler)
        {
            _tokens.TryRemove(s.Token, out _);
            if (s.Verbindung is { } v)
                _verbindungen.TryRemove(v, out _);
        }
    }

    public async Task TickAsync()
    {
        var jetzt = DateTime.UtcNow;
        foreach (var raum in _raeume.Values)
        {
            var benachrichtigen = new List<string>();
            bool geaendert;
            lock (raum.Sync)
            {
                geaendert = TickRaum(raum, jetzt, benachrichtigen);
            }
            foreach (var v in benachrichtigen)
                await SendeSicherAsync(v, "Entfernt");
            if (geaendert && _raeume.ContainsKey(raum.Code))
                await PushAsync(raum);
        }
    }

    private bool TickRaum(SchnapsenRaum raum, DateTime jetzt, List<string> benachrichtigen)
    {
        var spiel = raum.Spiel;
        var geaendert = false;

        var grenze = spiel.Phase == SchnapsenPhase.Lobby ? GetrenntLobby : GetrenntSpiel;
        foreach (var s in spiel.Spieler.Where(x => !x.IstBot && x.GetrenntSeit is { } seit && jetzt - seit >= grenze).ToList())
        {
            SpielerEntfernen(raum, s, benachrichtigen);
            geaendert = true;
        }
        if (!_raeume.ContainsKey(raum.Code))
            return false;

        if (!spiel.Spieler.Any(s => !s.IstBot && s.Verbindung is not null) && jetzt - raum.LetzteAktivitaet >= OhneMenschen)
        {
            RaumLoeschen(raum);
            return false;
        }

        var am = spiel.Aktueller;
        if (am is null)
            return geaendert;

        if (am.IstBot)
        {
            if (am.BotAktionAm is { } faellig && jetzt >= faellig)
            {
                am.BotAktionAm = null;
                spiel.BotSchritt(am, am.Stufe, jetzt);
                geaendert = true;
            }
        }
        else if (jetzt >= spiel.ZugEndeAm)
        {
            am.Zeitueberschreitungen++;
            if (am.Zeitueberschreitungen >= 3)
                SpielerEntfernen(raum, am, benachrichtigen);
            else
                spiel.AutomatischSpielen(am, jetzt);
            geaendert = true;
        }
        return geaendert;
    }

    // ---------- Senden ----------

    private async Task FehlerAsync(string verbindung, string text) => await SendeSicherAsync(verbindung, "Fehler", text);

    private async Task SendeSicherAsync(string verbindung, string methode, object? arg = null)
    {
        try
        {
            if (arg is null)
                await _hub.Clients.Client(verbindung).SendAsync(methode);
            else
                await _hub.Clients.Client(verbindung).SendAsync(methode, arg);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Nachricht {Methode} konnte nicht gesendet werden.", methode);
        }
    }

    private async Task PushAsync(SchnapsenRaum raum)
    {
        List<(string Verbindung, SchnapsenZustand Zustand)> sendungen;
        lock (raum.Sync)
        {
            var jetzt = DateTime.UtcNow;
            sendungen = raum.Spiel.Spieler
                .Where(s => !s.IstBot && s.Verbindung is not null)
                .Select(s => (s.Verbindung!, ZustandFuer(raum, s, jetzt)))
                .ToList();
        }
        foreach (var (verbindung, zustand) in sendungen)
            await SendeSicherAsync(verbindung, "Zustand", zustand);
    }

    private static KarteDto Dto(Karte k) => new(k.Id, Karte.FarbKey(k.Farbe), Karte.RangKey(k.Rang), k.Augen, k.Text);

    private static SchnapsenZustand ZustandFuer(SchnapsenRaum raum, SchnapsenSpieler ich, DateTime jetzt)
    {
        var spiel = raum.Spiel;
        var imSpiel = spiel.Phase != SchnapsenPhase.Lobby;
        var amZug = spiel.Aktueller == ich;
        var legal = spiel.LegaleIndizes(ich);
        var gegner = spiel.Spieler.FirstOrDefault(s => s != ich);
        var ende = spiel.Phase is SchnapsenPhase.HandEnde or SchnapsenPhase.PartieEnde;

        var stich = new List<StichKarte>();
        if (spiel.Erste is { } erste)
            stich.Add(new StichKarte(Dto(erste), spiel.Spieler[spiel.Ausspieler].Id));
        if (spiel.Zweite is { } zweite)
            stich.Add(new StichKarte(Dto(zweite), spiel.Spieler[1 - spiel.Ausspieler].Id));

        return new SchnapsenZustand(
            spiel.Phase.ToString().ToLowerInvariant(),
            raum.Code,
            raum.Name,
            raum.HostId == ich.Id,
            ich.Id,
            spiel.Spieler.Select(s => new SchnapsenSpielerInfo(
                s.Id, s.Name, s.IstBot, s.IstBot ? s.Stufe.ToString().ToLowerInvariant() : null,
                s.Spielpunkte, s.Stiche, s.Hand.Count, spiel.Aktueller == s, !s.IstBot && s.Verbindung is null,
                s.Id == raum.HostId, imSpiel && spiel.Geber >= 0 && spiel.Geber < spiel.Spieler.Count && spiel.Spieler[spiel.Geber] == s)).ToList(),
            ich.Hand.Select(Dto).ToList(),
            Enumerable.Range(0, ich.Hand.Count).Select(legal.Contains).ToList(),
            imSpiel ? Karte.FarbKey(spiel.Atout) : null,
            imSpiel && spiel.OffeneAtout is { } offen ? Dto(offen) : null,
            imSpiel ? spiel.TalonVersteckt : 0,
            imSpiel && spiel.Zugedreht,
            spiel.ZugedrehtVon is { } zv ? spiel.Spieler[zv].Id : null,
            stich,
            ich.Augen,
            ich.HeiratVorgemerkt,
            spiel.KannTauschen(ich),
            spiel.KannZudrehen(ich),
            spiel.Kann66(ich),
            spiel.HeiratMoeglich(ich).Select(f => new HeiratInfo(Karte.FarbKey(f), spiel.HeiratPunkte(f))).ToList(),
            spiel.HeiratFarbe is { } hf && amZug ? Karte.FarbKey(hf) : null,
            amZug ? Math.Max(0, (int)(spiel.ZugEndeAm - jetzt).TotalMilliseconds) : null,
            ende ? spiel.Ergebnis?.Text : null,
            ende ? spiel.Ergebnis?.Punkte : null,
            ende && spiel.Ergebnis is { } er ? spiel.Spieler[er.Gewinner].Id : null,
            spiel.PartieSieger?.Id,
            ende && gegner is not null ? gegner.Augen : null,
            spiel.Log.ToList(),
            SchnapsenSpiel.ZielPunkte);
    }
}

/// <summary>Hintergrunddienst: lässt Bots ziehen, prüft Zeitlimits und räumt leere Räume auf.</summary>
public sealed class SchnapsenTicker : BackgroundService
{
    private readonly SchnapsenDienst _dienst;
    private readonly ILogger<SchnapsenTicker> _log;

    public SchnapsenTicker(SchnapsenDienst dienst, ILogger<SchnapsenTicker> log)
    {
        _dienst = dienst;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppToken))
            {
                try
                {
                    await _dienst.TickAsync();
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Fehler im Takt des Schnapsens.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}

/// <summary>SignalR-Schnittstelle des Schnapsens; die gesamte Logik liegt im <see cref="SchnapsenDienst"/>.</summary>
public sealed class SchnapsenHub : Hub
{
    private readonly SchnapsenDienst _dienst;

    public SchnapsenHub(SchnapsenDienst dienst) => _dienst = dienst;

    /// <summary>Wer Räume angelegt hat: Benutzername, sonst IP-Adresse (für die Begrenzung pro Besitzer).</summary>
    private string Besitzer()
    {
        var name = Context.User?.Identity?.Name;
        return !string.IsNullOrEmpty(name)
            ? "n:" + name
            : "ip:" + (Context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString() ?? "unbekannt");
    }

    public Task RaumErstellen(string? name) => _dienst.RaumErstellenAsync(Context.ConnectionId, Besitzer(), name, null, false);
    public Task GegenBot(string? name, string? stufe) => _dienst.RaumErstellenAsync(Context.ConnectionId, Besitzer(), name, stufe ?? "mittel", true);
    public Task Beitreten(string? code, string? name) => _dienst.BeitretenAsync(Context.ConnectionId, code, name);
    public Task Wiederverbinden(string? token) => _dienst.WiederverbindenAsync(Context.ConnectionId, token);
    public Task BotHinzufuegen(string? stufe) => _dienst.BotHinzufuegenAsync(Context.ConnectionId, stufe);
    public Task BotEntfernen() => _dienst.BotEntfernenAsync(Context.ConnectionId);
    public Task Starten() => _dienst.StartenAsync(Context.ConnectionId);
    public Task Weiter() => _dienst.WeiterAsync(Context.ConnectionId);
    public Task Spielen(int index) => _dienst.SpielenAsync(Context.ConnectionId, index);
    public Task Tauschen() => _dienst.TauschenAsync(Context.ConnectionId);
    public Task Zudrehen() => _dienst.ZudrehenAsync(Context.ConnectionId);
    public Task Heirat(string? farbe) => _dienst.HeiratAsync(Context.ConnectionId, farbe);
    public Task Sagen66() => _dienst.Sagen66Async(Context.ConnectionId);
    public Task Verlassen() => _dienst.VerlassenAsync(Context.ConnectionId);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await _dienst.GetrenntAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
