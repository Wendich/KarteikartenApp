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
    private readonly KartenKiAuftraege _auftraege;

    public IndexModel(AppDbContext db, LokaleKi lokal, KartenKiAuftraege auftraege)
    {
        _db = db;
        _lokal = lokal;
        _auftraege = auftraege;
    }

    /// <summary>Laufender Hintergrund-Auftrag; gesetzt, solange Qwen arbeitet.</summary>
    [BindProperty]
    public string? Auftrag { get; set; }

    [BindProperty]
    public string Eingabe { get; set; } = "";

    /// <summary>Felder der ersten Anfrage (Anzahl, Sprachen, Themengebiet, Wünsche).</summary>
    [BindProperty]
    public Services.KartenKi.Felder KiFelder { get; set; } = new();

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
        // Bei einem bestehenden Stapel ist sein Name das naheliegende Themengebiet.
        KiFelder = new Services.KartenKi.Felder { Thema = ZielStapel?.Name };
        return Page();
    }

    public async Task<IActionResult> OnPostSendenAsync()
    {
        if (!await ZielStapelLadenAsync())
            return NotFound();
        if (!Vorbereiten())
            return Page();

        // Erste Anfrage aus den Vorlage-Feldern, danach freie Änderungswünsche.
        var text = Verlauf.Count == 0
            ? Services.KartenKi.AnfrageAusFeldern(KiFelder) ?? ""
            : (Eingabe ?? "").Trim();
        if (text.Length == 0)
        {
            Fehler = Verlauf.Count == 0
                ? "Bitte gib ein Themengebiet ein."
                : "Bitte schreibe, was geändert werden soll.";
            return Page();
        }
        if (text.Length > Services.KartenKi.MaxZeichenNachricht)
        {
            Fehler = $"Die Nachricht ist zu lang (höchstens {Services.KartenKi.MaxZeichenNachricht:N0} Zeichen).";
            return Page();
        }

        var neu = Verlauf.Append(new Services.KartenKi.Nachricht("user", text)).ToList();
        var (baseUrl, apiKey) = (_lokal.BaseUrl, _lokal.ApiKey);
        // Erste Anfrage: gewünschte Anzahl. Änderungswunsch: bisherige Karten plus Luft für Ergänzungen.
        var tokens = Services.KartenKi.TokenGrenze(Verlauf.Count == 0
            ? Math.Clamp(KiFelder.Anzahl ?? Services.KartenKi.StandardAnzahl, 1, Services.KartenKi.MaxKarten)
            : Karten.Count + 100);
        var auftrag = _auftraege.Starten(Benutzer, async () =>
        {
            var ergebnis = await AiClient.SendeAsync(LokaleKi.Kennung, baseUrl, apiKey,
                Services.KartenKi.Modell,
                neu.Select(n => (n.Rolle, n.Inhalt)),
                Services.KartenKi.Anweisung,
                new AiParameter { MaxTokens = tokens, Temperatur = 0.4 });
            return ergebnis.Text.Trim();
        });
        if (auftrag is null)
        {
            Fehler = "Qwen arbeitet gerade schon an einem Auftrag von dir. Bitte warte, bis er fertig ist.";
            return Page();
        }

        // Die Seite wartet nicht auf Qwen (Cloudflare bricht nach 100 Sekunden ab), sondern fragt nach.
        Auftrag = auftrag;
        Verlauf = neu;
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
        Eingabe = "";
        return Page();
    }

    /// <summary>Stand eines Auftrags für die Abfrage per Skript: „laeuft“, „fertig“ oder „fehler“.</summary>
    public IActionResult OnGetStand(string? auftrag)
    {
        var a = _auftraege.Holen(auftrag, Benutzer);
        return new JsonResult(new { stand = a is null ? "unbekannt" : a.Status.ToString().ToLowerInvariant() });
    }

    /// <summary>Holt das Ergebnis eines fertigen Auftrags in den Chat.</summary>
    public async Task<IActionResult> OnPostAbholenAsync()
    {
        if (!await ZielStapelLadenAsync())
            return NotFound();
        if (!Vorbereiten())
            return Page();

        var kennung = Auftrag;
        var a = _auftraege.Holen(kennung, Benutzer);
        if (a is not null && a.Status == KartenKiAuftraege.Stand.Laeuft)
            return Page();   // noch nicht fertig: weiter warten

        // Die letzte Nachricht ist die noch unbeantwortete Anfrage.
        var offen = Verlauf.Count > 0 && Verlauf[^1].Rolle == "user" ? Verlauf[^1].Inhalt : null;
        if (offen is not null)
            Verlauf.RemoveAt(Verlauf.Count - 1);
        Auftrag = null;

        string? antwort = null;
        if (a is null)
            Fehler = "Der Auftrag ist nicht mehr vorhanden (z. B. nach einem Neustart der Website). Bitte noch einmal senden.";
        else if (a.Status == KartenKiAuftraege.Stand.Fehler)
            Fehler = a.Fehler;
        else if (Services.KartenKi.PaareLesen(a.Antwort).Count == 0)
            Fehler = "Qwen hat keine Karteikarten im erwarteten Format geliefert. Bitte die Anfrage etwas genauer stellen und erneut senden.";
        else
            antwort = a.Antwort;

        if (a is not null)
            _auftraege.Entfernen(kennung!);

        if (antwort is not null && offen is not null)
        {
            Verlauf.Add(new Services.KartenKi.Nachricht("user", offen));
            Verlauf.Add(new Services.KartenKi.Nachricht("assistant", antwort));
        }
        else if (offen is not null && Verlauf.Count > 0)
        {
            // Änderungswunsch wieder ins Feld, damit man ihn erneut senden kann.
            Eingabe = offen;
        }
        Karten = Services.KartenKi.AktuelleKarten(Verlauf);
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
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
