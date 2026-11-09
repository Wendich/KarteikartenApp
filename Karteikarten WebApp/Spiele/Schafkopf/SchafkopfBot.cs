using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Schafkopf.Hubs;
using Schafkopf.Logic;
using Schafkopf.Models;
using SkGame = Schafkopf.Models.Game;
using SkPlayer = Schafkopf.Models.Player;

namespace Karteikarten_WebApp.Spiele;

/// <summary>Eine Bot-Stufe: die Schalter für openschafkopf und das harte Zeitlimit pro Zug.</summary>
public sealed record BotStufeInfo(string Schluessel, string Name, string[] Argumente, TimeSpan Zeitlimit);

public static class SchafkopfBotStufen
{
    // Startwerte nach der Empfehlung zu openschafkopf (--simulate-hands, --branching, --prune, --abprune, --snapshotcache).
    public static readonly IReadOnlyList<BotStufeInfo> Alle = new[]
    {
        new BotStufeInfo("anfaenger", "Anfänger", new[] { "--simulate-hands", "10", "--branching", "2,3", "--prune", "hint" }, TimeSpan.FromSeconds(6)),
        new BotStufeInfo("mittel", "Mittel", new[] { "--simulate-hands", "50", "--branching", "3,5", "--prune", "hint" }, TimeSpan.FromSeconds(10)),
        new BotStufeInfo("stark", "Stark", new[] { "--simulate-hands", "200", "--branching", "equiv5", "--abprune", "--snapshotcache" }, TimeSpan.FromSeconds(20)),
        new BotStufeInfo("maximum", "Maximum", new[] { "--simulate-hands", "all", "--branching", "equiv7", "--abprune", "--snapshotcache" }, TimeSpan.FromSeconds(15)),
    };

    public static BotStufeInfo Finden(string? schluessel) =>
        Alle.FirstOrDefault(s => s.Schluessel == schluessel) ?? Alle[1];

    /// <summary>
    /// Mit vielen Restkarten ist der Spielbaum riesig. Deshalb rechnen die oberen Stufen in den ersten Stichen flacher
    /// und erst ab wenigen Restkarten mit der vollen Einstellung (Messung: „all“ mit 8 Karten braucht weit über 30 Sekunden).
    /// </summary>
    public static string[] ArgumenteFuer(BotStufeInfo stufe, int restkarten)
    {
        switch (stufe.Schluessel)
        {
            case "mittel" when restkarten >= 7:
                return new[] { "--simulate-hands", "20", "--branching", "3,5", "--prune", "hint" };
            case "maximum" when restkarten >= 7:
                return Alle[2].Argumente;
            case "maximum" when restkarten == 6:
                return new[] { "--simulate-hands", "500", "--branching", "equiv6", "--abprune", "--snapshotcache" };
            case "maximum" when restkarten == 5:
                return new[] { "--simulate-hands", "1000", "--branching", "equiv7", "--abprune", "--snapshotcache" };
            default:
                return stufe.Argumente;
        }
    }
}

/// <summary>
/// Ruft das Programm openschafkopf (MIT-Lizenz, siehe Data/Tools/openschafkopf/LICENSE) als Unterprozess auf und liefert die beste Karte.
/// Fehlt das Programm oder dauert eine Berechnung zu lange, gibt es null zurück; der Bot spielt dann mit der Ersatzstrategie.
/// </summary>
public sealed class OpenSchafkopfRunner
{
    private readonly string? _pfad;
    private readonly string _arbeitsordner = "";
    private readonly ILogger<OpenSchafkopfRunner> _log;
    private readonly SemaphoreSlim _plaetze = new(2);

    public OpenSchafkopfRunner(IConfiguration konfiguration, IWebHostEnvironment umgebung, ILogger<OpenSchafkopfRunner> log)
    {
        _log = log;
        var relativ = konfiguration["Schafkopf:OpenSchafkopfPfad"] ?? "Data/Tools/openschafkopf/openschafkopf";
        var voll = Path.GetFullPath(Path.Combine(umgebung.ContentRootPath, relativ));
        if (File.Exists(voll))
        {
            _pfad = voll;
            _arbeitsordner = Path.GetDirectoryName(voll)!;
        }
        else
        {
            _log.LogWarning("openschafkopf wurde nicht gefunden ({Pfad}). Die Schafkopf-Bots spielen mit der einfachen Ersatzstrategie.", voll);
        }
    }

