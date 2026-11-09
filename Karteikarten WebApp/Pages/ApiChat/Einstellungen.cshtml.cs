using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.ApiChat;

public class EinstellungenModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly LokaleKi _lokal;

    public EinstellungenModel(AppDbContext db, LokaleKi lokal)
    {
        _db = db;
        _lokal = lokal;
    }

    /// <summary>true, wenn dieses Konto das selbst gehostete Modell wählen darf.</summary>
    public bool DarfLokal => _lokal.DarfNutzen(User.Identity?.Name);

    /// <summary>Adresse des eigenen Modells – nur zur Anzeige, nicht änderbar.</summary>
    public string LokalBaseUrl => _lokal.BaseUrl;

    /// <summary>Vorschlag für das Modellfeld beim eigenen Modell.</summary>
    public string LokalModell => _lokal.StandardModell;

    [BindProperty]
    public ApiProfil Profil { get; set; } = new();

    public List<ApiProfil> Profile { get; set; } = new();

    public string? Erfolg { get; set; }

    /// <summary>true = Schlüssel wird in der Datenbank des Servers gespeichert (Standard: aus, nur im Browser).</summary>
    [BindProperty] public bool KeyAufServer { get; set; }
    [BindProperty] public bool WebSucheKeyAufServer { get; set; }

    [BindProperty(SupportsGet = true)] public bool KeyFehlt { get; set; }
    [BindProperty(SupportsGet = true)] public int? Neu { get; set; }

    [BindProperty] public string WebSucheApiKey { get; set; } = "";
    [BindProperty] public string WebSucheAnbieter { get; set; } = "tavily";
    [BindProperty] public string WebSucheTiefe { get; set; } = "basic";
    [BindProperty] public string WebSucheThema { get; set; } = "general";
    [BindProperty] public int WebSucheProzent { get; set; } = 100;
    [BindProperty] public string WebSucheZeitraum { get; set; } = "";
    [BindProperty] public bool WebSucheBilder { get; set; }

    private string Benutzer => User.Identity!.Name!;

    public async Task OnGetAsync(int? bearbeiten)
    {
        Profile = await LadeProfileAsync();

        var einstellungen = await HoleEinstellungenAsync();
        // Der gespeicherte Schlüssel wird nie wieder an den Browser ausgeliefert.
        WebSucheKeyAufServer = !string.IsNullOrWhiteSpace(einstellungen.WebSucheApiKey);
        WebSucheAnbieter = einstellungen.WebSucheAnbieter;
        WebSucheTiefe = einstellungen.WebSucheTiefe;
        WebSucheThema = einstellungen.WebSucheThema;
        WebSucheProzent = einstellungen.WebSucheProzent;
        WebSucheZeitraum = einstellungen.WebSucheZeitraum;
        WebSucheBilder = einstellungen.WebSucheBilder;

        if (bearbeiten is not null)
        {
            var p = Profile.FirstOrDefault(x => x.Id == bearbeiten);
            if (p is not null)
            {
                Profil = p;
                KeyAufServer = !string.IsNullOrWhiteSpace(p.ApiKey);
            }
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Profil.UserId = Benutzer;
        // Nur bekannte Anbieter zulassen. Das eigene Modell zusätzlich nur für
        // freigeschaltete Konten – die Prüfung darf nicht in der Oberfläche
        // allein stattfinden, ein Formular lässt sich von Hand abschicken.
        Profil.Anbieter = Profil.Anbieter switch
        {
            "anthropic" => "anthropic",
            LokaleKi.Kennung when DarfLokal => LokaleKi.Kennung,
            _ => "openai"
        };
        Profil.Name = (Profil.Name ?? "").Trim();
        Profil.ApiKey = Schluessel.Bereinigen(Profil.ApiKey);
        Profil.Model = (Profil.Model ?? "").Trim();
        Profil.BaseUrl = (Profil.BaseUrl ?? "").Trim();

        if (LokaleKi.IstLokal(Profil.Anbieter))
        {
            // Adresse und Schlüssel kommen beim eigenen Modell immer vom Server.
            // Was im Formular stand, wird verworfen.
            Profil.BaseUrl = _lokal.BaseUrl;
            Profil.ApiKey = "";
            KeyAufServer = false;
            Profil.PreisEingabeProMillion = 0;
            Profil.PreisAusgabeProMillion = 0;
        }

        Profil.PreisEingabeProMillion = double.IsFinite(Profil.PreisEingabeProMillion)
            ? Math.Clamp(Profil.PreisEingabeProMillion, 0, 100000)
            : 0;
        Profil.PreisAusgabeProMillion = double.IsFinite(Profil.PreisAusgabeProMillion)
            ? Math.Clamp(Profil.PreisAusgabeProMillion, 0, 100000)
            : 0;

        if (string.IsNullOrEmpty(Profil.Name))
            Profil.Name = Profil.Model;

        if (Profil.Id > 0)
        {
            var vorhanden = await _db.ApiProfile.FirstOrDefaultAsync(p => p.Id == Profil.Id && p.UserId == Benutzer);
            if (vorhanden is null)
                return NotFound();

            vorhanden.Name = Profil.Name;
            vorhanden.Anbieter = Profil.Anbieter;
            vorhanden.Model = Profil.Model;
            vorhanden.BaseUrl = Profil.BaseUrl;
            vorhanden.PreisEingabeProMillion = Profil.PreisEingabeProMillion;
            vorhanden.PreisAusgabeProMillion = Profil.PreisAusgabeProMillion;
            if (!KeyAufServer)
                vorhanden.ApiKey = "";
            // Leeren Key beim Bearbeiten beibehalten (Feld wird nicht angezeigt).
            else if (!string.IsNullOrEmpty(Profil.ApiKey))
                vorhanden.ApiKey = Profil.ApiKey;
        }
        else
        {
            if (!KeyAufServer)
                Profil.ApiKey = "";
            _db.ApiProfile.Add(Profil);
        }

        await _db.SaveChangesAsync();

        return RedirectToPage(new { neu = Profil.Id });
    }

    public async Task<IActionResult> OnPostLoeschenAsync(int id)
    {
        var p = await _db.ApiProfile.FirstOrDefaultAsync(x => x.Id == id && x.UserId == Benutzer);
        if (p is not null)
        {
            _db.ApiProfile.Remove(p);
            await _db.SaveChangesAsync();
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostWebSucheAsync()
    {
        var einstellungen = await HoleEinstellungenAsync();
        var neuerKey = Schluessel.Bereinigen(WebSucheApiKey);
        if (!WebSucheKeyAufServer)
            einstellungen.WebSucheApiKey = "";
        else if (neuerKey.Length > 0)
            einstellungen.WebSucheApiKey = neuerKey;
        einstellungen.WebSucheAnbieter = string.IsNullOrWhiteSpace(WebSucheAnbieter) ? "tavily" : WebSucheAnbieter.Trim();
        einstellungen.WebSucheTiefe = WebSucheTiefe == "advanced" ? "advanced" : "basic";
        einstellungen.WebSucheThema = WebSucheThema == "news" ? "news" : "general";
        einstellungen.WebSucheProzent = Math.Clamp(WebSucheProzent, 50, 250);
        einstellungen.WebSucheZeitraum = WebSucheZeitraum ?? "";
        einstellungen.WebSucheBilder = WebSucheBilder;
        await _db.SaveChangesAsync();

        return RedirectToPage();
    }

    private async Task<List<ApiProfil>> LadeProfileAsync()
        => await _db.ApiProfile.Where(p => p.UserId == Benutzer).OrderBy(p => p.Name).ToListAsync();

    private async Task<ApiEinstellungen> HoleEinstellungenAsync()
    {
        var einstellungen = await _db.ApiEinstellungen.FirstOrDefaultAsync(e => e.UserId == Benutzer);
        if (einstellungen is null)
        {
            einstellungen = new ApiEinstellungen { UserId = Benutzer, Anbieter = "openai", WebSucheAnbieter = "tavily" };
            _db.ApiEinstellungen.Add(einstellungen);
            await _db.SaveChangesAsync();
        }

        return einstellungen;
    }
}
