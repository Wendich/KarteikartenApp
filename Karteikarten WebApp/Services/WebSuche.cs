using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Karteikarten_WebApp.Services;

/// <summary>Ergebnis einer Websuche: formatierter Kontext + gefundene Bild-URLs.</summary>
public class WebSucheErgebnis
{
    public string Text { get; set; } = "";
    public List<string> Bilder { get; set; } = new();
    public int Quellen { get; set; }
    public List<string> QuellenUrls { get; set; } = new();
}

/// <summary>
/// Websuche (Internet-Recherche) für den AI-Chat.
/// Nutzt die Tavily Search API (https://tavily.com). Ein kostenloses
/// Kontingent ist nach kostenloser Registrierung verfügbar.
/// </summary>
public static class WebSuche
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>
    /// Führt eine Websuche aus und liefert die Treffer (Titel, URL, Inhalt),
    /// eine zusammengefasste Antwort sowie optional Bild-URLs zurück.
    /// </summary>
    public static async Task<WebSucheErgebnis> SucheAsync(
        string apiKey,
        string anfrage,
        string suchTiefe,
        string thema,
        int prozent,
        bool bilder,
        string zeitraum)
    {
        var depth = suchTiefe == "advanced" ? "advanced" : "basic";
        var topic = thema == "news" ? "news" : "general";

        // Intensität (50–250 %) in Trefferanzahl umrechnen: Basis 8 Seiten.
        var maxErgebnisse = Math.Clamp((int)Math.Round(8.0 * prozent / 100.0), 1, 20);

        var body = new Dictionary<string, object?>
        {
            ["api_key"] = apiKey,
            ["query"] = anfrage,
            ["max_results"] = maxErgebnisse,
            ["search_depth"] = depth,
            ["topic"] = topic,
            ["include_answer"] = depth,
            ["include_images"] = bilder
        };

        if (bilder)
            body["include_image_descriptions"] = true;

        if (topic == "news" && !string.IsNullOrWhiteSpace(zeitraum))
            body["time_range"] = zeitraum;

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.tavily.com/search");
        request.Content = JsonContent.Create(body);

        using var response = await Http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new Exception($"Websuche-Fehler ({(int)response.StatusCode}): {text}");

        using var json = JsonDocument.Parse(text);
        var sb = new StringBuilder();
        var bildListe = new List<string>();
        var quellenUrls = new List<string>();
        var quellenAnzahl = 0;

        if (json.RootElement.TryGetProperty("answer", out var antwort) && !string.IsNullOrWhiteSpace(antwort.GetString()))
        {
            sb.AppendLine("## Zusammenfassung");
            sb.AppendLine(antwort.GetString());
            sb.AppendLine();
        }

        if (json.RootElement.TryGetProperty("results", out var ergebnisse))
        {
            sb.AppendLine("## Quellen");
            foreach (var r in ergebnisse.EnumerateArray())
            {
                quellenAnzahl++;
                var titel = r.TryGetProperty("title", out var t) ? t.GetString() : "";
                var link = r.TryGetProperty("url", out var u) ? u.GetString() : "";
                var inhalt = r.TryGetProperty("content", out var c) ? c.GetString() : "";
                if (Uri.TryCreate(link, UriKind.Absolute, out var uri)
                    && uri.Scheme is "http" or "https")
                    quellenUrls.Add(uri.ToString());

                sb.AppendLine($"- {titel}");
                if (!string.IsNullOrWhiteSpace(link))
                    sb.AppendLine($"  {link}");
                if (!string.IsNullOrWhiteSpace(inhalt))
                    sb.AppendLine($"  {inhalt}");
            }
        }

        // Bildersuche: gefundene Bild-URLs einsammeln.
        if (bilder && json.RootElement.TryGetProperty("images", out var bilderArr))
        {
            foreach (var b in bilderArr.EnumerateArray())
            {
                var url = b.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (!string.IsNullOrWhiteSpace(url))
                    bildListe.Add(url);
            }
        }

        return new WebSucheErgebnis
        {
            Text = sb.ToString(),
            Bilder = bildListe,
            Quellen = quellenAnzahl,
            QuellenUrls = quellenUrls.Distinct(StringComparer.Ordinal).ToList()
        };
    }
}