    public bool Verfuegbar => _pfad is not null;

    public async Task<string?> VorschlagAsync(string regeln, string hand, string gespielt, string[] argumente, TimeSpan limit)
    {
        if (_pfad is null)
            return null;

        await _plaetze.WaitAsync();
        try
        {
            var start = new ProcessStartInfo(_pfad)
            {
                WorkingDirectory = _arbeitsordner,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var a in new[] { "suggest-card", "--rules", regeln, "--hand", hand })
                start.ArgumentList.Add(a);
            if (gespielt.Length > 0)
            {
                start.ArgumentList.Add("--played-cards");
                start.ArgumentList.Add(gespielt);
            }
            foreach (var a in new[] { "--json", "--strategy", "maxselfishmin" })
                start.ArgumentList.Add(a);
            foreach (var a in argumente)
                start.ArgumentList.Add(a);
            // Die Berechnung nutzt mehrere Kerne; begrenzen, damit die Webseite nicht ausgebremst wird.
            start.Environment["RAYON_NUM_THREADS"] = "4";

            using var prozess = Process.Start(start);
            if (prozess is null)
                return null;
            using var abbruch = new CancellationTokenSource(limit);
            var ausgabe = prozess.StandardOutput.ReadToEndAsync();
            var fehler = prozess.StandardError.ReadToEndAsync();
            try
            {
                await prozess.WaitForExitAsync(abbruch.Token);
            }
            catch (OperationCanceledException)
            {
                try { prozess.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                _log.LogDebug("openschafkopf wurde nach {Limit} abgebrochen.", limit);
                return null;
            }
            var text = await ausgabe;
            if (prozess.ExitCode != 0)
            {
                _log.LogDebug("openschafkopf Fehler: {Text}", (await fehler).Trim());
                return null;
            }
            return BesteKarte(text);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "openschafkopf konnte nicht ausgeführt werden.");
            return null;
        }
        finally
        {
            _plaetze.Release();
        }
    }

    /// <summary>Wählt die Karte mit dem höchsten Erwartungswert der Auszahlung aus der JSON-Ausgabe.</summary>
    internal static string? BesteKarte(string json)
    {
        try
        {
            using var dok = JsonDocument.Parse(json);
            string? beste = null;
            var bestWert = double.MinValue;
            foreach (var zeile in dok.RootElement.GetProperty("vectableline").EnumerateArray())
            {
                var karte = zeile.GetProperty("ostr_header").GetString();
                if (karte is null || karte == "no-details")
                    continue;
                var histogramme = zeile.GetProperty("perminmaxstrategyvecpayout_histogram");
                var strategie = histogramme.TryGetProperty("omaxselfishmin", out var s) && s.ValueKind == JsonValueKind.Array
                    ? s
                    : histogramme.EnumerateObject().Select(p => p.Value).FirstOrDefault(v => v.ValueKind == JsonValueKind.Array);
                if (strategie.ValueKind != JsonValueKind.Array)
                    continue;

                double summe = 0, anzahl = 0;
                foreach (var eintrag in strategie.EnumerateArray())
                {
                    var auszahlung = eintrag[0][0].GetDouble();
                    var haeufigkeit = eintrag[1].GetDouble();
                    summe += auszahlung * haeufigkeit;
                    anzahl += haeufigkeit;
                }
                if (anzahl <= 0)
                    continue;
                var wert = summe / anzahl;
                if (wert > bestWert)
                {
                    bestWert = wert;
                    beste = karte;
                }
            }
            return beste;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }
    }
}

/// <summary>Zustand eines Computer-Mitspielers.</summary>
internal sealed class BotZustand
{
    public required SkGame Spiel { get; init; }
    public required SkPlayer Spieler { get; init; }
    public required string Verbindung { get; init; }
    public required BotStufeInfo Stufe { get; init; }
    public int Geplant;
}

