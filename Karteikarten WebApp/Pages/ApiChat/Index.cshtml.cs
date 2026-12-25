using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace Karteikarten_WebApp.Pages.ApiChat;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly LokaleKi _lokal;
    private readonly Modellmitschrift _mitschrift;

    public IndexModel(AppDbContext db, LokaleKi lokal, Modellmitschrift mitschrift)
    {
        _db = db;
        _lokal = lokal;
        _mitschrift = mitschrift;
    }

    public List<ChatOrdner> Ordner { get; set; } = new();
    public List<Chat> Chats { get; set; } = new();
    public List<ChatVorlage> Vorlagen { get; set; } = new();
    public List<ApiProfil> Profile { get; set; } = new();
    public Chat? AktiverChat { get; set; }
    public bool HatApiKey { get; set; }
    public int AktiveProfilId { get; set; }
    public string AktivesModell { get; set; } = "";
    public bool AntwortAusstehend { get; set; }
    public bool HatWebSucheKey { get; set; }
    public int ChatTokensEin { get; set; }
    public int ChatTokensAus { get; set; }
    public double ChatKostenSchaetzung { get; set; }
    [TempData] public string? Meldung { get; set; }

    [BindProperty] public string NeueNachricht { get; set; } = "";
    [BindProperty] public string OrdnerName { get; set; } = "";
    [BindProperty] public int ChatId { get; set; }
    [BindProperty] public int ZielOrdnerId { get; set; }
    [BindProperty] public int ProfilId { get; set; }
    [BindProperty] public int NachrichtId { get; set; }
    [BindProperty(SupportsGet = true)] public string Suche { get; set; } = "";
    [BindProperty] public int VorlageId { get; set; }
    [BindProperty] public string VorlagenName { get; set; } = "";
    [BindProperty] public string Modell { get; set; } = "";
    [BindProperty] public bool WebSucheAktiv { get; set; }

    // Schlüssel, die nur im Browser gespeichert sind, kommen pro Anfrage vom Client.
    [BindProperty] public string ClientApiKey { get; set; } = "";
    [BindProperty] public string ClientWebSucheKey { get; set; } = "";

    /// <summary>
    /// Adresse und Schlüssel für die Anfrage. Beim eigenen Modell bestimmt sie der
    /// Server, sonst das Profil bzw. der nur im Browser gespeicherte Schlüssel.
    /// Gibt <c>null</c> zurück, wenn das Konto das eigene Modell nicht benutzen darf.
    /// </summary>
    private KiZugang? Zugang(ApiProfil profil)
    {
        try
        {
            return _lokal.Zugang(profil, Benutzer, Schluessel.Bereinigen(ClientApiKey));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
    [BindProperty] public bool DateiErstellen { get; set; }
    [BindProperty] public int DateiAnzahl { get; set; } = 700;
    [BindProperty] public string DateiFormat { get; set; } = "karten";

    // ===== Chat-Parameter =====
    /// <summary>Denkaufwand: aus, minimal, niedrig, mittel, hoch, maximal.</summary>
    [BindProperty] public string DenkAufwand { get; set; } = "aus";
    /// <summary>Als Text gebunden, damit „0.7“ und „0,7“ unabhängig von der Server-Sprache funktionieren.</summary>
    [BindProperty] public string Temperatur { get; set; } = "";
    [BindProperty] public string TopP { get; set; } = "";
    [BindProperty] public int MaxTokens { get; set; } = 4096;
    [BindProperty] public string Ausfuehrlichkeit { get; set; } = "";
    [BindProperty] public int VerlaufLimit { get; set; }
    [BindProperty] public string SystemPrompt { get; set; } = "";

    /// <summary>Kurzfassung der aktiven Parameter für die Anzeige im Chat.</summary>
    public List<string> ParameterChips { get; set; } = new();

    private string Benutzer => User.Identity!.Name!;

    /// <summary>true, wenn dieses Konto das selbst gehostete Modell benutzen darf.</summary>
    public bool DarfLokal => _lokal.DarfNutzen(User.Identity?.Name);

    /// <summary>Modellname des eigenen Servers, für die Auswahlliste.</summary>
    public string LokalModell => _lokal.StandardModell;

    public async Task<IActionResult> OnGetAsync(int? chatId, bool antwort = false)
    {
        await LadeSeitenleisteAsync();
        Vorlagen = await _db.ChatVorlagen.Where(v => v.UserId == Benutzer)
            .OrderBy(v => v.Name).ToListAsync();

        Profile = await _db.ApiProfile.Where(p => p.UserId == Benutzer).OrderBy(p => p.Name).ToListAsync();
        HatApiKey = Profile.Count > 0;

        var einst = await HoleEinstellungenAsync();
        HatWebSucheKey = !string.IsNullOrWhiteSpace(einst.WebSucheApiKey);
        WebSucheAktiv = einst.WebSucheStandard;

        var aktivesProfil = Profile.FirstOrDefault(p => p.Id == einst.AktivesProfilId) ?? Profile.FirstOrDefault();
        AktiveProfilId = aktivesProfil?.Id ?? 0;
        AktivesModell = !string.IsNullOrWhiteSpace(einst.AktivesModell) ? einst.AktivesModell! : aktivesProfil?.Model ?? "";

        // Zuletzt gewählte Parameter vorbelegen.
        DenkAufwand = AiModellKatalog.DenkStufeBereinigen(einst.DenkAufwand);
        Temperatur = AiClient.ZahlSchreiben(einst.Temperatur);
        TopP = AiClient.ZahlSchreiben(einst.TopP);
        MaxTokens = einst.MaxTokens > 0 ? einst.MaxTokens : 4096;
        Ausfuehrlichkeit = einst.Ausfuehrlichkeit ?? "";
        VerlaufLimit = einst.VerlaufLimit;
        ParameterChips = BaueParameterChips(einst);

        if (chatId is not null)
        {
            AktiverChat = await _db.Chats
                .Include(c => c.Nachrichten)
                .FirstOrDefaultAsync(c => c.Id == chatId && c.UserId == Benutzer);

            if (AktiverChat is not null)
            {
                AktiverChat.Nachrichten = AktiverChat.Nachrichten.OrderBy(n => n.Erstellt).ThenBy(n => n.Id).ToList();
                var antworten = AktiverChat.Nachrichten.Where(n => n.Rolle == "assistant").ToList();
                ChatTokensEin = antworten.Sum(n => n.TokensEin);
                ChatTokensAus = antworten.Sum(n => n.TokensAus);
                ChatKostenSchaetzung = antworten.Sum(n => n.KostenSchaetzung);
                SystemPrompt = AktiverChat.SystemPrompt ?? "";
                if (!string.IsNullOrWhiteSpace(SystemPrompt))
                    ParameterChips.Add("📜 System-Prompt");
            }
        }

        AntwortAusstehend = antwort && AktiverChat is not null;

        return Page();
    }

    public async Task<IActionResult> OnPostNeuerChatAsync()
    {
        var ordnerId = ZielOrdnerId == 0 ? (int?)null : ZielOrdnerId;
        var chat = new Chat { Titel = "Neuer Chat", OrdnerId = ordnerId, UserId = Benutzer, Erstellt = DateTime.Now };
        _db.Chats.Add(chat);
        await _db.SaveChangesAsync();

        return RedirectToPage(new { chatId = chat.Id });
    }

    public async Task<IActionResult> OnPostNeuerOrdnerAsync()
    {
        if (!string.IsNullOrWhiteSpace(OrdnerName))
        {
            _db.ChatOrdner.Add(new ChatOrdner { Name = OrdnerName.Trim(), UserId = Benutzer });
            await _db.SaveChangesAsync();
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostFavoritAsync()
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is null)
            return NotFound();

        chat.Favorit = !chat.Favorit;
        await _db.SaveChangesAsync();
        return RedirectToPage(new { chatId = chat.Id, Suche });
    }

    public async Task<IActionResult> OnPostVorlageSpeichernAsync()
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is null)
            return NotFound();

        var name = (VorlagenName ?? "").Trim();
        var prompt = Kuerzen(SystemPrompt?.Trim() ?? "", 4000);
        if (name.Length is 0 or > 60 || prompt.Length == 0)
        {
            Meldung = "Bitte einen Namen (maximal 60 Zeichen) und einen System-Prompt eintragen.";
            return RedirectToPage(new { chatId = chat.Id, Suche });
        }

        _db.ChatVorlagen.Add(new ChatVorlage
        {
            UserId = Benutzer,
            Name = name,
            Prompt = prompt
        });
        await _db.SaveChangesAsync();
        Meldung = $"Die Rolle „{name}“ wurde gespeichert.";
        return RedirectToPage(new { chatId = chat.Id, Suche });
    }

    public async Task<IActionResult> OnPostVorlageAnwendenAsync()
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        var vorlage = await _db.ChatVorlagen.FirstOrDefaultAsync(v => v.Id == VorlageId && v.UserId == Benutzer);
        if (chat is null || vorlage is null)
            return NotFound();

        chat.SystemPrompt = vorlage.Prompt;
        await _db.SaveChangesAsync();
        return RedirectToPage(new { chatId = chat.Id, Suche });
    }

    public async Task<IActionResult> OnPostVorlageLoeschenAsync(int id)
    {
        var vorlage = await _db.ChatVorlagen.FirstOrDefaultAsync(v => v.Id == id && v.UserId == Benutzer);
        if (vorlage is not null)
        {
            _db.ChatVorlagen.Remove(vorlage);
            await _db.SaveChangesAsync();
        }
        return RedirectToPage(new { chatId = ChatId, Suche });
    }

    public async Task<IActionResult> OnPostSendenAsync()
    {
        var profiles = await _db.ApiProfile.Where(p => p.UserId == Benutzer).OrderBy(p => p.Name).ToListAsync();
        var profil = profiles.FirstOrDefault(p => p.Id == ProfilId) ?? profiles.FirstOrDefault();
        if (profil is null)
            return RedirectToPage("/ApiChat/Einstellungen");
        var zugang = Zugang(profil);
        if (zugang is null || string.IsNullOrWhiteSpace(zugang.ApiKey))
            return RedirectToPage("/ApiChat/Einstellungen", new { keyFehlt = true });

        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(NeueNachricht))
            return RedirectToPage(new { chatId = chat.Id });

        var model = !string.IsNullOrWhiteSpace(Modell) ? Modell.Trim() : profil.Model;

        // Auswahl (Profil + Modell) pro Benutzer dauerhaft speichern.
        var einst = await HoleEinstellungenAsync();
        einst.AktivesProfilId = profil.Id;
        einst.AktivesModell = model;
        einst.WebSucheStandard = WebSucheAktiv;
        ParameterUebernehmen(einst);

        // System-Prompt gehört zum Chat (jeder Chat kann eine eigene Rolle haben).
        chat.SystemPrompt = Kuerzen(SystemPrompt?.Trim() ?? "", 4000);

        // Nur die Benutzernachricht speichern – die Antwort wird getrennt generiert.
        _db.ChatNachrichten.Add(new ChatNachricht
        {
            ChatId = chat.Id,
            Rolle = "user",
            Inhalt = NeueNachricht.Trim(),
            WebSuche = WebSucheAktiv,
            DateiAnzahl = DateiErstellen ? Math.Clamp(DateiAnzahl, 1, ChatDateiHelfer.MaxEintraege) : 0,
            DateiFormat = DateiErstellen ? ChatDateiHelfer.FormatBereinigen(DateiFormat) : ""
        });

        if (chat.Titel == "Neuer Chat")
        {
            var titel = NeueNachricht.Trim();
            chat.Titel = titel.Length <= 40 ? titel : titel[..40];
        }

        await _db.SaveChangesAsync();

        return RedirectToPage(new { chatId = chat.Id, antwort = true });
    }

    public async Task<IActionResult> OnPostGenerierenAsync()
    {
        var chat = await _db.Chats.Include(c => c.Nachrichten)
            .FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is null)
            return NotFound();

        var einst = await HoleEinstellungenAsync();
        var profiles = await _db.ApiProfile.Where(p => p.UserId == Benutzer).OrderBy(p => p.Name).ToListAsync();
        var profil = profiles.FirstOrDefault(p => p.Id == einst.AktivesProfilId) ?? profiles.FirstOrDefault();
        if (profil is null)
            return RedirectToPage(new { chatId = chat.Id });
        var zugang = Zugang(profil);
        if (zugang is null || string.IsNullOrWhiteSpace(zugang.ApiKey))
            return RedirectToPage("/ApiChat/Einstellungen", new { keyFehlt = true });
        var apiKey = zugang.ApiKey;

        var nachrichten = chat.Nachrichten.OrderBy(n => n.Erstellt).ThenBy(n => n.Id).ToList();

        // Bereits beantwortet (letzte Nachricht stammt vom Assistenten)? Dann nichts tun.
        if (nachrichten.Count > 0 && nachrichten[^1].Rolle == "assistant")
            return RedirectToPage(new { chatId = chat.Id });

        // Verlauf ggf. auf die letzten N Nachrichten begrenzen (spart Tokens/Kosten).
        var verlaufNachrichten = nachrichten;
        if (einst.VerlaufLimit > 0 && nachrichten.Count > einst.VerlaufLimit)
        {
            verlaufNachrichten = nachrichten.Skip(nachrichten.Count - einst.VerlaufLimit).ToList();
            // Der Verlauf muss mit einer Nutzernachricht beginnen (Anforderung von Claude).
            while (verlaufNachrichten.Count > 1 && verlaufNachrichten[0].Rolle != "user")
                verlaufNachrichten.RemoveAt(0);
        }

        var verlauf = verlaufNachrichten.Select(n => (n.Rolle, n.Inhalt)).ToList();
        var model = !string.IsNullOrWhiteSpace(einst.AktivesModell) ? einst.AktivesModell! : profil.Model;

        var parameter = new AiParameter
        {
            DenkAufwand = AiModellKatalog.DenkStufeBereinigen(einst.DenkAufwand),
            Temperatur = einst.Temperatur,
            TopP = einst.TopP,
            MaxTokens = einst.MaxTokens > 0 ? einst.MaxTokens : 4096,
            Ausfuehrlichkeit = einst.Ausfuehrlichkeit ?? ""
        };

        var dateiAuftrag = nachrichten.LastOrDefault(n => n.Rolle == "user");
        if (dateiAuftrag is { DateiAnzahl: > 0 })
            return await GeneriereDateiAsync(chat, dateiAuftrag, profil, zugang, model, parameter);

        // Internet-Recherche: Wenn die letzte Nutzernachricht das angefordert hat,
        // aktuelle Suchergebnisse als System-Prompt an die KI übergeben.
        string? systemPrompt = null;
        var bildUrls = new List<string>();
        var websucheVerwendet = false;
        var quellenAnzahl = 0;
        var quellenUrls = "";
        var letzteUserNachricht = nachrichten.LastOrDefault(n => n.Rolle == "user");
        var websucheKey = !string.IsNullOrWhiteSpace(einst.WebSucheApiKey)
            ? einst.WebSucheApiKey
            : Schluessel.Bereinigen(ClientWebSucheKey);
        if (letzteUserNachricht?.WebSuche == true && !string.IsNullOrWhiteSpace(websucheKey))
        {
            websucheVerwendet = true;
            try
            {
                var ergebnis = await WebSuche.SucheAsync(
                    websucheKey,
                    letzteUserNachricht.Inhalt,
                    einst.WebSucheTiefe,
                    einst.WebSucheThema,
                    einst.WebSucheProzent,
                    einst.WebSucheBilder,
                    einst.WebSucheZeitraum);

                bildUrls = ergebnis.Bilder;
                quellenAnzahl = ergebnis.Quellen;
                quellenUrls = string.Join("\n", ergebnis.QuellenUrls);

                systemPrompt =
                    "SYSTEM: Für diese Antwort wurde bereits eine Websuche durchgeführt. " +
                    "Die dabei gefundenen, aktuellen Informationen stehen unten im Abschnitt SUCHERGEBNISSE. " +
                    "Befolge diese Regeln strikt:\n" +
                    "1. Beantworte die Frage des Nutzers auf Basis der SUCHERGEBNISSE und nenne die Quellen (URL).\n" +
                    "2. Behaupte NIEMALS, dass du keinen Internetzugriff hast, nicht suchen kannst oder 'kein Websuche-Tool' besitzt – die Suche ist bereits gelaufen und du HAST die Ergebnisse.\n" +
                    "3. Falls die SUCHERGEBNISSE zur Frage nichts Passendes liefern, sage kurz und sachlich, dass keine relevanten Informationen gefunden wurden, und beantworte die Frage dann aus deinem Wissen. Philosophiere nicht über deine Fähigkeiten.\n\n" +
                    "SUCHERGEBNISSE:\n" + ergebnis.Text;

                if (bildUrls.Count > 0)
                {
                    systemPrompt += "\n\nHinweis: Passende Bilder zur Frage werden dem Nutzer bereits direkt unter deiner Antwort angezeigt.";
                }
            }
            catch (Exception ex)
            {
                systemPrompt = "(Die Websuche ist fehlgeschlagen: " + ex.Message + ") Beantworte die Frage trotzdem bestmöglich aus deinem Wissen.";
            }
        }

        // Eigener System-Prompt des Chats kommt vor die Websuche-Anweisungen.
        if (!string.IsNullOrWhiteSpace(chat.SystemPrompt))
        {
            systemPrompt = string.IsNullOrWhiteSpace(systemPrompt)
                ? chat.SystemPrompt
                : chat.SystemPrompt + "\n\n" + systemPrompt;
        }

        string antwort;
        var denkprozess = "";
        int tokensEin = 0, tokensAus = 0;
        var stoppuhr = System.Diagnostics.Stopwatch.StartNew();
        var geklappt = true;
        var fehlerArt = "";
        try
        {
            var ergebnis = await AiClient.SendeAsync(zugang.Anbieter, zugang.BaseUrl, zugang.ApiKey, model, verlauf, systemPrompt, parameter);
            antwort = ergebnis.Text;
            denkprozess = ergebnis.Denkprozess;
            tokensEin = ergebnis.TokensEin;
            tokensAus = ergebnis.TokensAus;
        }
        catch (Exception ex)
        {
            antwort = "⚠️ Fehler: " + ex.Message;
            geklappt = false;
            fehlerArt = ex.GetType().Name;
        }
        stoppuhr.Stop();
        _mitschrift.Festhalten(Benutzer, Modellmitschrift.DienstChat, zugang.Anbieter, model,
            tokensEin, tokensAus, stoppuhr.ElapsedMilliseconds, geklappt, fehlerArt);

        // Leere Antworten (Randfall der API) sichtbar machen statt nichts zu speichern.
        if (string.IsNullOrWhiteSpace(antwort))
            antwort = "⚠️ Die KI hat eine leere Antwort gesendet. Bitte sende deine Nachricht erneut.";

        _db.ChatNachrichten.Add(new ChatNachricht
        {
            ChatId = chat.Id,
            Rolle = "assistant",
            Inhalt = antwort,
            Bilder = bildUrls.Count > 0 ? string.Join("\n", bildUrls) : "",
            WebSucheVerwendet = websucheVerwendet,
            Quellen = quellenAnzahl,
            QuellenUrls = quellenUrls,
            Denkprozess = denkprozess ?? "",
            Modell = model,
            DenkAufwand = parameter.DenkAufwand,
            TokensEin = tokensEin,
            TokensAus = tokensAus,
            PreisEingabeProMillion = profil.PreisEingabeProMillion,
            PreisAusgabeProMillion = profil.PreisAusgabeProMillion,
            DauerMs = (int)Math.Min(int.MaxValue, stoppuhr.ElapsedMilliseconds)
        });
        await _db.SaveChangesAsync();

        return RedirectToPage(new { chatId = chat.Id });
    }

    public async Task<IActionResult> OnPostLoeschenNachrichtAsync()
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is null)
            return RedirectToPage();

        var nachricht = await _db.ChatNachrichten.FirstOrDefaultAsync(n => n.Id == NachrichtId && n.ChatId == ChatId);
        if (nachricht is not null)
        {
            if (nachricht.DateiId is int dateiId)
            {
                var datei = await _db.ChatDateien.FirstOrDefaultAsync(d => d.Id == dateiId && d.UserId == Benutzer);
                if (datei is not null)
                    _db.ChatDateien.Remove(datei);
            }
            _db.ChatNachrichten.Remove(nachricht);
            await _db.SaveChangesAsync();
        }

        return RedirectToPage(new { chatId = ChatId });
    }

    public async Task<IActionResult> OnPostAlsNotizSpeichernAsync()
    {
        var nachricht = await _db.ChatNachrichten
            .Include(n => n.Chat)
            .FirstOrDefaultAsync(n => n.Id == NachrichtId
                && n.ChatId == ChatId
                && n.Rolle == "assistant"
                && n.Chat!.UserId == Benutzer);

        if (nachricht is null)
            return NotFound();

        var text = nachricht.Inhalt.Trim();
        if (string.IsNullOrWhiteSpace(text))
            return RedirectToPage(new { chatId = ChatId });

        if (text.Length > 20000)
            text = text[..20000];

        var titel = text.Split('\n', 2)[0].Trim().TrimStart('#', ' ', '\t');
        if (titel.Length == 0)
            titel = "Notiz aus KI-Antwort";
        if (titel.Length > 100)
            titel = titel[..100];

        var inhalt = string.Join("<br>", text.Replace("\r", "")
            .Split('\n')
            .Select(zeile => WebUtility.HtmlEncode(zeile)));
        var notiz = new Notiz
        {
            Titel = titel,
            Inhalt = inhalt,
            Tags = "KI, Chat",
            UserId = Benutzer,
            Erstellt = DateTime.Now,
            Geaendert = DateTime.Now
        };
        _db.Notizen.Add(notiz);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Notizen/Bearbeiten", new { id = notiz.Id });
    }

    public async Task<IActionResult> OnPostLoeschenChatAsync()
    {
        var chat = await _db.Chats.Include(c => c.Nachrichten)
            .FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is not null)
        {
            var dateien = await _db.ChatDateien.Where(d => d.ChatId == chat.Id && d.UserId == Benutzer).ToListAsync();
            _db.ChatDateien.RemoveRange(dateien);
            _db.ChatNachrichten.RemoveRange(chat.Nachrichten);
            _db.Chats.Remove(chat);
            await _db.SaveChangesAsync();
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLoeschenOrdnerAsync()
    {
        var ordner = await _db.ChatOrdner.FirstOrDefaultAsync(o => o.Id == ZielOrdnerId && o.UserId == Benutzer);
        if (ordner is not null)
        {
            var chats = await _db.Chats.Where(c => c.OrdnerId == ordner.Id && c.UserId == Benutzer).ToListAsync();
            foreach (var c in chats)
                c.OrdnerId = null;

            _db.ChatOrdner.Remove(ordner);
            await _db.SaveChangesAsync();
        }

        return RedirectToPage();
    }

    /// <summary>Speichert nur die Chat-Parameter (ohne Nachricht zu senden).</summary>
    public async Task<IActionResult> OnPostParameterSpeichernAsync()
    {
        var einst = await HoleEinstellungenAsync();
        ParameterUebernehmen(einst);

        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == ChatId && c.UserId == Benutzer);
        if (chat is not null)
            chat.SystemPrompt = Kuerzen(SystemPrompt?.Trim() ?? "", 4000);

        await _db.SaveChangesAsync();
        return chat is null ? RedirectToPage() : RedirectToPage(new { chatId = chat.Id });
    }

    public async Task<IActionResult> OnGetDateiAsync(int id)
    {
        var datei = await _db.ChatDateien.FirstOrDefaultAsync(d => d.Id == id && d.UserId == Benutzer);
        if (datei is null || !datei.Fertig)
            return NotFound();

        return File(ChatDateiHelfer.AlsBytes(ChatDateiHelfer.GesamtText(datei), ChatDateiHelfer.Endung(datei)),
            ChatDateiHelfer.MimeTyp(ChatDateiHelfer.Endung(datei)), datei.Name);
    }

    private async Task<IActionResult> GeneriereDateiAsync(Chat chat, ChatNachricht auftrag, ApiProfil profil, KiZugang zugang, string model, AiParameter parameter)
    {
        var format = ChatDateiHelfer.FormatBereinigen(auftrag.DateiFormat);
        var endung = format == "txt" ? ".txt" : ".csv";
        var datei = new ChatDatei
        {
            ChatId = chat.Id,
            UserId = Benutzer,
            NachrichtId = auftrag.Id,
            Name = ChatDateiHelfer.DateiName(auftrag.Inhalt, endung),
            Format = format,
            ZielAnzahl = Math.Clamp(auftrag.DateiAnzahl, 1, ChatDateiHelfer.MaxEintraege)
        };
        _db.ChatDateien.Add(datei);
        await _db.SaveChangesAsync();

        var stoppuhr = System.Diagnostics.Stopwatch.StartNew();
        var tokensEin = 0;
        var tokensAus = 0;
        var roundParameter = new AiParameter
        {
            DenkAufwand = parameter.DenkAufwand,
            Temperatur = parameter.Temperatur,
            TopP = parameter.TopP,
            MaxTokens = Math.Clamp(Math.Max(parameter.MaxTokens, 8192), 8192, 64000),
            Ausfuehrlichkeit = parameter.Ausfuehrlichkeit
        };
        var schluessel = new HashSet<string>(StringComparer.Ordinal);
        var maxRunden = (int)Math.Ceiling(datei.ZielAnzahl / (double)ChatDateiHelfer.RundenGroesse) * 3;

        while (datei.Anzahl < datei.ZielAnzahl && datei.Fehlversuche < ChatDateiHelfer.MaxFehlversuche && datei.Runden < maxRunden)
        {
            var anzufordern = Math.Min(ChatDateiHelfer.RundenGroesse, datei.ZielAnzahl - datei.Anzahl);
            var rundenPrompt = ChatDateiHelfer.RundenPrompt(auftrag.Inhalt, anzufordern, datei.Anzahl, datei.ZielAnzahl,
                ChatDateiHelfer.VorhandeneEintraege(datei));
            var systemPrompt = ChatDateiHelfer.SystemPrompt(format, format == "csv" && string.IsNullOrWhiteSpace(datei.Kopf));
            if (!string.IsNullOrWhiteSpace(chat.SystemPrompt))
                systemPrompt = chat.SystemPrompt + "\n\n" + systemPrompt;

            datei.Runden++;
            // Jede Runde ist eine eigene Anfrage ans Modell und belegt den Rechenplatz –
            // deshalb bekommt auch jede Runde ihre eigene Zeile in der Mitschrift.
            var rundenUhr = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var ergebnis = await AiClient.SendeAsync(zugang.Anbieter, zugang.BaseUrl, zugang.ApiKey, model,
                    new[] { ("user", rundenPrompt) }, systemPrompt, roundParameter);
                tokensEin += ergebnis.TokensEin;
                tokensAus += ergebnis.TokensAus;
                _mitschrift.Festhalten(Benutzer, Modellmitschrift.DienstChatDatei, zugang.Anbieter, model,
                    ergebnis.TokensEin, ergebnis.TokensAus, rundenUhr.ElapsedMilliseconds);

                var ausgewertet = ChatDateiHelfer.ZeilenAuswerten(ergebnis.Text, format,
                    format == "csv" && string.IsNullOrWhiteSpace(datei.Kopf));
                if (!string.IsNullOrWhiteSpace(ausgewertet.Kopf))
                    datei.Kopf = ausgewertet.Kopf;

                var neu = 0;
                foreach (var zeile in ausgewertet.Zeilen)
                {
                    if (datei.Anzahl >= datei.ZielAnzahl)
                        break;
                    if (!schluessel.Add(zeile.Schluessel))
                        continue;

                    datei.Inhalt += (datei.Inhalt.Length > 0 ? "\n" : "") + zeile.Zeile;
                    datei.Anzahl++;
                    neu++;
                }

                if (neu == 0)
                {
                    datei.Fehlversuche++;
                    datei.LetzterFehler = "Die letzte KI-Runde enthielt keine neuen, auswertbaren Einträge.";
                }
                else
                {
                    datei.Fehlversuche = 0;
                    datei.LetzterFehler = "";
                }
            }
            catch (Exception ex)
            {
                datei.Fehlversuche++;
                datei.LetzterFehler = ex.Message;
                _mitschrift.Festhalten(Benutzer, Modellmitschrift.DienstChatDatei, zugang.Anbieter, model,
                    dauerMs: rundenUhr.ElapsedMilliseconds, erfolg: false, hinweis: ex.GetType().Name);
            }

            await _db.SaveChangesAsync();
        }

        datei.Fertig = true;
        await _db.SaveChangesAsync();
        stoppuhr.Stop();

        _db.ChatNachrichten.Add(new ChatNachricht
        {
            ChatId = chat.Id,
            Rolle = "assistant",
            Inhalt = ChatDateiHelfer.Zusammenfassung(datei),
            DateiId = datei.Id,
            Modell = model,
            DenkAufwand = parameter.DenkAufwand,
            TokensEin = tokensEin,
            TokensAus = tokensAus,
            PreisEingabeProMillion = profil.PreisEingabeProMillion,
            PreisAusgabeProMillion = profil.PreisAusgabeProMillion,
            DauerMs = (int)Math.Min(int.MaxValue, stoppuhr.ElapsedMilliseconds)
        });
        await _db.SaveChangesAsync();

        return RedirectToPage(new { chatId = chat.Id });
    }

    /// <summary>Gepostete Parameter geprüft in die Benutzereinstellungen übernehmen.</summary>
    private void ParameterUebernehmen(ApiEinstellungen einst)
    {
        einst.DenkAufwand = AiModellKatalog.DenkStufeBereinigen(DenkAufwand);
        einst.Temperatur = AiClient.ZahlLesen(Temperatur, 0, 2);
        einst.TopP = AiClient.ZahlLesen(TopP, 0, 1);
        einst.MaxTokens = AiModellKatalog.MaxTokensStufen.Contains(MaxTokens) ? MaxTokens : 4096;
        einst.Ausfuehrlichkeit = (Ausfuehrlichkeit is "low" or "medium" or "high") ? Ausfuehrlichkeit : "";
        einst.VerlaufLimit = AiModellKatalog.VerlaufStufen.Contains(VerlaufLimit) ? VerlaufLimit : 0;
    }

    private static List<string> BaueParameterChips(ApiEinstellungen einst)
    {
        var chips = new List<string>
        {
            "🧠 " + AiModellKatalog.DenkStufeName(einst.DenkAufwand),
            "📏 " + (einst.MaxTokens > 0 ? einst.MaxTokens : 4096) + " Tokens"
        };
        if (einst.Temperatur is not null)
            chips.Add("🌡️ " + AiClient.ZahlSchreiben(einst.Temperatur));
        if (einst.TopP is not null)
            chips.Add("🎯 Top-P " + AiClient.ZahlSchreiben(einst.TopP));
        if (!string.IsNullOrWhiteSpace(einst.Ausfuehrlichkeit))
            chips.Add("💬 " + einst.Ausfuehrlichkeit);
        if (einst.VerlaufLimit > 0)
            chips.Add("🕙 letzte " + einst.VerlaufLimit);
        return chips;
    }

    private static string Kuerzen(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>Kurze Meta-Zeile unter einer Antwort, z. B. „claude-sonnet-5-5 · 🧠 Hoch · 1.234 → 567 Tokens · 8,2 s“.</summary>
    public static string MetaZeile(ChatNachricht n)
    {
        var teile = new List<string>();
        if (!string.IsNullOrWhiteSpace(n.Modell))
            teile.Add(n.Modell);
        if (!string.IsNullOrWhiteSpace(n.DenkAufwand) && n.DenkAufwand != "aus")
            teile.Add("🧠 " + AiModellKatalog.DenkStufeName(n.DenkAufwand));
        if (n.TokensEin > 0 || n.TokensAus > 0)
            teile.Add($"{n.TokensEin:N0} → {n.TokensAus:N0} Tokens");
        if ((n.PreisEingabeProMillion > 0 || n.PreisAusgabeProMillion > 0) && (n.TokensEin > 0 || n.TokensAus > 0))
            teile.Add("≈ " + n.KostenSchaetzung.ToString("C4", System.Globalization.CultureInfo.GetCultureInfo("de-DE")));
        if (n.DauerMs > 0)
            teile.Add((n.DauerMs / 1000.0).ToString("0.0") + " s");
        return string.Join(" · ", teile);
    }

    public static IEnumerable<Uri> SichereQuellen(ChatNachricht nachricht)
        => nachricht.QuellenUrls.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(link => Uri.TryCreate(link, UriKind.Absolute, out var uri) ? uri : null)
            .Where(uri => uri is not null && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .Select(uri => uri!);

    private async Task LadeSeitenleisteAsync()
    {
        Ordner = await _db.ChatOrdner.Where(o => o.UserId == Benutzer).OrderBy(o => o.Name).ToListAsync();
        var chats = _db.Chats.Where(c => c.UserId == Benutzer);
        Suche = (Suche ?? "").Trim();
        if (Suche.Length > 120)
            Suche = Suche[..120];
        if (Suche.Length > 0)
            chats = chats.Where(c => c.Titel.Contains(Suche) || c.Nachrichten.Any(n => n.Inhalt.Contains(Suche)));
        Chats = await chats.OrderByDescending(c => c.Favorit)
            .ThenByDescending(c => c.Erstellt).ToListAsync();
    }

    private async Task<ApiEinstellungen> HoleEinstellungenAsync()
    {
        var einst = await _db.ApiEinstellungen.FirstOrDefaultAsync(e => e.UserId == Benutzer);
        if (einst is null)
        {
            einst = new ApiEinstellungen { UserId = Benutzer, Anbieter = "anthropic" };
            _db.ApiEinstellungen.Add(einst);
            await _db.SaveChangesAsync();
        }

        return einst;
    }
}
