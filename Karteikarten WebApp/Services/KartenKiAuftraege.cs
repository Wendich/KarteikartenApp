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
        /// <summary>Bisher erzeugter Text; wächst während des Streamings.</summary>
        public volatile string Antwort = "";
        /// <summary>Was gerade passiert (z. B. „Prüft Vokabeln mit Wiktionary …“).</summary>
        public volatile string Schritt = "Wird gestartet …";
        /// <summary>Gewählte Online-Quellen („wikidata,wiktionary,tatoeba“).</summary>
        public string Quellen { get; init; } = "";
        /// <summary>Gesetzt, wenn der Nutzer auf „Abbrechen“ geklickt hat.</summary>
        public volatile bool Abgebrochen;
        internal CancellationTokenSource Abbruch { get; } = new();
        public string Fehler { get; set; } = "";
        /// <summary>Chatverlauf inklusive der offenen Anfrage, damit die Seite ihn nach dem Verlassen wiederherstellt.</summary>
        public string VerlaufJson { get; init; } = "[]";
        /// <summary>Bestehender Stapel, zu dem die Karten hinzukommen sollen (null = neuer Stapel).</summary>
        public int? StapelId { get; init; }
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
    public string? Starten(string benutzer, string verlaufJson, int? stapelId, string quellen,
        Func<Action<string>, Action<string>, CancellationToken, Task<string>> arbeit)
    {
        Aufraeumen();
        if (_auftraege.Values.Any(a => a.Benutzer == benutzer && a.Status == Stand.Laeuft))
            return null;

        var kennung = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var auftrag = new Auftrag { Benutzer = benutzer, VerlaufJson = verlaufJson, StapelId = stapelId, Quellen = quellen };
        _auftraege[kennung] = auftrag;

        _ = Task.Run(async () =>
        {
            try
            {
                auftrag.Antwort = await arbeit(text => auftrag.Antwort = text, schritt => auftrag.Schritt = schritt,
                    auftrag.Abbruch.Token);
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
                auftrag.Fehler = "Die KI ist gerade nicht erreichbar oder beschäftigt. Bitte gleich noch einmal versuchen.";
                auftrag.Status = Stand.Fehler;
            }
        });
        return kennung;
    }

    /// <summary>Für das Master-Cockpit, ohne Thema und Karten.</summary>
    internal IEnumerable<CockpitZeile> Cockpit() => _auftraege.Values.Where(a => a.Status == Stand.Laeuft && !a.Abgebrochen).OrderBy(a => a.Erstellt)
        .Select(a => new CockpitZeile("🗂️", "Karteikarten werden erzeugt", a.Benutzer, a.Schritt, Seit: CockpitZeile.Unix(a.Erstellt)));

    /// <summary>Liefert den Auftrag nur seinem eigenen Konto.</summary>
    public Auftrag? Holen(string? kennung, string benutzer)
        => kennung is not null && _auftraege.TryGetValue(kennung, out var a) && a.Benutzer == benutzer ? a : null;

    /// <summary>Bricht einen laufenden Auftrag ab; die bis dahin erstellten Karten bleiben erhalten.</summary>
    public bool Abbrechen(string? kennung, string benutzer)
    {
        var auftrag = Holen(kennung, benutzer);
        if (auftrag is null || auftrag.Status != Stand.Laeuft)
            return false;
        auftrag.Abgebrochen = true;
        auftrag.Abbruch.Cancel();
        return true;
    }

    /// <summary>Der neueste noch nicht abgeholte Auftrag eines Kontos (laufend oder fertig).</summary>
    public (string Kennung, Auftrag Auftrag)? Offen(string? benutzer)
    {
        if (benutzer is null)
            return null;
        Aufraeumen();
        var treffer = _auftraege
            .Where(e => e.Value.Benutzer == benutzer)
            .OrderByDescending(e => e.Value.Erstellt)
            .FirstOrDefault();
        return treffer.Value is null ? null : (treffer.Key, treffer.Value);
    }

    /// <summary>true, solange für das Konto ein Auftrag läuft (für das ⏳ im Reiter).</summary>
    public bool Laeuft(string? benutzer)
        => benutzer is not null && _auftraege.Values.Any(a => a.Benutzer == benutzer && a.Status == Stand.Laeuft);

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
