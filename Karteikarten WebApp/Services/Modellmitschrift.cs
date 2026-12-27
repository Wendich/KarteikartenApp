using System.Threading.Channels;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Hält fest, wer wann das Sprachmodell benutzt hat.
///
/// Warum es das gibt: Das Modell hat nur einen Rechenplatz, und der Zugangsdienst
/// (<c>deploy/server/modellzugang.py</c>) schreibt absichtlich nichts mit – er sieht
/// ohnehin nur einen gemeinsamen Schlüssel und kein Konto. Wer das Modell benutzt,
/// weiß deshalb nur die Webapp selbst, und zwar genau an den Stellen, an denen sie
/// es ruft. Diese Stellen melden sich hier.
///
/// Was festgehalten wird: Konto, Zeitpunkt, Dienst, Anbieter, Modell, Tokens, Dauer
/// und ob es geklappt hat. <b>Keine Gesprächsinhalte</b> – weder Frage noch Antwort.
///
/// Wie es geschrieben wird: <see cref="Festhalten"/> kehrt sofort zurück und legt die
/// Zeile in eine Warteschlange; ein einzelner Hintergrundfaden schreibt sie in die
/// Datenbank. So wartet keine Anfrage auf die Mitschrift, und es schreiben nie zwei
/// Fäden gleichzeitig (SQLite mag das nicht). Geht beim Schreiben etwas schief,
/// landet das im Protokoll und die eigentliche Funktion läuft trotzdem weiter:
/// Eine kaputte Mitschrift darf das Modell nicht lahmlegen.
/// </summary>
public sealed class Modellmitschrift : IDisposable
{
    /// <summary>Namen der Dienste – an einer Stelle, damit die Auswertung sie wiedererkennt.</summary>
    public const string DienstChat = "Chat";
    public const string DienstChatDatei = "Chat-Datei";
    public const string DienstLibreChat = "LibreChat";
    public const string DienstKarteikarten = "Karteikarten-KI";
    public const string DienstNotiz = "Notiz-KI";
    public const string DienstEinfacheSprache = "Einfache Sprache";
    public const string DienstBoerse = "Börse: Firmentafel";
    public const string DienstBoersenassistent = "Börse: Assistent";

    private readonly Channel<Modellnutzung> _warteschlange =
        Channel.CreateBounded<Modellnutzung>(new BoundedChannelOptions(2000)
        {
            SingleReader = true,
            // Lieber eine Zeile verlieren als eine Anfrage bremsen.
            FullMode = BoundedChannelFullMode.DropWrite
        });

    private readonly IServiceScopeFactory _bereiche;
    private readonly ILogger<Modellmitschrift> _protokoll;
    private readonly Task _schreiber;
    private readonly int _tageAufheben;
    private DateTime _letztesAufraeumen = DateTime.MinValue;

    public Modellmitschrift(IServiceScopeFactory bereiche, IConfiguration konfiguration,
        ILogger<Modellmitschrift> protokoll)
    {
        _bereiche = bereiche;
        _protokoll = protokoll;

        var abschnitt = konfiguration.GetSection("Modellmitschrift");
        Aktiv = abschnitt.GetValue("Aktiv", true);
        // 0 oder weniger heißt: nie löschen. Sonst mindestens ein Tag.
        _tageAufheben = abschnitt.GetValue("TageAufheben", 90);

        _schreiber = Task.Run(SchreibenAsync);
    }

    /// <summary>false schaltet die Mitschrift ganz ab (Abschnitt „Modellmitschrift“).</summary>
    public bool Aktiv { get; }

    /// <summary>
    /// Eine Modellnutzung vermerken. Kehrt sofort zurück und wirft nie – aufrufen
    /// lässt sich das also auch mitten in einem <c>try</c>-Block.
    /// </summary>
    /// <param name="benutzer">Kontoname. Leer oder null: Die Zeile wird verworfen.</param>
    /// <param name="dienst">Eine der <c>Dienst…</c>-Konstanten dieser Klasse.</param>
    /// <param name="hinweis">Kurzer Grund bei Misserfolg, ohne Gesprächsinhalt.</param>
    public void Festhalten(string? benutzer, string dienst, string anbieter, string? modell,
        int tokensEin = 0, int tokensAus = 0, long dauerMs = 0, bool erfolg = true, string hinweis = "")
    {
        if (!Aktiv || string.IsNullOrWhiteSpace(benutzer))
            return;

        try
        {
            _warteschlange.Writer.TryWrite(new Modellnutzung
            {
                Benutzer = Kuerzen(benutzer, 100),
                Zeitpunkt = DateTime.Now,
                Dienst = Kuerzen(dienst, 60),
                Anbieter = Kuerzen(anbieter, 40),
                Modell = Kuerzen(modell, 200),
                TokensEin = Math.Max(0, tokensEin),
                TokensAus = Math.Max(0, tokensAus),
                DauerMs = (int)Math.Clamp(dauerMs, 0, int.MaxValue),
                Erfolg = erfolg,
                Hinweis = erfolg ? "" : Kuerzen(hinweis, 200)
            });
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Modellnutzung konnte nicht vorgemerkt werden.");
        }
    }

    /// <summary>Schneidet zu lange Werte ab, damit nichts die Tabelle aufbläht.</summary>
    private static string Kuerzen(string? wert, int laenge)
    {
        var sauber = (wert ?? "").Trim();
        return sauber.Length <= laenge ? sauber : sauber[..laenge];
    }

    /// <summary>Der eine Faden, der schreibt. Läuft bis zum Herunterfahren der App.</summary>
    private async Task SchreibenAsync()
    {
        while (await _warteschlange.Reader.WaitToReadAsync())
        {
            while (_warteschlange.Reader.TryRead(out var zeile))
            {
                try
                {
                    using var bereich = _bereiche.CreateScope();
                    var db = bereich.ServiceProvider.GetRequiredService<AppDbContext>();
                    db.Modellnutzungen.Add(zeile);
                    await db.SaveChangesAsync();
                    await AufraeumenAsync(db);
                }
                catch (Exception ex)
                {
                    // Nur melden. Die Mitschrift ist Beiwerk, kein Grund für einen Ausfall.
                    _protokoll.LogWarning(ex, "Modellnutzung von {Benutzer} ({Dienst}) nicht gespeichert.",
                        zeile.Benutzer, zeile.Dienst);
                }
            }
        }
    }

    /// <summary>Höchstens einmal alle sechs Stunden alte Zeilen wegräumen.</summary>
    private async Task AufraeumenAsync(AppDbContext db)
    {
        if (_tageAufheben <= 0 || DateTime.Now - _letztesAufraeumen < TimeSpan.FromHours(6))
            return;
        _letztesAufraeumen = DateTime.Now;

        var grenze = DateTime.Now.AddDays(-_tageAufheben);
        var weg = await db.Modellnutzungen.Where(m => m.Zeitpunkt < grenze).ExecuteDeleteAsync();
        if (weg > 0)
            _protokoll.LogInformation("Modell-Mitschrift: {Anzahl} Zeilen älter als {Tage} Tage gelöscht.",
                weg, _tageAufheben);
    }

    public void Dispose()
    {
        _warteschlange.Writer.TryComplete();
        try
        {
            // Kurz warten, damit die letzten Zeilen beim Herunterfahren noch ankommen.
            _schreiber.Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "Modell-Mitschrift beim Herunterfahren nicht sauber beendet.");
        }
    }
}
