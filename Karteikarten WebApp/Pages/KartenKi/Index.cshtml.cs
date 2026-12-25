using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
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
    private readonly Modellmitschrift _mitschrift;

    public IndexModel(AppDbContext db, LokaleKi lokal, KartenKiAuftraege auftraege, Modellmitschrift mitschrift)
    {
        _db = db;
        _lokal = lokal;
        _auftraege = auftraege;
        _mitschrift = mitschrift;
    }

    /// <summary>Gewählte Online-Quellen („wikidata,wiktionary,tatoeba“), über alle Schritte im Formular mitgeführt.</summary>
    [BindProperty]
    public string Quellen { get; set; } = "";

    /// <summary>Wiktionary-Prüfung je Karte (gleiche Reihenfolge wie <see cref="Karten"/>; null = nicht geprüft).</summary>
    public List<KartenQuellen.WiktionaryErgebnis?> Pruefungen { get; set; } = new();

    /// <summary>Laufender Hintergrund-Auftrag; gesetzt, solange die KI arbeitet.</summary>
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

    /// <summary>Kategorie des neuen Stapels (Id oder „neu“) – Pflicht.</summary>
    [BindProperty]
    public string? GruppeWahl { get; set; }

    [BindProperty]
    public string? NeuerGruppenName { get; set; }

    public List<Models.Gruppe> Gruppen { get; set; } = new();
    public string? GruppeFehler { get; set; }
    public string? NameFehler { get; set; }

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (User.Identity?.IsAuthenticated == true)
            Gruppen = await GruppenDienst.LadenAsync(_db, Benutzer);
        await next();
    }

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

        // Ein Auftrag läuft noch (oder wartet aufs Abholen), z. B. nach dem Verlassen der Seite:
        // Warte-Anzeige mit seinem Verlauf und Zielstapel wiederherstellen.
        var offen = Gesperrt ? null : _auftraege.Offen(Benutzer);
        if (offen is { } o)
        {
            Auftrag = o.Kennung;
            StapelId = o.Auftrag.StapelId;
            Quellen = o.Auftrag.Quellen;
            if (!await ZielStapelLadenAsync())
                StapelId = null;
            Verlauf = Services.KartenKi.VerlaufLesen(o.Auftrag.VerlaufJson);
            VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
            return Page();
        }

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
        var erste = Verlauf.Count == 0;
        if (erste)
            Quellen = KiFelder.QuellenText();
        var quellen = Quellen;
        var (vorne, hinten) = KartenQuellen.SprachenAusAnfrage(erste ? text : Verlauf[0].Inhalt);
        var thema = KiFelder.Thema;
        var anzahl = Math.Clamp(KiFelder.Anzahl ?? Services.KartenKi.StandardAnzahl, 1, Services.KartenKi.MaxKarten);
        var wuensche = KiFelder.Wuensche;

        // Der Auftrag läuft weiter, nachdem die Seite schon ausgeliefert ist – dort gibt es
        // keine angemeldete Sitzung mehr. Konto und Mitschrift deshalb vorher festhalten.
        var konto = Benutzer;
        var mitschrift = _mitschrift;

        var auftrag = _auftraege.Starten(konto, Services.KartenKi.VerlaufSchreiben(neu), StapelId, quellen,
            async (beiText, schritt, abbruch) =>
        {
            var anweisung = Services.KartenKi.Anweisung;

            // 1. Wikidata: passende Fakten als Grundlage (nur bei der ersten Anfrage).
            if (erste && Services.KartenKi.HatQuelle(quellen, "wikidata"))
            {
                schritt("🌍 Sucht passende Fakten bei Wikidata …");
                var fakten = await WikidataFaktenAsync(baseUrl, apiKey, thema, wuensche, vorne, hinten, anzahl,
                    mitschrift, konto, abbruch);
                if (fakten is not null)
                    anweisung += "\n\n" + fakten;
            }

            // 2. Karten schreiben (live sichtbar).
            schritt("✍️ Schreibt die Karteikarten …");
            var kartenUhr = System.Diagnostics.Stopwatch.StartNew();
            string antwort;
            bool abgebrochen;
            try
            {
                (antwort, abgebrochen) = await AiClient.StreameLokalAsync(baseUrl, apiKey,
                    Services.KartenKi.Modell,
                    neu.Select(n => (n.Rolle, n.Inhalt)),
                    anweisung,
                    tokens, 0.4, beiText, abbruch);
            }
            catch (Exception ex)
            {
                mitschrift.Festhalten(konto, Modellmitschrift.DienstKarteikarten, LokaleKi.Kennung,
                    Services.KartenKi.Modell, dauerMs: kartenUhr.ElapsedMilliseconds, erfolg: false,
                    hinweis: ex.GetType().Name);
                throw;
            }
            // Der Strom liefert keine Tokenzahlen mit – festgehalten werden Konto, Zeit und Dauer.
            mitschrift.Festhalten(konto, Modellmitschrift.DienstKarteikarten, LokaleKi.Kennung,
                Services.KartenKi.Modell, dauerMs: kartenUhr.ElapsedMilliseconds,
                erfolg: !abgebrochen, hinweis: "abgebrochen");
            antwort = antwort.Trim();
            if (abgebrochen)
                return antwort;

            try
            {
                // 3. Wiktionary: Übersetzungen prüfen (Ergebnis landet im Zwischenspeicher).
                if (Services.KartenKi.HatQuelle(quellen, "wiktionary"))
                {
                    schritt("📖 Prüft die Vokabeln mit Wiktionary …");
                    await KartenQuellen.WiktionaryPruefenAsync(Services.KartenKi.PaareLesen(antwort), vorne, hinten, abbruch);
                }

                // 4. Tatoeba: Beispielsätze auf die Rückseite.
                if (Services.KartenKi.HatQuelle(quellen, "tatoeba"))
                {
                    schritt("💬 Holt Beispielsätze von Tatoeba …");
                    antwort = await BeispieleEinfuegenAsync(antwort, vorne, hinten, abbruch);
                }
            }
            catch (OperationCanceledException) when (abbruch.IsCancellationRequested)
            {
                // Abgebrochen: die bereits geschriebenen Karten bleiben erhalten.
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
            {
                // Online-Quelle nicht erreichbar: Karten ohne Prüfung bzw. Beispiele behalten.
            }
            return antwort;
        });
        if (auftrag is null)
        {
            Fehler = "Die KI arbeitet gerade schon an einem Auftrag von dir. Bitte warte, bis er fertig ist, oder brich ihn ab.";
            return Page();
        }

        // Die Seite wartet nicht auf Qwen (Cloudflare bricht nach 100 Sekunden ab), sondern fragt nach.
        Auftrag = auftrag;
        Verlauf = neu;
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
        Eingabe = "";
        return Page();
    }

    /// <summary>Bricht den laufenden Auftrag ab (per Skript); bisherige Karten bleiben erhalten.</summary>
    public IActionResult OnPostAbbrechen()
        => new JsonResult(new { ok = _auftraege.Abbrechen(Auftrag, Benutzer) });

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
        else if (Services.KartenKi.PaareLesen(a.Antwort).Count == 0 && a.Abgebrochen)
            Fehler = "Abgebrochen, bevor die erste Karteikarte fertig war.";
        else if (Services.KartenKi.PaareLesen(a.Antwort).Count == 0)
            Fehler = "Die KI hat keine Karteikarten im erwarteten Format geliefert. Bitte die Anfrage etwas genauer stellen und erneut senden.";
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
        PruefungenBerechnen();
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

        // Jeder KI-Stapel bekommt einen eigenen, neuen Namen (keine Verwechslung mit vorhandenen Stapeln).
        var name = (StapelName ?? "").Trim();
        if (name.Length > 100)
            name = name[..100];
        if (name.Length == 0)
            NameFehler = "Bitte gib dem neuen Stapel einen Namen.";
        else if (await _db.Stapel.AnyAsync(s => s.UserId == Benutzer && s.Name.ToLower() == name.ToLower()))
            NameFehler = $"Du hast schon einen Stapel „{name}“. Bitte gib einen neuen Namen ein.";
        var (gruppe, gruppeFehler) = await GruppenDienst.AufloesenAsync(_db, Benutzer, GruppeWahl, NeuerGruppenName);
        GruppeFehler = gruppeFehler;
        if (NameFehler is not null || gruppe is null)
        {
            _db.ChangeTracker.Clear();
            return Page();
        }

        var stapel = new Models.Stapel
        {
            Name = name,
            Beschreibung = "Mit der KI erstellt." + (string.IsNullOrEmpty(Quellen) ? "" : " " + QuellenBeschreibung()),
            Tags = "KI",
            UserId = Benutzer,
            Gruppe = gruppe
        };
        _db.Stapel.Add(stapel);
        await _db.SaveChangesAsync();

        var ergebnis = await KartenImport.KartenHinzufuegenAsync(_db, stapel.Id,
            Karten.Select(k => (k.Vorderseite, k.Rueckseite)));

        TempData["Meldung"] = $"✅ {ergebnis.Importiert} {KartenImport.KartenText(ergebnis.Importiert)} mit der KI erstellt.";
        return RedirectToPage("/Stapel/Detail", new { id = stapel.Id });
    }

    /// <summary>
    /// Kurzer Planungsschritt: Die KI nennt eine passende Wikidata-Klasse (und Eigenschaft), die Website
    /// holt die Daten. Liefert null, wenn nichts passt oder Wikidata nicht erreichbar ist.
    /// </summary>
    private static async Task<string?> WikidataFaktenAsync(string baseUrl, string apiKey, string? thema, string? wuensche,
        string? vorne, string? hinten, int anzahl, Modellmitschrift mitschrift, string konto, CancellationToken abbruch)
    {
        if (string.IsNullOrWhiteSpace(thema))
            return null;
        var planUhr = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var (planText, _) = await AiClient.StreameLokalAsync(baseUrl, apiKey, Services.KartenKi.Modell,
                new[] { ("user", $"Thema: {thema}" + (string.IsNullOrWhiteSpace(wuensche) ? "" : $"\nWünsche: {wuensche}")) },
                KartenQuellen.WikidataPlanAnweisung, 256, 0, _ => { }, abbruch);
            // Auch der kurze Planungsschritt belegt den Rechenplatz – also mitschreiben.
            mitschrift.Festhalten(konto, Modellmitschrift.DienstKarteikarten, LokaleKi.Kennung,
                Services.KartenKi.Modell, dauerMs: planUhr.ElapsedMilliseconds);
            var plan = KartenQuellen.PlanLesen(planText);
            if (plan is null)
                return null;
            using var zeit = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
            zeit.CancelAfter(TimeSpan.FromSeconds(30));
            // Doppelt so viele Einträge wie Karten: genug Auswahl, aber wenig Text zum Einlesen.
            return await KartenQuellen.WikidataFaktenAsync(plan, vorne ?? "Deutsch", hinten ?? "Englisch", anzahl * 2, zeit.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                       or OperationCanceledException && !abbruch.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Hängt an jede Rückseite einen Tatoeba-Beispielsatz mit Übersetzung an (6 Abfragen gleichzeitig).</summary>
    private static async Task<string> BeispieleEinfuegenAsync(string antwort, string? vorne, string? hinten, CancellationToken abbruch)
    {
        var zeilen = antwort.Split('\n');
        await Parallel.ForEachAsync(Enumerable.Range(0, zeilen.Length),
            new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = abbruch },
            async (i, token) =>
            {
                var paare = Services.KartenKi.PaareLesen(zeilen[i]);
                if (paare.Count != 1)
                    return;
                var beispiel = await KartenQuellen.TatoebaBeispielAsync(paare[0].Vorderseite, paare[0].Rueckseite, vorne, hinten, token);
                if (beispiel is not null)
                    zeilen[i] = $"{paare[0].Vorderseite} :: {paare[0].Rueckseite} — Beispiel: {beispiel}";
            });
        return string.Join("\n", zeilen);
    }

    /// <summary>Ersetzt bei abweichenden Karten die Rückseite durch die Wiktionary-Übersetzung (ohne KI-Anfrage).</summary>
    public async Task<IActionResult> OnPostWiktionaryUebernehmenAsync()
    {
        if (!await ZielStapelLadenAsync())
            return NotFound();
        if (!Vorbereiten())
            return Page();
        if (Karten.Count == 0)
            return Page();

        var geaendert = 0;
        var zeilen = new List<string>();
        for (var i = 0; i < Karten.Count; i++)
        {
            var karte = Karten[i];
            var pr = i < Pruefungen.Count ? Pruefungen[i] : null;
            var rueck = karte.Rueckseite;
            if (pr is { Stand: KartenQuellen.Pruefung.Abweichend, Vorschlaege.Count: > 0 })
            {
                // Beispielsatz von Tatoeba behalten, nur die Übersetzung tauschen.
                var beispiel = rueck.IndexOf(" — Beispiel:", StringComparison.Ordinal);
                rueck = string.Join(", ", pr.Vorschlaege.Take(2)) + (beispiel >= 0 ? rueck[beispiel..] : "");
                geaendert++;
            }
            zeilen.Add($"{karte.Vorderseite} :: {rueck}");
        }

        Verlauf.Add(new Services.KartenKi.Nachricht("user", "Wiktionary-Übersetzungen übernehmen"));
        Verlauf.Add(new Services.KartenKi.Nachricht("assistant", string.Join("\n", zeilen)));
        Karten = Services.KartenKi.AktuelleKarten(Verlauf);
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
        PruefungenBerechnen();
        return Page();
    }

    /// <summary>Wiktionary-Ergebnisse je Karte aus dem Zwischenspeicher (nur wenn gewählt).</summary>
    private void PruefungenBerechnen()
    {
        Pruefungen = new();
        if (!Services.KartenKi.HatQuelle(Quellen, "wiktionary") || Verlauf.Count == 0)
            return;
        var (vorne, hinten) = KartenQuellen.SprachenAusAnfrage(Verlauf[0].Inhalt);
        Pruefungen = Karten.Select(k => KartenQuellen.WiktionaryStand(k, vorne, hinten)).ToList();
        // Weicht die große Mehrheit ab, sind es keine Übersetzungskarten (z. B. Land → Hauptstadt):
        // dann passt die Wörterbuch-Prüfung nicht und wird nicht angezeigt.
        var abweichend = Pruefungen.Count(p => p?.Stand == KartenQuellen.Pruefung.Abweichend);
        var bestaetigt = Pruefungen.Count(p => p?.Stand == KartenQuellen.Pruefung.Bestaetigt);
        if (abweichend >= 3 && abweichend > bestaetigt * 2)
            Pruefungen = new();
    }

    /// <summary>Quellenangabe für die Stapelbeschreibung (Lizenzen verlangen Namensnennung).</summary>
    private string QuellenBeschreibung()
    {
        var namen = new List<string>();
        if (Services.KartenKi.HatQuelle(Quellen, "wikidata")) namen.Add("Wikidata (CC0)");
        if (Services.KartenKi.HatQuelle(Quellen, "wiktionary")) namen.Add("Wiktionary (CC BY-SA 4.0)");
        if (Services.KartenKi.HatQuelle(Quellen, "tatoeba")) namen.Add("Tatoeba (CC BY 2.0 FR)");
        return namen.Count == 0 ? "" : "Quellen: " + string.Join(", ", namen) + ".";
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
        PruefungenBerechnen();
        VerlaufJson = Services.KartenKi.VerlaufSchreiben(Verlauf);
        if (_lokal.DarfNutzen(Benutzer))
            return true;
        Gesperrt = true;
        return false;
    }
}