/// <summary>
/// Computer-Mitspieler für Schafkopf. Ein Bot ist ein normaler Spieler mit einer Pseudo-Verbindung („bot:…“). Alle Nachrichten, die das Spiel an
/// ihn schickt, landen hier (über <see cref="BotHubFilter"/>); nach kurzer Denkzeit antwortet er wie ein Mensch über dieselben Hub-Methoden.
/// Bots sehen nur ihre eigene Hand und den öffentlichen Spielverlauf.
/// </summary>
public sealed class SchafkopfBotDienst
{
    private static readonly string[] Namen = { "Sepp", "Resi", "Hias", "Vroni", "Toni", "Lena", "Max", "Moni" };

    private readonly IHubContext<SchafkopfHub> _hubKontext;
    private readonly OpenSchafkopfRunner _runner;
    private readonly ILogger<SchafkopfBotDienst> _log;
    private readonly ConcurrentDictionary<string, BotZustand> _bots = new();
    private readonly ConcurrentDictionary<SkGame, SemaphoreSlim> _spielSperren = new();

    public SchafkopfBotDienst(IHubContext<SchafkopfHub> hubKontext, OpenSchafkopfRunner runner, ILogger<SchafkopfBotDienst> log)
    {
        _hubKontext = hubKontext;
        _runner = runner;
        _log = log;
    }

    public const string Praefix = "bot:";

    public static bool IstBotVerbindung(string verbindung) => verbindung.StartsWith(Praefix, StringComparison.Ordinal);

    internal bool IstBotVerbindungBekannt(string verbindung) => _bots.ContainsKey(verbindung);

    public bool OpenSchafkopfVerfuegbar => _runner.Verfuegbar;

    /// <summary>Hängt die Bot-Weiche in die Clients eines Hubs (alle Nachrichten an Bots werden abgefangen).</summary>
    internal IHubCallerClients Umhuellen(IHubCallerClients innen) => new BotClients(this, innen, innen.Caller, innen.Others);

    internal void Nachricht(string verbindung)
    {
        if (_bots.TryGetValue(verbindung, out var bot))
            Anstossen(bot);
    }

    public void Vergessen(SkGame spiel)
    {
        foreach (var (verbindung, bot) in _bots.Where(b => b.Value.Spiel == spiel).ToList())
            _bots.TryRemove(verbindung, out _);
        _spielSperren.TryRemove(spiel, out _);
    }

    /// <summary>Fügt die beim Anlegen des Tischs gewünschten Bots hinzu (nach dem ersten Menschen, damit dessen Hand beim Austeilen schon steht).</summary>
    public async Task FuelleAufAsync(SkGame spiel, SchafkopfHub hub)
    {
        var anzahl = Interlocked.Exchange(ref spiel.OffeneBots, 0);
        var stufe = SchafkopfBotStufen.Finden(spiel.BotStufe);
        for (var i = 0; i < anzahl && spiel.GameState.Players.Count < 4; i++)
        {
            var frei = Namen.Where(n => spiel.GameState.Players.All(p => !p.Name.StartsWith("Bot " + n, StringComparison.Ordinal))).ToList();
            var name = $"Bot {(frei.Count > 0 ? frei[Random.Shared.Next(frei.Count)] : Random.Shared.Next(100, 999).ToString())} ({stufe.Name})";
            var verbindung = Praefix + Guid.NewGuid().ToString("N");
            var spieler = spiel.GameState.AddPlayer(name, verbindung);
            _bots[verbindung] = new BotZustand { Spiel = spiel, Spieler = spieler, Verbindung = verbindung, Stufe = stufe };
            await spiel.AddPlayer(spieler, hub);
        }
    }

    // ---------- Ablaufsteuerung ----------

