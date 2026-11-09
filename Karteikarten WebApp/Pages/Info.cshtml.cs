using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages;

[AllowAnonymous]
public sealed class InfoModel : PageModel
{
    public void OnGet()
    {
    }
}
