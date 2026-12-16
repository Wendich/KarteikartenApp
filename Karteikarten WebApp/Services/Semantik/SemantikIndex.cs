using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services.Semantik;

/// <summary>
/// Hält den Suchindex der semantischen Suche aktuell – im Hintergrund, ohne dass jemand darauf
/// wartet.
///
/// Warum im Hintergrund und nicht beim Speichern einer Karte: Das Einbetten dauert je Text
/// einige Millisekunden, bei einem importierten Stapel mit 300 Karten also spürbar lange.
/// Niemand soll beim Import oder beim Tippen warten. Stattdessen sieht dieser Dienst alle paar
/// Minuten nach, was neu oder geändert ist, und arbeitet es in kleinen Portionen ab.
///
/// Läuft der Einbettungsdienst nicht (deploy/einbettung/einrichten.sh nicht ausgeführt),
/// schläft dieser Dienst einfach weiter – es gibt keine Fehlerflut und keinen Schaden, die
/// Suchseite arbeitet dann wörtlich statt sinngemäß.
/// </summary>
public sealed class SemantikIndex : BackgroundService
{
    private readonly IServiceScopeFactory _bereiche;
    private readonly Einbettungsdienst _dienst;
    private readonly ILogger<SemantikIndex> _protokoll;
    private readonly TimeSpan _pause;
    private readonly int _hoechstJeDurchgang;
    private readonly bool _eingeschaltet;

    /// <summary>Wie viele Einträge beim letzten Durchgang noch fehlten (für die Suchseite).</summary>
    public int ZuletztOffen { get; private set; }

    /// <summary>Wann der letzte Durchgang fertig war.</summary>
    public DateTime? LetzterDurchgang { get; private set; }

    public SemantikIndex(IServiceScopeFactory bereiche, Einbettungsdienst dienst,
        IConfiguration einstellungen, ILogger<SemantikIndex> protokoll)
    {
        _bereiche = bereiche;
        _dienst = dienst;
        _protokoll = protokoll;
        var abschnitt = einstellungen.GetSection("Semantik");
        _eingeschaltet = abschnitt.GetValue("Index", true);
        _pause = TimeSpan.FromMinutes(Math.Max(1, abschnitt.GetValue("PauseMinuten", 3)));
        // 200 Einträge je Durchgang: bei rund 25 ms je Text sind das etwa fünf Sekunden Arbeit.
        _hoechstJeDurchgang = Math.Max(10, abschnitt.GetValue("HoechstJeDurchgang", 200));
    }