    private void Anstossen(BotZustand bot)
    {
        if (Interlocked.Exchange(ref bot.Geplant, 1) != 0)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Random.Shared.Next(700, 1600));
                Interlocked.Exchange(ref bot.Geplant, 0);
                var sperre = _spielSperren.GetOrAdd(bot.Spiel, _ => new SemaphoreSlim(1));
                await sperre.WaitAsync();
                try
                {
                    await PruefeAsync(bot);
                }
                finally
                {
                    sperre.Release();
                }
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref bot.Geplant, 0);
                _log.LogWarning(ex, "Fehler beim Zug des Bots {Name}.", bot.Spieler.Name);
            }
        });
    }

    private SchafkopfHub ErzeugeHub(BotZustand bot)
    {
        var hub = new SchafkopfHub(this)
        {
            Context = new BotKontext(bot.Verbindung),
            Clients = new BotClients(this, _hubKontext.Clients, new BotProxy(this, bot.Verbindung), new BotProxy(this, bot.Verbindung)),
        };
        hub.Context.Items["game"] = bot.Spiel;
        hub.Context.Items["player"] = bot.Spieler;
        return hub;
    }

    private async Task PruefeAsync(BotZustand bot)
    {
        var spiel = bot.Spiel;
        var zustand = spiel.GameState;
        var ich = bot.Spieler;
        if (!SchafkopfHub.Games.Values.Contains(spiel))
            return;
        var hub = ErzeugeHub(bot);
        _log.LogDebug("Bot {Name}: Zustand {Zustand}, Stich {Stich} Karten, am Zug: {AmZug}", ich.Name, zustand.CurrentGameState, zustand.Trick?.Count, zustand.ActionPlayer);

        switch (zustand.CurrentGameState)
        {
            case State.Knock:
                if (!ich.WantToKnockAnswered)
                    await hub.Knock(false);
                break;

            case State.AnnounceHochzeit:
                // Bots bieten keine Hochzeit an und heiraten nicht.
                if (ich.HandTrumpCount(GameType.Ramsch, Color.Herz) == 1 && !ich.HasBeenAskedToOfferMarriage)
                    await hub.Announce(false);
                else if (zustand.AnnouncedGame == GameType.Hochzeit && zustand.Leader != ich && !ich.HasAnsweredMarriageOffer)
                    await hub.Announce(false);
                break;

            case State.Announce:
                if (IstAmZug(zustand, ich) && !ich.WantToPlayAnswered)
                    await hub.Announce(BotStrategie.WillSpielen(ich));
                break;

            case State.AnnounceGameType:
                if (IstAmZug(zustand, ich) && ich.WantToPlay && ich.AnnouncedGameType == GameType.Ramsch)
                {
                    for (var versuch = 0; versuch < 4 && ich.AnnouncedGameType == GameType.Ramsch && IstAmZug(zustand, ich); versuch++)
                        await hub.AnnounceGameType(BotStrategie.Spielart(ich, versuch));
                }
                break;

            case State.AnnounceGameColor:
                if (zustand.Leader == ich)
                    await hub.AnnounceGameColor(await BotStrategie.WaehleFarbeAsync(ich, zustand.AnnouncedGame, hub));
                break;

            case State.Playing:
                if (zustand.Trick is null)
                    break;
                if (zustand.Trick.Count == 4)
                {
                    if (zustand.Trick.Winner == ich)
                        await hub.TakeTrick();
                }
                else if (IstAmZug(zustand, ich))
                {
                    await SpieleKarteAsync(bot, hub);
                }
                break;
        }
    }

    private static bool IstAmZug(GameState zustand, SkPlayer spieler)
    {
        var spielende = zustand.PlayingPlayers;
        return zustand.ActionPlayer >= 0 && zustand.ActionPlayer < spielende.Count && spielende[zustand.ActionPlayer] == spieler;
    }

    private async Task SpieleKarteAsync(BotZustand bot, SchafkopfHub hub)
    {
        var spiel = bot.Spiel;
        var zustand = spiel.GameState;
        var ich = bot.Spieler;
        var hand = ich.GetHandCards().ToList();
        if (hand.Count == 0)
            return;

        var kandidaten = new List<Card>();
        if (hand.Count > 1 && _runner.Verfuegbar)
        {
            var regeln = BotStrategie.Regeln(spiel);
            var eingabe = regeln is null ? null : BotStrategie.Eingabe(spiel, ich);
            if (regeln is not null && eingabe is { } e)
            {
                var uhr = Stopwatch.StartNew();
                var vorschlag = await _runner.VorschlagAsync(regeln, e.Hand, e.Gespielt, SchafkopfBotStufen.ArgumenteFuer(bot.Stufe, hand.Count), bot.Stufe.Zeitlimit);
                _log.LogDebug("Bot {Name} ({Stufe}): openschafkopf {Ergebnis} nach {Ms} ms. Regeln: {Regeln}", ich.Name, bot.Stufe.Name,
                    vorschlag is null ? "ohne Ergebnis" : "schlägt " + vorschlag + " vor", uhr.ElapsedMilliseconds, regeln);
                // Zu langsam oder Fehler: noch einmal mit der schnellen Stufe versuchen.
                vorschlag ??= bot.Stufe.Schluessel == "anfaenger"
                    ? null
                    : await _runner.VorschlagAsync(regeln, e.Hand, e.Gespielt, SchafkopfBotStufen.Alle[0].Argumente, SchafkopfBotStufen.Alle[0].Zeitlimit);
                if (vorschlag is not null && BotStrategie.ParseKarte(vorschlag) is { } p)
                {
                    var karte = hand.FirstOrDefault(c => c.Color == p.Farbe && c.Number == p.Zahl);
                    if (karte is not null)
                        kandidaten.Add(karte);
                }
            }
        }

        // Ersatzstrategie: die niedrigste Karte zuerst; der Server lehnt unzulässige Karten ab, dann kommt die nächste dran.
        var erste = zustand.Trick.Count > 0 ? zustand.Trick.FirstCard : null;
        var trumpf = zustand.AnnouncedGame == GameType.Bettel || zustand.AnnouncedGame == GameType.BettelBrett ? Color.None : zustand.GetTrumpColor();
        kandidaten.AddRange(hand.Where(c => !kandidaten.Contains(c)).OrderBy(c => c.GetValue(zustand.AnnouncedGame, trumpf, erste)));

        foreach (var karte in kandidaten)
        {
            var vorher = ich.GetHandCards().Count;
            await hub.PlayCard($"{karte.Color}-{karte.Number}");
            if (ich.GetHandCards().Count < vorher)
                return;
            _log.LogDebug("Bot {Name}: Karte {Karte} wurde vom Spiel abgelehnt.", ich.Name, karte);
        }
    }
}

