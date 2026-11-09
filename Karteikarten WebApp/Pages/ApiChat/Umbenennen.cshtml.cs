using Karteikarten_WebApp.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages.ApiChat;

/// <summary>Einen bestehenden Chat umbenennen.</summary>
public class UmbenennenModel : PageModel
{
    private readonly AppDbContext _db;

    public UmbenennenModel(AppDbContext db) => _db = db;

    public int Id { get; set; }

    [BindProperty]
    public string Titel { get; set; } = "";

    private string Benutzer => User.Identity!.Name!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == id && c.UserId == Benutzer);
        if (chat is null)
            return RedirectToPage("/ApiChat/Index");

        Id = chat.Id;
        Titel = chat.Titel;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == id && c.UserId == Benutzer);
        if (chat is null)
            return RedirectToPage("/ApiChat/Index");

        if (!string.IsNullOrWhiteSpace(Titel))
        {
            var titel = Titel.Trim();
            chat.Titel = titel.Length <= 60 ? titel : titel[..60];
            await _db.SaveChangesAsync();
        }

        return RedirectToPage("/ApiChat/Index", new { chatId = chat.Id });
    }
}
