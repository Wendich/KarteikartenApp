using Karteikarten_WebApp.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Karten;

/// <summary>Eigener Reiter: öffentliche Karteikarten-Stapel aller Nutzer, nach Kategorien aufklappbar und durchsuchbar.</summary>
[AllowAnonymous]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("api")]
public class OeffentlichModel : PageModel
{
    public OeffentlichModel(AppDbContext db) => Liste = new(db);

    public Notizen.OeffentlichModel Liste { get; }

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    public async Task OnGetAsync()
    {
        Liste.Q = Q;
        await Liste.LadenAsync(notizenLaden: false);
        Q = Liste.Q;
    }
}