/// <summary>Regeln und Entscheidungen der Bots (Ansagen und Eingabe für openschafkopf).</summary>
internal static class BotStrategie
{
    // ---------- Ansagen ----------

    private static int Trumpf(SkPlayer p) => p.HandTrumpCount(GameType.Ramsch, Color.Herz);

    public static bool WillSpielen(SkPlayer p)
    {
        var hand = p.GetHandCards();
        var ober = hand.Count(c => c.Number == 3);
        var trumpf = Trumpf(p);
        return (trumpf >= 5 && ober >= 1) || trumpf >= 6 || (trumpf >= 4 && ober >= 2 && p.IsSauspielPossible());
    }

    public static string Spielart(SkPlayer p, int versuch)
    {
        var hand = p.GetHandCards();
        var unter = hand.Count(c => c.Number == 2);
        var wahl = new List<string>();
        if (p.IsSauspielPossible() && Trumpf(p) <= 6)
            wahl.Add("Sauspiel");
        if (unter >= 3)
            wahl.Add("Wenz");
        wahl.Add("Solo");
        wahl.Add("Wenz");
        return wahl[Math.Min(versuch, wahl.Count - 1)];
    }

    public static async Task<string> WaehleFarbeAsync(SkPlayer p, GameType spielart, SchafkopfHub hub)
    {
        var hand = p.GetHandCards();
        int Anzahl(Color f) => hand.Count(c => c.Color == f);
        if (spielart == GameType.Sauspiel)
        {
            foreach (var farbe in new[] { Color.Eichel, Color.Gras, Color.Schellen }.OrderByDescending(Anzahl))
            {
                if (await p.IsSauspielOnColorPossible(farbe, hub))
                    return farbe.ToString();
            }
        }
        return new[] { Color.Eichel, Color.Gras, Color.Herz, Color.Schellen }.OrderByDescending(Anzahl).First().ToString();
    }

