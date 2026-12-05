using System.Security.Cryptography;
using System.Text;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Gastbesitz ist eine Browser-Capability, niemals eine angemeldete Identität.</summary>
public static class NotizZugriff
{
    public const string CookieName = "Notizen.Gastbesitz";
    private const string ItemName = "Notizen.GastbesitzHash";

    public static bool IstGast(HttpContext context) => context.User.Identity?.IsAuthenticated != true;

    // Ein Hash ist kein Besitznachweis: nur der zufällige Cookie-Rohwert ist die Capability.
    public static string GastHash(HttpContext context, bool anlegen = false)
    {
        if (context.Items[ItemName] is string vorhanden)
            return vorhanden;
        var token = context.Request.Cookies[CookieName];
        if (token is null || token.Length != 64 || !token.All(Uri.IsHexDigit))
        {
            if (!anlegen)
                return "";
            token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            context.Response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                Path = "/",
                MaxAge = TimeSpan.FromDays(90)
            });
        }
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        context.Items[ItemName] = hash;
        return hash;
    }

    public static IQueryable<Notiz> Eigene(AppDbContext db, HttpContext context)
    {
        if (!IstGast(context))
        {
            var name = context.User.Identity?.Name;
            return db.Notizen.Where(n => name != null && n.UserId == name && n.GastBesitzHash == "");
        }
        var hash = GastHash(context);
        return db.Notizen.Where(n => hash != "" && n.UserId == "" && n.GastBesitzHash == hash);
    }

    public static bool IstBesitzer(Notiz notiz, HttpContext context)
    {
        if (!IstGast(context))
            return notiz.GastBesitzHash == "" && notiz.UserId == context.User.Identity?.Name;
        var hash = GastHash(context);
        return hash != "" && notiz.UserId == "" && notiz.GastBesitzHash == hash;
    }

    /// <summary>
    /// Übernimmt nach Anmeldung oder Registrierung die Gastnotizen dieses Browsers ins Konto
    /// und löscht danach das Gast-Cookie. Gibt die Anzahl übernommener Notizen zurück.
    /// Der Besitznachweis ist derselbe wie beim Bearbeiten: das Cookie im Browser.
    /// </summary>
    public static async Task<int> GastnotizenUebernehmenAsync(AppDbContext db, HttpContext context, string benutzername)
    {
        var hash = GastHash(context);
        if (hash == "" || string.IsNullOrWhiteSpace(benutzername))
            return 0;

        var notizen = await db.Notizen
            .Where(n => n.UserId == "" && n.GastBesitzHash == hash)
            .ToListAsync();
        foreach (var notiz in notizen)
        {
            notiz.UserId = benutzername;
            notiz.GastBesitzHash = "";
            notiz.OrdnerId = null; // Gäste haben keine Ordner.
        }
        if (notizen.Count > 0)
            await db.SaveChangesAsync();

        context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
        context.Items.Remove(ItemName);
        return notizen.Count;
    }

    public static string UebernahmeMeldung(int anzahl) => anzahl == 1
        ? "📝 1 Gastnotiz aus diesem Browser wurde in dein Konto übernommen."
        : $"📝 {anzahl} Gastnotizen aus diesem Browser wurden in dein Konto übernommen.";

    public static void BesitzerSetzen(Notiz notiz, HttpContext context)
    {
        notiz.UserId = IstGast(context) ? "" : context.User.Identity!.Name!;
        notiz.GastBesitzHash = IstGast(context) ? GastHash(context, anlegen: true) : "";
    }
}
