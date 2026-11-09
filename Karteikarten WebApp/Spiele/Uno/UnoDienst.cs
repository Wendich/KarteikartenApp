using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace Karteikarten_WebApp.Spiele.Uno;

public sealed class UnoRaum
{
    public required string Code { get; init; }
    public string Name => $"Farbspiel-Tisch-{Code}";
    public required string Besitzer { get; init; }
    public readonly object Sync = new();
    public UnoSpiel Spiel { get; } = new();
    public string? HostId { get; set; }
    public DateTime LetzteAktivitaet { get; set; } = DateTime.UtcNow;
}

public sealed record SpielerInfo(string Id, string Name, bool Bot, string? Stufe, int Hand, bool AmZug, bool Getrennt, bool Host, int Platz);

public sealed record Zustand(
    string Phase,
    string Code,
    string RaumName,
    bool IstHost,
    string MeineId,
    List<SpielerInfo> Spieler,
    List<Karte> Hand,
    List<bool> Spielbar,
    Karte? Top,
    string? Farbe,
    int Richtung,
    int ZuZiehen,
    bool KannPassen,
    int? UnoRestMs,
    int? ZugRestMs,
    string? GewinnerId,
    List<string> Log,
    int MinSpieler,
    int MaxSpieler);

/// <summary>
/// Verwaltet Räume, Sitzungen und den zeitlichen Ablauf (Bots, Zeitlimit, Aufräumen). Jeder Raum hat eine eigene Sperre;
/// versendet wird immer außerhalb der Sperre.
/// </summary>
public sealed class UnoDienst
{
    public const int MaxRaeume = 100;
    public const int MaxRaeumeProBesitzer = 3;
    private static readonly TimeSpan GetrenntLobby = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GetrenntSpiel = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OhneMenschen = TimeSpan.FromMinutes(5);
    private static readonly string[] BotNamen = { "Anna", "Ben", "Clara", "Dirk", "Eva", "Finn", "Gina", "Hugo", "Ida", "Jan", "Kim", "Leo" };

    private readonly IHubContext<UnoHub> _hub;
    private readonly ILogger<UnoDienst> _log;
    private readonly ConcurrentDictionary<string, UnoRaum> _raeume = new();
    private readonly ConcurrentDictionary<string, (UnoRaum Raum, UnoSpieler Spieler)> _verbindungen = new();
    private readonly ConcurrentDictionary<string, (UnoRaum Raum, UnoSpieler Spieler)> _tokens = new();

    public UnoDienst(IHubContext<UnoHub> hub, ILogger<UnoDienst> log)
    {
        _hub = hub;
        _log = log;
    }

    public int AnzahlRaeume => _raeume.Count;

    // ---------- Einstieg ----------