    // ---------- Eingabe für openschafkopf ----------

    private static string FarbBuchstabe(Color f) => f switch { Color.Eichel => "E", Color.Gras => "G", Color.Herz => "H", _ => "S" };

    private static string WertBuchstabe(int zahl) => zahl switch { 2 => "U", 3 => "O", 4 => "K", 10 => "Z", 11 => "A", _ => zahl.ToString(CultureInfo.InvariantCulture) };

    public static string Token(Card c) => FarbBuchstabe(c.Color) + WertBuchstabe(c.Number);

    public static (Color Farbe, int Zahl)? ParseKarte(string token)
    {
        if (token.Length < 2)
            return null;
        Color farbe = char.ToUpperInvariant(token[0]) switch { 'E' => Color.Eichel, 'G' => Color.Gras, 'H' => Color.Herz, 'S' => Color.Schellen, _ => Color.None };
        int zahl = char.ToUpperInvariant(token[1]) switch { 'U' => 2, 'O' => 3, 'K' => 4, 'Z' => 10, 'A' => 11, var z when z is >= '7' and <= '9' => z - '0', _ => 0 };
        return farbe == Color.None || zahl == 0 ? null : (farbe, zahl);
    }

    private static string RegelFarbe(Color f) => f == Color.Schellen ? "Schelln" : f.ToString();

    /// <summary>Regeltext für openschafkopf; null bei Spielen, die es nicht kennt (Bettel, Hochzeit).</summary>
    public static string? Regeln(SkGame spiel)
    {
        var zustand = spiel.GameState;
        var leiter = zustand.Leader;
        var spieler = zustand.PlayingPlayers;
        if (zustand.AnnouncedGame == GameType.Ramsch)
            return "Ramsch";
        if (leiter is null)
            return null;
        var von = (spieler.IndexOf(leiter) - spiel.ErsterIndex + 4) % 4;
        return zustand.AnnouncedGame switch
        {
            GameType.Sauspiel => $"Rufspiel mit der {RegelFarbe(leiter.AnnouncedColor)}-Sau von {von}",
            GameType.Farbsolo => $"{RegelFarbe(zustand.GetTrumpColor())}-Solo von {von}",
            GameType.FarbsoloTout => $"{RegelFarbe(zustand.GetTrumpColor())}-Solo Tout von {von}",
            GameType.Wenz => $"Wenz von {von}",
            GameType.WenzTout => $"Wenz Tout von {von}",
            GameType.Geier => $"Geier von {von}",
            GameType.GeierTout => $"Geier Tout von {von}",
            _ => null,
        };
    }

    /// <summary>Hände (nur die eigene bekannt) und bisher gespielte Karten; Spieler 0 ist, wer den ersten Stich eröffnet hat.</summary>
    public static (string Hand, string Gespielt)? Eingabe(SkGame spiel, SkPlayer ich)
    {
        var spieler = spiel.GameState.PlayingPlayers;
        if (spieler.Count != 4)
            return null;
        var anfang = spiel.GameState.initial_number_of_cards_per_player;
        var gruppen = new List<string>();
        for (var k = 0; k < 4; k++)
        {
            var p = spieler[(spiel.ErsterIndex + k) % 4];
            var rest = anfang - spiel.Gespielt.Count(g => g.Spieler == p);
            if (rest <= 0)
                return null;
            gruppen.Add(p == ich
                ? string.Join(' ', p.GetHandCards().Select(Token))
                : string.Join(' ', Enumerable.Repeat("__", rest)));
        }
        return (string.Join("  ", gruppen), string.Join(' ', spiel.Gespielt.Select(g => Token(g.Karte))));
    }
}

// ---------- Anbindung an SignalR ----------

