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

    public IActionResult OnGetOeffnen()
        => optionen.Aktiv
            ? Redirect(new Uri(new Uri(optionen.ChatUrl), "oauth/openid").AbsoluteUri)
            : RedirectToPage("/ApiChat/Index");
}
