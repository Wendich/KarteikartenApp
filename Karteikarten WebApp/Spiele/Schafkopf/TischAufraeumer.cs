using Schafkopf.Hubs;

namespace Karteikarten_WebApp.Spiele;

/// <summary>
/// Entfernt Tische, an denen niemand mehr verbunden ist, damit die Tischliste im Arbeitsspeicher nicht endlos wächst.
/// Ein Tisch bleibt nach dem letzten Verbindungsabbruch noch eine Weile bestehen, damit Spieler sich wieder verbinden können.
/// </summary>
public sealed class TischAufraeumer : BackgroundService
{
    private static readonly TimeSpan Pruefintervall = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Karenz = TimeSpan.FromMinutes(30);

    private readonly ILogger<TischAufraeumer> _log;
    private readonly SchafkopfBotDienst _bots;
    private readonly Dictionary<string, DateTime> _leerSeit = new();

    public TischAufraeumer(ILogger<TischAufraeumer> log, SchafkopfBotDienst bots)
    {
        _log = log;
        _bots = bots;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppToken)
    {
        using var timer = new PeriodicTimer(Pruefintervall);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppToken))
                Aufraeumen(DateTime.UtcNow);
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal void Aufraeumen(DateTime jetzt)
    {
        var entfernt = 0;
        foreach (var (id, tisch) in SchafkopfHub.Games)
        {
            bool leer;
            try
            {
                // Computer-Mitspieler haben eine Pseudo-Verbindung und zählen nicht als „jemand ist da“.
                leer = !tisch.GetPlayersConnectionIds().Any(id => !SchafkopfBotDienst.IstBotVerbindung(id));
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Tisch konnte nicht geprüft werden.");
                continue;
            }

            if (!leer)
            {
                _leerSeit.Remove(id);
            }
            else if (!_leerSeit.TryGetValue(id, out var seit))
            {
                _leerSeit[id] = jetzt;
            }
            else if (jetzt - seit >= Karenz && SchafkopfHub.Games.TryRemove(id, out _))
            {
                SchafkopfHub.TischBesitzer.TryRemove(id, out _);
                _bots.Vergessen(tisch);
                _leerSeit.Remove(id);
                entfernt++;
            }
        }

        foreach (var id in _leerSeit.Keys.Where(k => !SchafkopfHub.Games.ContainsKey(k)).ToList())
            _leerSeit.Remove(id);

        if (entfernt > 0)
            _log.LogInformation("Schafkopf: {Anzahl} leere Tische entfernt, {Rest} offen.", entfernt, SchafkopfHub.Games.Count);
    }
}