    public static string? NameBereinigen(string? name)
    {
        if (name is null)
            return null;
        var sauber = string.Join(' ', new string(name.Where(c => !char.IsControl(c)).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return sauber.Length is >= 1 and <= 20 ? sauber : null;
    }

    public async Task RaumErstellenAsync(string verbindung, string besitzer, string? name)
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

        UnoRaum raum;
        do
        {
            raum = new UnoRaum { Code = Random.Shared.Next(100000, 1000000).ToString(), Besitzer = besitzer };
        } while (!_raeume.TryAdd(raum.Code, raum));

        var spieler = new UnoSpieler { Id = Guid.NewGuid().ToString("N"), Name = sauber, Verbindung = verbindung };
        lock (raum.Sync)
        {
            raum.Spiel.Spieler.Add(spieler);
            raum.HostId = spieler.Id;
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
        UnoSpieler? spieler = null;
        lock (raum.Sync)
        {
            var spiel = raum.Spiel;
            if (spiel.Phase != UnoPhase.Lobby)
                fehler = "Das Spiel hat schon begonnen.";
            else if (spiel.Spieler.Count >= UnoSpiel.MaxSpieler)
                fehler = "Der Raum ist voll.";
            else if (spiel.Spieler.Any(s => string.Equals(s.Name, sauber, StringComparison.CurrentCultureIgnoreCase)))
                fehler = "Dieser Name ist in dem Raum schon vergeben.";
            else
            {
                spieler = new UnoSpieler { Id = Guid.NewGuid().ToString("N"), Name = sauber, Verbindung = verbindung };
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

    private async Task AktionAsync(string verbindung, Func<UnoRaum, UnoSpieler, DateTime, List<string>, string?> aktion)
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
        if (raum.HostId != spieler.Id) return "Nur der Gastgeber kann Bots hinzufügen.";
        var spiel = raum.Spiel;
        if (spiel.Phase != UnoPhase.Lobby) return "Bots können nur vor dem Start hinzugefügt werden.";
        if (spiel.Spieler.Count >= UnoSpiel.MaxSpieler) return "Der Raum ist voll.";
        var bot = new UnoSpieler
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "",
            IstBot = true,
            Stufe = stufe?.ToLowerInvariant() switch { "leicht" => BotStufe.Leicht, "schwer" => BotStufe.Schwer, _ => BotStufe.Mittel },
        };
        var frei = BotNamen.Where(n => spiel.Spieler.All(s => s.Name != "Bot " + n)).ToList();
        bot.Name = "Bot " + (frei.Count > 0 ? frei[Random.Shared.Next(frei.Count)] : Random.Shared.Next(100, 1000).ToString());
        spiel.Spieler.Add(bot);
        return null;
    });

    public Task BotEntfernenAsync(string verbindung, string? spielerId) => AktionAsync(verbindung, (raum, spieler, _, _) =>
    {
        if (raum.HostId != spieler.Id) return "Nur der Gastgeber kann Bots entfernen.";
        if (raum.Spiel.Phase != UnoPhase.Lobby) return "Bots können nur vor dem Start entfernt werden.";
        var bot = raum.Spiel.Spieler.FirstOrDefault(s => s.IstBot && s.Id == spielerId);
        if (bot is null) return "Diesen Bot gibt es nicht.";
        raum.Spiel.Spieler.Remove(bot);
        return null;
    });

    public Task StartenAsync(string verbindung) => AktionAsync(verbindung, (raum, spieler, jetzt, _) =>
    {
        if (raum.HostId != spieler.Id) return "Nur der Gastgeber kann das Spiel starten.";
        if (raum.Spiel.Phase != UnoPhase.Lobby) return "Das Spiel läuft bereits.";
        return raum.Spiel.Starten(jetzt);
    });

    public Task LegenAsync(string verbindung, int index, string? farbe) =>
        AktionAsync(verbindung, (raum, spieler, jetzt, _) => raum.Spiel.Legen(spieler, index, farbe, jetzt));

    public Task ZiehenAsync(string verbindung) =>
        AktionAsync(verbindung, (raum, spieler, jetzt, _) => raum.Spiel.Ziehen(spieler, jetzt));

    public Task UnoRufenAsync(string verbindung) =>
        AktionAsync(verbindung, (raum, spieler, _, _) => raum.Spiel.UnoRufen(spieler));

    public Task ZurueckZurLobbyAsync(string verbindung) => AktionAsync(verbindung, (raum, _, jetzt, benachrichtigen) =>
    {
        if (raum.Spiel.Phase != UnoPhase.Ende) return "Das Spiel ist noch nicht zu Ende.";
        raum.Spiel.ZurueckZurLobby();
        foreach (var getrennt in raum.Spiel.Spieler.Where(s => !s.IstBot && s.Verbindung is null).ToList())
            SpielerEntfernen(raum, getrennt, jetzt, benachrichtigen);
        return null;
    });

    public Task VerlassenAsync(string verbindung) => AktionAsync(verbindung, (raum, spieler, jetzt, benachrichtigen) =>
    {
        SpielerEntfernen(raum, spieler, jetzt, benachrichtigen);
        return null;
    });

    // ---------- Aufräumen und zeitlicher Ablauf ----------

    /// <summary>Muss unter der Raumsperre aufgerufen werden.</summary>
    private void SpielerEntfernen(UnoRaum raum, UnoSpieler spieler, DateTime jetzt, List<string> benachrichtigen)
    {
        raum.Spiel.Entfernen(spieler, jetzt);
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

    private void RaumLoeschen(UnoRaum raum)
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

    private bool TickRaum(UnoRaum raum, DateTime jetzt, List<string> benachrichtigen)
    {
        var spiel = raum.Spiel;
        var geaendert = false;

        var grenze = spiel.Phase == UnoPhase.Spiel ? GetrenntSpiel : GetrenntLobby;
        foreach (var s in spiel.Spieler.Where(x => !x.IstBot && x.GetrenntSeit is { } seit && jetzt - seit >= grenze).ToList())
        {
            SpielerEntfernen(raum, s, jetzt, benachrichtigen);
            geaendert = true;
        }
        if (!_raeume.ContainsKey(raum.Code))
            return false;

        if (!spiel.Spieler.Any(s => !s.IstBot && s.Verbindung is not null) && jetzt - raum.LetzteAktivitaet >= OhneMenschen)
        {
            RaumLoeschen(raum);
            return false;
        }
        if (spiel.Phase != UnoPhase.Spiel)
            return geaendert;

        foreach (var s in spiel.Spieler.Where(x => x.UnoBis is { } bis && jetzt >= bis).ToList())
        {
            spiel.UnoStrafe(s);
            geaendert = true;
        }

        var am = spiel.Aktueller;
        if (am is null)
            return geaendert;

        if (am.IstBot)
        {
            if (am.BotAktionAm is { } faellig && jetzt >= faellig)
            {
                am.BotAktionAm = null;
                spiel.AutomatischerZug(am, am.Stufe, jetzt);
                geaendert = true;
            }
        }
        else if (jetzt >= spiel.ZugEndeAm)
        {
            am.Zeitueberschreitungen++;
            if (am.Zeitueberschreitungen >= 3)
            {
                SpielerEntfernen(raum, am, jetzt, benachrichtigen);
            }
            else
            {
                spiel.AutomatischerZug(am, BotStufe.Mittel, jetzt);
            }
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

    private async Task PushAsync(UnoRaum raum)
    {
        List<(string Verbindung, Zustand Zustand)> sendungen;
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

    private static Zustand ZustandFuer(UnoRaum raum, UnoSpieler ich, DateTime jetzt)
    {
        var spiel = raum.Spiel;
        var spielt = spiel.Phase == UnoPhase.Spiel;
        var aktueller = spiel.Aktueller;
        var amZug = spielt && aktueller == ich;
        return new Zustand(
            spiel.Phase.ToString().ToLowerInvariant(),
            raum.Code,
            raum.Name,
            raum.HostId == ich.Id,
            ich.Id,
            spiel.Spieler.Select(s => new SpielerInfo(
                s.Id, s.Name, s.IstBot, s.IstBot ? s.Stufe.ToString().ToLowerInvariant() : null,
                s.Hand.Count, spielt && s == aktueller, !s.IstBot && s.Verbindung is null, s.Id == raum.HostId, s.Platz)).ToList(),
            ich.Hand.ToList(),
            Enumerable.Range(0, ich.Hand.Count).Select(i => amZug && (ich.GezogenIndex is null || ich.GezogenIndex == i) && spiel.IstSpielbar(ich.Hand[i], ich)).ToList(),
            spiel.Phase == UnoPhase.Lobby ? null : spiel.Top,
            spiel.Phase == UnoPhase.Lobby ? null : spiel.AktuelleFarbe,
            spiel.Richtung,
            ich.ZuZiehen,
            amZug && ich.GezogenIndex is not null,
            ich.UnoBis is { } bis ? Math.Max(0, (int)(bis - jetzt).TotalMilliseconds) : null,
            amZug ? Math.Max(0, (int)(spiel.ZugEndeAm - jetzt).TotalMilliseconds) : null,
            spiel.Gewinner?.Id,
            spiel.Log.ToList(),
            UnoSpiel.MinSpieler,
            UnoSpiel.MaxSpieler);
    }
}

/// <summary>Hintergrunddienst: lässt Bots ziehen, prüft Zeitlimits und räumt leere Räume auf.</summary>
public sealed class UnoTicker : BackgroundService
{
    private readonly UnoDienst _dienst;
    private readonly ILogger<UnoTicker> _log;

    public UnoTicker(UnoDienst dienst, ILogger<UnoTicker> log)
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
                    _log.LogError(ex, "Fehler im Takt des Farbspiels.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}

/// <summary>SignalR-Schnittstelle des Farbspiels; die gesamte Logik liegt im <see cref="UnoDienst"/>.</summary>
public sealed class UnoHub : Hub
{
    private readonly UnoDienst _dienst;

    public UnoHub(UnoDienst dienst) => _dienst = dienst;

    /// <summary>Wer Räume angelegt hat: Benutzername, sonst IP-Adresse (für die Begrenzung pro Besitzer).</summary>
    private string Besitzer()
    {
        var name = Context.User?.Identity?.Name;
        return !string.IsNullOrEmpty(name)
            ? "n:" + name
            : "ip:" + (Context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString() ?? "unbekannt");
    }

    public Task RaumErstellen(string? name) => _dienst.RaumErstellenAsync(Context.ConnectionId, Besitzer(), name);
    public Task Beitreten(string? code, string? name) => _dienst.BeitretenAsync(Context.ConnectionId, code, name);
    public Task Wiederverbinden(string? token) => _dienst.WiederverbindenAsync(Context.ConnectionId, token);
    public Task BotHinzufuegen(string? stufe) => _dienst.BotHinzufuegenAsync(Context.ConnectionId, stufe);
    public Task BotEntfernen(string? spielerId) => _dienst.BotEntfernenAsync(Context.ConnectionId, spielerId);
    public Task Starten() => _dienst.StartenAsync(Context.ConnectionId);
    public Task Legen(int index, string? farbe) => _dienst.LegenAsync(Context.ConnectionId, index, farbe);
    public Task Ziehen() => _dienst.ZiehenAsync(Context.ConnectionId);
    public Task UnoRufen() => _dienst.UnoRufenAsync(Context.ConnectionId);
    public Task ZurueckZurLobby() => _dienst.ZurueckZurLobbyAsync(Context.ConnectionId);
    public Task Verlassen() => _dienst.VerlassenAsync(Context.ConnectionId);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await _dienst.GetrenntAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
