using System.Text.RegularExpressions;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.Community;

/// <summary>Community-Chat mit Themenräumen (Kanälen), Antworten, Reaktionen, @Erwähnungen, Melden/Blockieren/Moderation.</summary>
public class IndexModel : PageModel
{
    private const int MaxLaenge = 1000;
    private static readonly Regex MentionRegex =
        new(@"(?<![\p{L}\p{N}_])@([\p{L}\p{N}_.\-]{1,40})", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly IConfiguration _konfiguration;

    public IndexModel(AppDbContext db, IConfiguration konfiguration)
    {
        _db = db;
        _konfiguration = konfiguration;
    }

    public record ReaktionInfo(string Emoji, int Anzahl, bool Selbst);

    public record AntwortInfo(int Id, bool Verfuegbar, string Autor, string Vorschau);

    /// <summary>Eine Chatzeile inkl. aufgelöstem Anzeigenamen.</summary>
    public record NachrichtZeile(int Id, int BenutzerId, string AnzeigeName, string Initial, int AvatarFarbe,
                                 string Inhalt, string ZeitText, bool Eigene, bool Verborgen, AntwortInfo? Antwort,
                                 List<ReaktionInfo> Reaktionen, HashSet<string> Erwaehnt, bool Gemeldet);

    public record KanalInfo(int Id, string Slug, string Name, string Beschreibung, int UngeleseneErwaehnungen);

    public List<NachrichtZeile> Nachrichten { get; set; } = new();
    public List<KanalInfo> Kanaele { get; set; } = new();
    public KanalInfo? AktuellerKanal { get; set; }
    public bool IstModerator { get; set; }
    public AntwortInfo? AntwortZiel { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Kanal { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? AntwortAuf { get; set; }

    [BindProperty]
    public string NeueNachricht { get; set; } = "";

    [BindProperty]
    public int NachrichtId { get; set; }

    [BindProperty]
    public string? Emoji { get; set; }

    [BindProperty]
    public string? Grund { get; set; }

    [BindProperty]
    public int BenutzerIdZiel { get; set; }

    [BindProperty]
    public string? KanalName { get; set; }

    [BindProperty]
    public string? KanalBeschreibung { get; set; }

    [TempData]
    public string? Meldung { get; set; }

    private string Benutzer => User.Identity!.Name!;

    private bool Moderator => CommunityRegeln.IstModerator(_konfiguration, Benutzer);

    private static string Anzeige(Benutzer? konto, string fallback) =>
        konto is not null && !string.IsNullOrWhiteSpace(konto.AnzeigeName) ? konto.AnzeigeName : fallback;

    private Task<List<string>> BlockierteAsync() =>
        _db.CommunityBlockierungen.Where(b => b.BlockiererId == Benutzer).Select(b => b.BlockierterId).ToListAsync();

    private async Task<CommunityKanal?> KanalLadenAsync(string? slug)
    {
        slug = string.IsNullOrWhiteSpace(slug) ? CommunityKanal.AllgemeinSlug : slug.Trim().ToLowerInvariant();
        return await _db.CommunityKanaele.FirstOrDefaultAsync(k => k.Slug == slug)
            ?? await _db.CommunityKanaele.FirstOrDefaultAsync(k => k.Slug == CommunityKanal.AllgemeinSlug)
            ?? await _db.CommunityKanaele.OrderBy(k => k.Id).FirstOrDefaultAsync();
    }

    /// <summary>Nachricht nur laden, wenn sie für den aktuellen Nutzer sichtbar ist (nicht verborgen, Autor nicht blockiert).</summary>
    private async Task<CommunityNachricht?> SichtbareNachrichtAsync(int id)
    {
        var blockiert = await BlockierteAsync();
        var moderator = Moderator;
        return await _db.CommunityNachrichten.FirstOrDefaultAsync(n =>
            n.Id == id && (moderator || !n.Verborgen) && !blockiert.Contains(n.UserId));
    }

    private IActionResult Zurueck(string? slug = null, int? antwortAuf = null) =>
        RedirectToPage(new { kanal = slug ?? Kanal, antwortAuf });

    public async Task OnGetAsync()
    {
        IstModerator = Moderator;
        var kanal = await KanalLadenAsync(Kanal);
        var blockiert = await BlockierteAsync();

        var alleKanaele = await _db.CommunityKanaele.AsNoTracking().OrderBy(k => k.Id).ToListAsync();
        var ungelesen = await (from e in _db.CommunityErwaehnungen
                               join n in _db.CommunityNachrichten on e.NachrichtId equals n.Id
                               where e.ErwaehntUserId == Benutzer && !e.Gelesen
                                     && (IstModerator || !n.Verborgen) && !blockiert.Contains(n.UserId)
                               group n by n.KanalId into g
                               select new { g.Key, Anzahl = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Anzahl);
        Kanaele = alleKanaele
            .Select(k => new KanalInfo(k.Id, k.Slug, k.Name, k.Beschreibung, ungelesen.GetValueOrDefault(k.Id)))
            .ToList();
        if (kanal is null)
            return;
        AktuellerKanal = Kanaele.First(k => k.Id == kanal.Id);
        Kanal = kanal.Slug;

        var letzte = await _db.CommunityNachrichten.AsNoTracking()
            .Where(n => n.KanalId == kanal.Id && (IstModerator || !n.Verborgen) && !blockiert.Contains(n.UserId))
            .OrderByDescending(n => n.Id)
            .Take(100)
            .ToListAsync();
        var ids = letzte.Select(n => n.Id).ToList();

        var konten = await _db.Benutzer.AsNoTracking().ToDictionaryAsync(b => b.Benutzername);
        var heute = DateTime.Now.Date;

        var reaktionen = (await _db.CommunityReaktionen.AsNoTracking()
                .Where(r => ids.Contains(r.NachrichtId)).ToListAsync())
            .ToLookup(r => r.NachrichtId);
        var erwaehnungen = (await _db.CommunityErwaehnungen.Where(e => ids.Contains(e.NachrichtId)).ToListAsync())
            .ToLookup(e => e.NachrichtId);
        var gemeldet = (await _db.CommunityBerichte.AsNoTracking()
            .Where(b => b.MelderId == Benutzer && ids.Contains(b.NachrichtId)).Select(b => b.NachrichtId).ToListAsync())
            .ToHashSet();

        // Eltern-Nachrichten: nur anzeigen, wenn sichtbar und im selben Kanal – sonst neutraler Hinweis.
        var elternIds = letzte.Where(n => n.AntwortAufId != null).Select(n => n.AntwortAufId!.Value).Distinct().ToList();
        var eltern = (await _db.CommunityNachrichten.AsNoTracking()
                .Where(n => elternIds.Contains(n.Id)).ToListAsync())
            .ToDictionary(n => n.Id);

        Nachrichten = letzte.OrderBy(n => n.Id).Select(n =>
        {
            konten.TryGetValue(n.UserId, out var konto);
            var anzeige = Anzeige(konto, n.UserId);

            AntwortInfo? antwort = null;
            if (n.AntwortAufId is int pid)
            {
                if (eltern.TryGetValue(pid, out var p) && p.KanalId == n.KanalId
                    && (IstModerator || !p.Verborgen) && !blockiert.Contains(p.UserId))
                {
                    konten.TryGetValue(p.UserId, out var pk);
                    antwort = new AntwortInfo(pid, true, Anzeige(pk, p.UserId),
                        p.Inhalt.Length > 80 ? p.Inhalt[..80] + "…" : p.Inhalt);
                }
                else
                {
                    antwort = new AntwortInfo(pid, false, "", "");
                }
            }

            return new NachrichtZeile(
                n.Id,
                konto?.Id ?? 0,
                anzeige,
                anzeige.Length > 0 ? anzeige[..1].ToUpper() : "?",
                AvatarFarbeFuer(n.UserId),
                n.Inhalt,
                n.Erstellt.Date == heute ? n.Erstellt.ToString("HH:mm") : n.Erstellt.ToString("dd.MM. HH:mm"),
                n.UserId == Benutzer,
                n.Verborgen,
                antwort,
                CommunityRegeln.ErlaubteReaktionen
                    .Select(e => new ReaktionInfo(e, reaktionen[n.Id].Count(r => r.Emoji == e),
                        reaktionen[n.Id].Any(r => r.Emoji == e && r.UserId == Benutzer)))
                    .ToList(),
                erwaehnungen[n.Id].Select(e => e.Token).ToHashSet(StringComparer.OrdinalIgnoreCase),
                gemeldet.Contains(n.Id));
        }).ToList();

        if (AntwortAuf is int ziel)
        {
            var z = Nachrichten.FirstOrDefault(n => n.Id == ziel);
            if (z is not null)
                AntwortZiel = new AntwortInfo(z.Id, true, z.AnzeigeName,
                    z.Inhalt.Length > 80 ? z.Inhalt[..80] + "…" : z.Inhalt);
        }

        // Angezeigte Erwähnungen gelten als gelesen.
        var offen = await _db.CommunityErwaehnungen
            .Where(e => e.ErwaehntUserId == Benutzer && !e.Gelesen && ids.Contains(e.NachrichtId)).ToListAsync();
        if (offen.Count > 0)
        {
            offen.ForEach(e => e.Gelesen = true);
            await _db.SaveChangesAsync();
        }
    }

    public async Task<IActionResult> OnPostSendenAsync()
    {
        var kanal = await KanalLadenAsync(Kanal);
        if (kanal is null)
            return Zurueck();

        var text = NeueNachricht?.Trim() ?? "";
        if (text.Length == 0)
            return Zurueck(kanal.Slug);
        if (text.Length > MaxLaenge)
            text = text[..MaxLaenge];

        int? elternId = null;
        if (AntwortAuf is int pid)
        {
            var eltern = await SichtbareNachrichtAsync(pid);
            if (eltern is null || eltern.KanalId != kanal.Id)
            {
                Meldung = "Auf diese Nachricht kann nicht geantwortet werden.";
                return Zurueck(kanal.Slug);
            }
            elternId = eltern.Id;
        }

        var nachricht = new CommunityNachricht
        {
            UserId = Benutzer,
            Inhalt = text,
            Erstellt = DateTime.Now,
            KanalId = kanal.Id,
            AntwortAufId = elternId
        };
        _db.CommunityNachrichten.Add(nachricht);
        await _db.SaveChangesAsync();

        await ErwaehnungenSpeichernAsync(nachricht);
        return Zurueck(kanal.Slug);
    }

    /// <summary>
    /// Erwähnt wird über den öffentlichen Anzeigenamen (Leerzeichen → „_“). Nur eindeutige Treffer;
    /// wer den Autor blockiert hat, wird nicht benachrichtigt. Unbekannte/mehrdeutige Namen bleiben Klartext.
    /// </summary>
    private async Task ErwaehnungenSpeichernAsync(CommunityNachricht nachricht)
    {
        var tokens = MentionRegex.Matches(nachricht.Inhalt)
            .Select(m => m.Groups[1].Value.TrimEnd('.', '-'))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
        if (tokens.Count == 0)
            return;

        var konten = await _db.Benutzer.AsNoTracking().ToListAsync();
        var blockierer = (await _db.CommunityBlockierungen.Where(b => b.BlockierterId == nachricht.UserId)
            .Select(b => b.BlockiererId).ToListAsync()).ToHashSet();

        foreach (var token in tokens)
        {
            var treffer = konten
                .Where(k => string.Equals(CommunityRegeln.MentionToken(Anzeige(k, k.Benutzername)), token,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (treffer.Count != 1)
                continue;
            var ziel = treffer[0];
            if (ziel.Benutzername == nachricht.UserId || blockierer.Contains(ziel.Benutzername))
                continue;
            _db.CommunityErwaehnungen.Add(new CommunityErwaehnung
            {
                NachrichtId = nachricht.Id,
                ErwaehntUserId = ziel.Benutzername,
                Token = token
            });
        }
        await _db.SaveChangesAsync();
    }

    /// <summary>Nur die eigene Nachricht darf gelöscht werden.</summary>
    public async Task<IActionResult> OnPostLoeschenAsync()
    {
        var nachricht = await _db.CommunityNachrichten
            .FirstOrDefaultAsync(n => n.Id == NachrichtId && n.UserId == Benutzer);

        if (nachricht is not null)
        {
            _db.CommunityReaktionen.RemoveRange(_db.CommunityReaktionen.Where(r => r.NachrichtId == nachricht.Id));
            _db.CommunityErwaehnungen.RemoveRange(_db.CommunityErwaehnungen.Where(e => e.NachrichtId == nachricht.Id));
            _db.CommunityBerichte.RemoveRange(_db.CommunityBerichte.Where(b => b.NachrichtId == nachricht.Id));
            foreach (var antwort in await _db.CommunityNachrichten.Where(n => n.AntwortAufId == nachricht.Id).ToListAsync())
                antwort.AntwortAufId = null;
            _db.CommunityNachrichten.Remove(nachricht);
            await _db.SaveChangesAsync();
        }

        return Zurueck();
    }

    /// <summary>Reaktion je Nutzer und Emoji ein-/ausschalten.</summary>
    public async Task<IActionResult> OnPostReagierenAsync()
    {
        var nachricht = await SichtbareNachrichtAsync(NachrichtId);
        if (nachricht is null || Emoji is null || !CommunityRegeln.ErlaubteReaktionen.Contains(Emoji))
            return Zurueck();

        var vorhanden = await _db.CommunityReaktionen
            .FirstOrDefaultAsync(r => r.NachrichtId == nachricht.Id && r.UserId == Benutzer && r.Emoji == Emoji);
        if (vorhanden is not null)
            _db.CommunityReaktionen.Remove(vorhanden);
        else
            _db.CommunityReaktionen.Add(new CommunityReaktion { NachrichtId = nachricht.Id, UserId = Benutzer, Emoji = Emoji });

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Parallele Anfrage (Unique-Index) – Ergebnis ist bereits konsistent.
        }
        return await KanalZurueckAsync(nachricht);
    }

    private async Task<IActionResult> KanalZurueckAsync(CommunityNachricht nachricht)
    {
        var slug = await _db.CommunityKanaele.Where(k => k.Id == nachricht.KanalId).Select(k => k.Slug).FirstOrDefaultAsync();
        return Zurueck(slug);
    }

    public async Task<IActionResult> OnPostMeldenAsync()
    {
        var nachricht = await SichtbareNachrichtAsync(NachrichtId);
        if (nachricht is null || nachricht.UserId == Benutzer)
            return Zurueck();

        var grund = (Grund ?? "").Trim();
        if (grund.Length > 300)
            grund = grund[..300];

        if (!await _db.CommunityBerichte.AnyAsync(b => b.NachrichtId == nachricht.Id && b.MelderId == Benutzer))
        {
            _db.CommunityBerichte.Add(new CommunityBericht { NachrichtId = nachricht.Id, MelderId = Benutzer, Grund = grund });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Bereits gemeldet (Unique-Index).
            }
        }
        Meldung = "Danke, die Nachricht wurde der Moderation gemeldet.";
        return await KanalZurueckAsync(nachricht);
    }

    public async Task<IActionResult> OnPostBlockierenAsync()
    {
        var ziel = await _db.Benutzer.AsNoTracking().FirstOrDefaultAsync(b => b.Id == BenutzerIdZiel);
        if (ziel is not null && ziel.Benutzername != Benutzer
            && !await _db.CommunityBlockierungen.AnyAsync(b => b.BlockiererId == Benutzer && b.BlockierterId == ziel.Benutzername))
        {
            _db.CommunityBlockierungen.Add(new CommunityBlockierung { BlockiererId = Benutzer, BlockierterId = ziel.Benutzername });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Bereits blockiert.
            }
            Meldung = "Nutzer blockiert. Seine Nachrichten werden dir nicht mehr angezeigt.";
        }
        return Zurueck();
    }

    public async Task<IActionResult> OnPostVerbergenAsync() => await SichtbarkeitAendernAsync(true);

    public async Task<IActionResult> OnPostWiederherstellenAsync() => await SichtbarkeitAendernAsync(false);

    private async Task<IActionResult> SichtbarkeitAendernAsync(bool verbergen)
    {
        if (!Moderator)
            return Forbid();

        var nachricht = await _db.CommunityNachrichten.FirstOrDefaultAsync(n => n.Id == NachrichtId);
        if (nachricht is null)
            return Zurueck();

        nachricht.Verborgen = verbergen;
        nachricht.VerborgenVon = verbergen ? Benutzer : null;
        nachricht.VerborgenAm = verbergen ? DateTime.Now : null;
        await _db.SaveChangesAsync();
        return await KanalZurueckAsync(nachricht);
    }

    public async Task<IActionResult> OnPostKanalAnlegenAsync()
    {
        if (!Moderator)
            return Forbid();

        var name = (KanalName ?? "").Trim();
        if (name.Length < 2 || name.Length > 40)
        {
            Meldung = "Der Kanalname braucht 2 bis 40 Zeichen.";
            return Zurueck();
        }

        var slug = SlugFuer(name);
        if (slug.Length == 0 || await _db.CommunityKanaele.AnyAsync(k => k.Slug == slug))
        {
            Meldung = "Dieser Kanal existiert bereits oder der Name ist ungültig.";
            return Zurueck();
        }

        var beschreibung = (KanalBeschreibung ?? "").Trim();
        _db.CommunityKanaele.Add(new CommunityKanal
        {
            Slug = slug,
            Name = name,
            Beschreibung = beschreibung.Length > 120 ? beschreibung[..120] : beschreibung,
            ErstelltVon = Benutzer
        });
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            Meldung = "Dieser Kanal existiert bereits.";
            return Zurueck();
        }
        return Zurueck(slug);
    }

    private static string SlugFuer(string name)
    {
        var s = name.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        s = Regex.Replace(s, @"[^a-z0-9]+", "-").Trim('-');
        return s.Length > 40 ? s[..40].Trim('-') : s;
    }

    /// <summary>Stabile Avatar-Farbe pro Konto (0–5), damit jeder Nutzer seine Farbe behält.</summary>
    public static int AvatarFarbeFuer(string benutzername) =>
        Math.Abs(benutzername.Sum(c => (int)c)) % 6;

    /// <summary>Hebt gespeicherte Erwähnungen im (HTML-kodierten) Text hervor.</summary>
    public static string MitErwaehnungen(string inhalt, HashSet<string> erwaehnt, System.Text.Encodings.Web.HtmlEncoder enc)
    {
        var sb = new System.Text.StringBuilder();
        var pos = 0;
        foreach (Match m in MentionRegex.Matches(inhalt))
        {
            var token = m.Groups[1].Value.TrimEnd('.', '-');
            if (!erwaehnt.Contains(token))
                continue;
            sb.Append(enc.Encode(inhalt[pos..m.Index]));
            sb.Append("<span class=\"badge bg-primary-subtle text-primary-emphasis\">@").Append(enc.Encode(token)).Append("</span>");
            pos = m.Index + 1 + token.Length;
        }
        sb.Append(enc.Encode(inhalt[pos..]));
        return sb.ToString();
    }
}
