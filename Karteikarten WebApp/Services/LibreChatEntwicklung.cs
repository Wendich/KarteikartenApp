using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Website-Entwicklung über LibreChat und die PC-Brücke (nur für die Konten in <see cref="Konten"/>).
/// Die Arbeitsanweisung steht nicht mehr als „Anweisungen“ in den LibreChat-Vorgaben (dort tauchte sie in jedem
/// neuen Chat im Einstellungsfeld auf), sondern wird hier unsichtbar vorangestellt – aber nur, wenn der Chat die
/// Werkzeuge der PC-Brücke mitschickt. Quelle: deploy/librechat/arbeitsprompt-website-entwicklung.txt (eingebettet).
/// </summary>
public static class LibreChatEntwicklung
{
    /// <summary>Wie ENTWICKLER in deploy/librechat/drei_modelle_aktivieren.py.</summary>
    public static readonly string[] Konten = ["test", "adm"];

    public const string Ordner = "~/bh-entwicklung";

    /// <summary>LibreChat benennt MCP-Werkzeuge „&lt;werkzeug&gt;_mcp_&lt;server&gt;“.</summary>
    public const string BrueckenWerkzeugEndung = "_mcp_pc-bruecke";

    public static bool IstEntwickler(string? benutzername)
        => benutzername is not null && Konten.Contains(benutzername, StringComparer.OrdinalIgnoreCase);

    public static string Arbeitsanweisung { get; } = Laden();

    private static string Laden()
    {
        using var strom = typeof(LibreChatEntwicklung).Assembly.GetManifestResourceStream("arbeitsprompt-website-entwicklung.txt")
            ?? throw new InvalidOperationException("Arbeitsanweisung für die Website-Entwicklung fehlt im Programm.");
        using var leser = new StreamReader(strom);
        return leser.ReadToEnd().Trim();
    }

    /// <summary>Stellt die Anweisung als Systemnachricht voran, wenn Brücken-Werkzeuge in der Anfrage sind und sie
    /// nicht schon enthalten ist (ältere Chats tragen sie noch als „Anweisungen“). true, wenn etwas geändert wurde.</summary>
    public static bool AnweisungEinfuegen(JsonObject anfrage, string anweisung)
    {
        if (anfrage["messages"] is not JsonArray nachrichten || anfrage["tools"] is not JsonArray werkzeuge
            || anweisung.Length == 0)
            return false;
        var mitBruecke = werkzeuge.Any(w => w is JsonObject o && o["function"]?["name"] is JsonValue name
            && name.TryGetValue<string>(out var n) && n.EndsWith(BrueckenWerkzeugEndung, StringComparison.Ordinal));
        if (!mitBruecke)
            return false;
        var kennung = anweisung[..Math.Min(60, anweisung.Length)];
        foreach (var eintrag in nachrichten)
        {
            if (eintrag is JsonObject n && n["role"]?.GetValue<string>() is "system" or "developer"
                && Texte(n["content"]).Any(t => t.Contains(kennung, StringComparison.Ordinal)))
                return false;
        }
        nachrichten.Insert(0, new JsonObject { ["role"] = "system", ["content"] = anweisung });
        return true;
    }

    private static IEnumerable<string> Texte(JsonNode? inhalt) => inhalt switch
    {
        JsonValue v when v.TryGetValue<string>(out var t) => [t],
        JsonArray teile => teile.Select(x => x?["text"] is JsonValue v && v.TryGetValue<string>(out var t) ? t : "")
            .Where(t => t.Length > 0),
        _ => []
    };
}
