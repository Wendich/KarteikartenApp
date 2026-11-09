using System.Text.Json;
using Microsoft.AspNetCore.Html;

namespace Karteikarten_WebApp.Services;

/// <summary>Erzeugt ein JSON-LD-Script-Tag für Suchmaschinen (Zeichen wie &lt; werden im JSON maskiert).</summary>
public static class StrukturierteDaten
{
    public static IHtmlContent Skript(object daten)
        => new HtmlString("<script type=\"application/ld+json\">" + JsonSerializer.Serialize(daten) + "</script>");
}
