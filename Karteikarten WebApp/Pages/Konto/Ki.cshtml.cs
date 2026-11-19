using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Konto;

public sealed class KiModel(LibreChatOptionen optionen, LokaleKi lokal) : PageModel
{
    public bool Aktiv => optionen.Aktiv;
    public bool LokalesModell => lokal.DarfNutzen(User.Identity?.Name);
    public string ChatUrl => optionen.ChatUrl;

    public void OnGet() { }

    // Ohne eigene LibreChat-Instanz (z. B. localhost) wird die Server-Instanz unter ChatUrl geöffnet.
    public IActionResult OnGetOeffnen()
        => Redirect(new Uri(new Uri(optionen.ChatUrl), "oauth/openid").AbsoluteUri);
}
