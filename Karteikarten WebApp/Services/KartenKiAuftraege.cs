using System.Collections.Concurrent;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Hintergrund-Aufträge für die KI-Karteikarten. Qwen braucht für viele Karten mehrere Minuten;
/// Cloudflare bricht aber jede Anfrage nach 100 Sekunden ab. Deshalb wartet die Seite nicht auf
/// die Antwort, sondern startet hier einen Auftrag und fragt alle paar Sekunden nach dem Stand.
/// Die Aufträge liegen nur im Arbeitsspeicher (nach einem Neustart sind laufende Aufträge weg).
/// </summary>
public sealed class KartenKiAuftraege
{
    public enum Stand { Laeuft, Fertig, Fehler }

    public sealed class Auftrag
    {
        public required string Benutzer { get; init; }
        public DateTime Erstellt { get; } = DateTime.UtcNow;
        public volatile Stand Status = Stand.Laeuft;
        public string Antwort { get; set; } = "";
        public string Fehler { get; set; } = "";
    }

    /// <summary>Fertige Ergebnisse werden so lange zum Abholen aufbewahrt.</summary>
    private static readonly TimeSpan Aufbewahren = TimeSpan.FromHours(2);

    private readonly ConcurrentDictionary<string, Auftrag> _auftraege = new();
    private readonly ILogger<KartenKiAuftraege> _protokoll;

    public KartenKiAuftraege(ILogger<KartenKiAuftraege> protokoll) => _protokoll = protokoll;

    /// <summary>
    /// Startet einen Auftrag. Liefert null, wenn für dieses Konto schon einer läuft
    /// (ein Konto soll die Grafikkarte nicht mehrfach gleichzeitig belegen).
    /// </summary>
    public string? Starten(string benutzer, Func<Task<string>> arbeit)
    {
        Aufraeumen();
        if (_auftraege.Values.Any(a => a.Benutzer == benutzer && a.Status == Stand.Laeuft))
            return null;

        var kennung = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var auftrag = new Auftrag { Benutzer = benutzer };
        _auftraege[kennung] = auftrag;

        _ = Task.Run(async () =>
        {
            try
            {
                auftrag.Antwort = await arbeit();
                auftrag.Status = Stand.Fertig;
            }
            catch (ModellwechselException ex)
            {
                auftrag.Fehler = ex.Message;
                auftrag.Status = Stand.Fehler;
            }
            catch (Exception ex)
            {
                _protokoll.LogWarning(ex, "KI-Karteikarten: Anfrage an das eigene Modell fehlgeschlagen.");
                auftrag.Fehler = "Qwen ist gerade nicht erreichbar oder beschäftigt. Bitte gleich noch einmal versuchen.";
                auftrag.Status = Stand.Fehler;
            }
        });
        return kennung;
    }

    /// <summary>Liefert den Auftrag nur seinem eigenen Konto.</summary>
    public Auftrag? Holen(string? kennung, string benutzer)
        => kennung is not null && _auftraege.TryGetValue(kennung, out var a) && a.Benutzer == benutzer ? a : null;

    /// <summary>Entfernt einen abgeholten Auftrag.</summary>
    public void Entfernen(string kennung) => _auftraege.TryRemove(kennung, out _);

    private void Aufraeumen()
    {
        var grenze = DateTime.UtcNow - Aufbewahren;
        foreach (var (kennung, auftrag) in _auftraege)
        {
            if (auftrag.Status != Stand.Laeuft && auftrag.Erstellt < grenze)
                _auftraege.TryRemove(kennung, out _);
        }
    }
}
