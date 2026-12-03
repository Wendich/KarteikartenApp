using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.KartenKi;

/// <summary>
/// „KI-Karteikarten“: Karteikarten per Chat mit dem eigenen Modell (nur Qwen) erzeugen und
/// mit einem Klick als neuen Stapel speichern. Der Chatverlauf liegt nur im Formular (kein
/// Speichern in der Datenbank), gespeichert werden ausschließlich die fertigen Karten.
/// </summary>
[EnableRateLimiting("api")]
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly LokaleKi _lokal;
    private readonly ILogger<IndexModel> _protokoll;

    public IndexModel(AppDbContext db, LokaleKi lokal, ILogger<IndexModel> protokoll)
    {
        _db = db;
        _lokal = lokal;
        _protokoll = protokoll;
    }

    [BindProperty]
    public string Eingabe { get; set; } = "";

    [BindProperty]
    public string VerlaufJson { get; set; } = "[]";

    [BindProperty]
    public string StapelName { get; set; } = "";

    /// <summary>Gesetzt, wenn die Karten zu einem bestehenden Stapel hinzugefügt werden sollen.</summary>
    [BindProperty(SupportsGet = true)]
    public int? StapelId { get; set; }

    /// <summary>Der bestehende Stapel (nur eigene), zu dem die Karten hinzukommen.</summary>
    public Models.Stapel? ZielStapel { get; set; }
    public int ZielKartenAnzahl { get; set; }

    public List<Services.KartenKi.Nachricht> Verlauf { get; set; } = new();
    public List<Services.KartenKi.Paar> Karten { get; set; } = new();
    public string? Fehler { get; set; }
    public bool Gesperrt { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task<IActionResult> OnGetAsync()
    {
        Gesperrt = !_lokal.DarfNutzen(Benutzer);
        if (!await ZielStapelLadenAsync())
            return NotFound();
        Eingabe = ZielStapel is null
            ? Services.KartenKi.Vorlage
            : Services.KartenKi.VorlageFuerStapel(ZielStapel.Name);
        return Page();
    }

    public async Task<IActionResult> OnPostSendenAsync()
    {
        if (!await ZielStapelLadenAsync())
            return NotFound();
        if (!Vorbereiten())
            return Page();

        var text = (Eingabe ?? "").Trim();
        if (text.Length == 0)
        {
            Fehler = "Bitte schreibe, welche Karteikarten erstellt werden sollen.";
            return Page();
        }
        if (text.Length > Services.KartenKi.MaxZeichenNachricht)
        {
            Fehler = $"Die Nachricht ist zu lang (höchstens {Services.KartenKi.MaxZeichenNachricht:N0} Zeichen).";
            return Page();
        }

        var neu = Verlauf.Append(new Services.KartenKi.Nachricht("user", text)).ToList();
        string antwort;
        try
        {
            var ergebnis = await AiClient.SendeAsync(LokaleKi.Kennung, _lokal.BaseUrl, _lokal.ApiKey,
                Services.KartenKi.Modell,
                neu.Select(n => (n.Rolle, n.Inhalt)),
                Services.KartenKi.Anweisung,
                new AiParameter { MaxTokens = 8192, Temperatur = 0.4 });
            antwort = ergebnis.Text.Trim();
        }
        catch (ModellwechselException ex)
        {
            Fehler = ex.Message;
            return Page();
        }
        catch (Exception ex)
        {
            _protokoll.LogWarning(ex, "KI-Karteikarten: Anfrage an das eigene Modell fehlgeschlagen.");
            Fehler = "Qwen ist gerade nicht erreichbar oder beschäftigt. Bitte gleich noch einmal versuchen.";
            return Page();
        }

        if (Services.KartenKi.PaareLesen(antwort).Count == 0)
        {
            Fehler = "Qwen hat keine Karteikarten im erwarteten Format geliefert. Bitte die Anfrage etwas genauer stellen und erneut senden.";
            return Page();
        }

        neu.Add(new Services.KartenKi.Nachricht("assistant", antwort));
        Verlauf = neu;
        Karten = Services.KartenKi.AktuelleKarten(Verlauf);
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
        Eingabe = "";
        return Page();
    }

    public async Task<IActionResult> OnPostSpeichernAsync()
    {
        if (!await ZielStapelLadenAsync())
            return NotFound();
        if (!Vorbereiten())
            return Page();

        if (Karten.Count == 0)
        {
            Fehler = "Es gibt noch keine Karteikarten zum Speichern. Bitte zuerst welche erstellen lassen.";
            return Page();
        }

        if (ZielStapel is not null)
        {
            if (ZielKartenAnzahl + Karten.Count > Models.Stapel.MaxKartenProStapel)
            {
                Fehler = $"Der Stapel hat schon {ZielKartenAnzahl:N0} Karten. Zusammen wären es mehr als {Models.Stapel.MaxKartenProStapel:N0} Karten pro Stapel. Bitte als neuen Stapel speichern.";
                return Page();
            }

            var hinzu = await KartenImport.KartenHinzufuegenAsync(_db, ZielStapel.Id,
                Karten.Select(k => (k.Vorderseite, k.Rueckseite)));
            TempData["Meldung"] = $"✅ {hinzu.Importiert} {KartenImport.KartenText(hinzu.Importiert)} mit der KI erstellt und zum Stapel hinzugefügt."
                + KartenImport.DuplikateSatz(hinzu.DuplikateUebersprungen);
            return RedirectToPage("/Stapel/Detail", new { id = ZielStapel.Id });
        }

        var name = (StapelName ?? "").Trim();
        if (name.Length == 0)
        {
            Fehler = "Bitte gib dem Stapel einen Namen.";
            return Page();
        }
        if (name.Length > 100)
            name = name[..100];

        var stapel = new Models.Stapel
        {
            Name = name,
            Beschreibung = "Mit der KI (Qwen) erstellt.",
            Tags = "KI",
            UserId = Benutzer
        };
        _db.Stapel.Add(stapel);
        await _db.SaveChangesAsync();

        var ergebnis = await KartenImport.KartenHinzufuegenAsync(_db, stapel.Id,
            Karten.Select(k => (k.Vorderseite, k.Rueckseite)));

        TempData["Meldung"] = $"✅ {ergebnis.Importiert} {KartenImport.KartenText(ergebnis.Importiert)} mit der KI erstellt.";
        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }

    /// <summary>Lädt den Zielstapel, falls StapelId gesetzt ist. false = fremder oder unbekannter Stapel.</summary>
    private async Task<bool> ZielStapelLadenAsync()
    {
        if (StapelId is null)
            return true;
        ZielStapel = await _db.Stapel.FirstOrDefaultAsync(s => s.Id == StapelId && s.UserId == Benutzer);
        if (ZielStapel is null)
            return false;
        ZielKartenAnzahl = await _db.Karten.CountAsync(k => k.StapelId == ZielStapel.Id);
        return true;
    }

    /// <summary>Prüft die Freigabe und stellt Verlauf und Karten aus dem Formular wieder her.</summary>
    private bool Vorbereiten()
    {
        // Werte kommen bei jedem Absenden neu aus dem Formular; ModelState würde sonst alte Eingaben anzeigen.
        ModelState.Clear();
        Verlauf = Services.KartenKi.VerlaufLesen(VerlaufJson);
        Karten = Services.KartenKi.AktuelleKarten(Verlauf);
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
        if (_lokal.DarfNutzen(Benutzer))
            return true;
        Gesperrt = true;
        return false;
    }
}