/// <summary>Nimmt Nachrichten für einen Bot entgegen und stößt dessen nächsten Zug an.</summary>
internal sealed class BotProxy : IClientProxy
{
    private readonly SchafkopfBotDienst _dienst;
    private readonly string _verbindung;

    public BotProxy(SchafkopfBotDienst dienst, string verbindung)
    {
        _dienst = dienst;
        _verbindung = verbindung;
    }

    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        _dienst.Nachricht(_verbindung);
        return Task.CompletedTask;
    }
}

/// <summary>Verteilt eine Nachricht an Bots und an echte Verbindungen.</summary>
internal sealed class GemischterProxy : IClientProxy
{
    private readonly IClientProxy _echte;
    private readonly IReadOnlyList<IClientProxy> _bots;

    public GemischterProxy(IClientProxy echte, IReadOnlyList<IClientProxy> bots)
    {
        _echte = echte;
        _bots = bots;
    }

    public async Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        foreach (var bot in _bots)
            await bot.SendCoreAsync(method, args, cancellationToken);
        await _echte.SendCoreAsync(method, args, cancellationToken);
    }
}

internal sealed class BotClients : IHubCallerClients
{
    private readonly SchafkopfBotDienst _dienst;
    private readonly IHubClients<IClientProxy> _innen;

    public BotClients(SchafkopfBotDienst dienst, IHubClients<IClientProxy> innen, IClientProxy caller, IClientProxy others)
    {
        _dienst = dienst;
        _innen = innen;
        Caller = caller;
        Others = others;
    }

    public IClientProxy Caller { get; }
    public IClientProxy Others { get; }
    public IClientProxy OthersInGroup(string groupName) => _innen.Group(groupName);
    public IClientProxy All => _innen.All;
    public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => _innen.AllExcept(excludedConnectionIds);
    public IClientProxy Client(string connectionId) => _dienst.IstBotVerbindungBekannt(connectionId) ? new BotProxy(_dienst, connectionId) : _innen.Client(connectionId);

    public IClientProxy Clients(IReadOnlyList<string> connectionIds)
    {
        var bots = connectionIds.Where(_dienst.IstBotVerbindungBekannt).Select(id => (IClientProxy)new BotProxy(_dienst, id)).ToList();
        if (bots.Count == 0)
            return _innen.Clients(connectionIds);
        return new GemischterProxy(_innen.Clients(connectionIds.Where(id => !_dienst.IstBotVerbindungBekannt(id)).ToList()), bots);
    }

    public IClientProxy Group(string groupName) => _innen.Group(groupName);
    public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => _innen.GroupExcept(groupName, excludedConnectionIds);
    public IClientProxy Groups(IReadOnlyList<string> groupNames) => _innen.Groups(groupNames);
    public IClientProxy User(string userId) => _innen.User(userId);
    public IClientProxy Users(IReadOnlyList<string> userIds) => _innen.Users(userIds);
}

internal sealed class BotKontext : HubCallerContext
{
    public BotKontext(string verbindung) => ConnectionId = verbindung;

    public override string ConnectionId { get; }
    public override string? UserIdentifier => null;
    public override ClaimsPrincipal? User => null;
    public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
    public override IFeatureCollection Features { get; } = new FeatureCollection();
    public override CancellationToken ConnectionAborted => CancellationToken.None;
    public override void Abort() { }
}

/// <summary>Legt vor jedem Hub-Aufruf die Bot-Weiche in die Clients, damit Nachrichten an Bots nicht ins Leere gehen.</summary>
public sealed class BotHubFilter : IHubFilter
{
    private readonly SchafkopfBotDienst _dienst;

    public BotHubFilter(SchafkopfBotDienst dienst) => _dienst = dienst;

    public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (invocationContext.Hub is SchafkopfHub hub)
            hub.Clients = _dienst.Umhuellen(hub.Clients);
        return next(invocationContext);
    }

    public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        if (context.Hub is SchafkopfHub hub)
            hub.Clients = _dienst.Umhuellen(hub.Clients);
        return next(context, exception);
    }
}