    protected override async Task ExecuteAsync(CancellationToken abbruch)
    {
        if (!_eingeschaltet)
            return;

        // Beim Start kurz warten: Erst soll die Website hochkommen und die Datenbank ihr
        // Schema angleichen.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), abbruch);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!abbruch.IsCancellationRequested)
        {
            try
            {
                if (await _dienst.ErreichbarAsync(abbruch))
                    await EinenDurchgangAsync(abbruch);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // Ein Fehler darf den Dienst nicht beenden – beim nächsten Durchgang neu versuchen.
                _protokoll.LogWarning(ex, "Der Suchindex-Durchgang ist schiefgegangen.");
            }

            try
            {
                await Task.Delay(_pause, abbruch);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Ein Durchgang: aufräumen, dann so viel einbetten wie erlaubt.</summary>
    private async Task EinenDurchgangAsync(CancellationToken abbruch)
    {
        using var bereich = _bereiche.CreateScope();
        var db = bereich.ServiceProvider.GetRequiredService<AppDbContext>();

        await VerwaisteLoeschenAsync(db, abbruch);

        var platz = _hoechstJeDurchgang;
        var offen = 0;

        var (getanKarten, offenKarten) = await KartenAbarbeitenAsync(db, platz, abbruch);
        platz -= getanKarten;
        offen += offenKarten;

        if (platz > 0)
        {
            var (_, offenNotizen) = await NotizenAbarbeitenAsync(db, platz, abbruch);
            offen += offenNotizen;
        }
        else
        {
            offen += await OffeneNotizenZaehlenAsync(db, abbruch);
        }

        ZuletztOffen = offen;
        LetzterDurchgang = DateTime.Now;

        if (getanKarten > 0 || offen > 0)
            _protokoll.LogInformation("Suchindex: {Getan} Einträge gerechnet, {Offen} noch offen.",
                _hoechstJeDurchgang - platz, offen);
    }

    /// <summary>Zeilen zu Karten und Notizen entfernen, die es nicht mehr gibt.</summary>
    private static async Task VerwaisteLoeschenAsync(AppDbContext db, CancellationToken abbruch)
    {
        await db.Einbettungen
            .Where(e => e.Art == SemantikTexte.ArtKarte
                && !db.Karten.Any(k => k.Id == e.FremdId))
            .ExecuteDeleteAsync(abbruch);
        await db.Einbettungen
            .Where(e => e.Art == SemantikTexte.ArtNotiz
                && !db.Notizen.Any(n => n.Id == e.FremdId))
            .ExecuteDeleteAsync(abbruch);
    }

    private async Task<(int Getan, int Offen)> KartenAbarbeitenAsync(AppDbContext db, int platz,
        CancellationToken abbruch)
    {
        // Bekannte Hashes einmal holen; damit lässt sich ohne weitere Abfragen entscheiden,
        // was neu gerechnet werden muss.
        var bekannt = await db.Einbettungen.AsNoTracking()
            .Where(e => e.Art == SemantikTexte.ArtKarte)
            .ToDictionaryAsync(e => e.FremdId, e => e.Hash, abbruch);

        var kandidaten = await db.Karten.AsNoTracking()
            .Where(k => k.Stapel!.UserId != "")
            .Select(k => new Eintrag(k.Id, k.Stapel!.UserId,
                k.Inhalt!.Vorderseite, k.Inhalt!.Rueckseite))
            .ToListAsync(abbruch);

        var arbeit = new List<(Eintrag Eintrag, string Text, string Hash)>();
        var offen = 0;
        foreach (var k in kandidaten)
        {
            var text = SemantikTexte.VonKarte(k.Eins, k.Zwei);
            if (text.Length == 0)
                continue;
            var hash = SemantikTexte.Pruefsumme(text);
            if (bekannt.TryGetValue(k.Id, out var alt) && alt == hash)
                continue;
            if (arbeit.Count < platz)
                arbeit.Add((k, text, hash));
            else
                offen++;
        }

        var getan = await SpeichernAsync(db, SemantikTexte.ArtKarte, arbeit, abbruch);
        return (getan, offen);
    }

    private async Task<(int Getan, int Offen)> NotizenAbarbeitenAsync(AppDbContext db, int platz,
        CancellationToken abbruch)
    {
        var bekannt = await db.Einbettungen.AsNoTracking()
            .Where(e => e.Art == SemantikTexte.ArtNotiz)
            .ToDictionaryAsync(e => e.FremdId, e => e.Hash, abbruch);

        var kandidaten = await db.Notizen.AsNoTracking()
            .Where(n => n.UserId != "" && n.UserId != "local")
            // Titel, Inhalt und Tags einzeln holen. Frueher wurden Titel und Tags mit einem
            // Null-Zeichen zu einem Feld verbunden; dieses Zeichen landete unveraendert im
            // SQL-Text, und SQLite hoert beim Null-Zeichen auf zu lesen - die Abfrage brach
            // jedes Mal mit "unrecognized token" ab, Notizen wurden nie eingelesen.
            .Select(n => new Eintrag(n.Id, n.UserId, n.Titel, n.Inhalt, n.Tags))
            .ToListAsync(abbruch);

        var arbeit = new List<(Eintrag Eintrag, string Text, string Hash)>();
        var offen = 0;
        foreach (var n in kandidaten)
        {
            var text = SemantikTexte.VonNotiz(n.Eins, n.Tags, n.Zwei);
            if (text.Length == 0)
                continue;
            var hash = SemantikTexte.Pruefsumme(text);
            if (bekannt.TryGetValue(n.Id, out var alt) && alt == hash)
                continue;
            if (arbeit.Count < platz)
                arbeit.Add((n, text, hash));
            else
                offen++;
        }

        var getan = await SpeichernAsync(db, SemantikTexte.ArtNotiz, arbeit, abbruch);
        return (getan, offen);
    }

    private async Task<int> OffeneNotizenZaehlenAsync(AppDbContext db, CancellationToken abbruch)
        => await db.Notizen.CountAsync(n => n.UserId != "" && n.UserId != "local"
            && !db.Einbettungen.Any(e => e.Art == SemantikTexte.ArtNotiz && e.FremdId == n.Id), abbruch);

    /// <summary>Die Texte einbetten und die Zeilen anlegen oder auffrischen.</summary>
    private async Task<int> SpeichernAsync(AppDbContext db, string art,
        List<(Eintrag Eintrag, string Text, string Hash)> arbeit, CancellationToken abbruch)
    {
        if (arbeit.Count == 0)
            return 0;

        var getan = 0;
        foreach (var portion in arbeit.Chunk(_dienst.HoechstTexte))
        {
            var vektoren = await _dienst.RechnenAsync(portion.Select(a => a.Text).ToList(), false, abbruch);
            if (vektoren is null)
                break;   // Dienst weg – der nächste Durchgang macht weiter.

            for (var i = 0; i < portion.Length; i++)
            {
                var (eintrag, _, hash) = portion[i];
                var zeile = await db.Einbettungen
                    .FirstOrDefaultAsync(e => e.Art == art && e.FremdId == eintrag.Id, abbruch);
                if (zeile is null)
                {
                    zeile = new Einbettung { Art = art, FremdId = eintrag.Id };
                    db.Einbettungen.Add(zeile);
                }
                zeile.UserId = eintrag.Besitzer;
                zeile.Hash = hash;
                zeile.Vektor = Einbettung.AlsBytes(vektoren[i]);
                zeile.Groesse = vektoren[i].Length;
                zeile.Erstellt = DateTime.Now;
                getan++;
            }

            await db.SaveChangesAsync(abbruch);
        }

        return getan;
    }

    /// <summary>
    /// Ein Fundstück aus der Datenbank, bevor daraus Text wird.
    /// Karte: Eins = Vorderseite, Zwei = Rückseite. Notiz: Eins = Titel, Zwei = Inhalt.
    /// </summary>
    private readonly record struct Eintrag(int Id, string Besitzer, string Eins, string Zwei, string Tags = "");
}
