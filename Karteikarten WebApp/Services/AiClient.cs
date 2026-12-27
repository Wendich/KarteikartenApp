using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Einstellbare Parameter für eine Chat-Anfrage. Nicht jeder Anbieter bzw. jedes
/// Modell unterstützt jeden Parameter – <see cref="AiClient"/> schickt nur das mit,
/// was das gewählte Modell auch versteht, damit keine API-Fehler entstehen.
/// </summary>
public sealed class AiParameter
{
    /// <summary>Denkaufwand: aus, minimal, niedrig, mittel, hoch, maximal.</summary>
    public string DenkAufwand { get; set; } = "aus";

    /// <summary>Temperatur (0–2). null = Standard des Anbieters.</summary>
    public double? Temperatur { get; set; }

    /// <summary>Top-P (0–1). null = Standard des Anbieters.</summary>
    public double? TopP { get; set; }

    /// <summary>Maximale Länge der sichtbaren Antwort (Tokens). Denk-Tokens kommen obendrauf.</summary>
    public int MaxTokens { get; set; } = 4096;

    /// <summary>Ausführlichkeit für GPT-5-Modelle: "", low, medium, high.</summary>
    public string Ausfuehrlichkeit { get; set; } = "";

    /// <summary>Nur eigenes Modell: Die Antwort muss genau in dieses JSON-Schema passen, etwas anderes kann das Modell dann nicht schreiben.</summary>
    public JsonElement? JsonSchema { get; set; }

    /// <summary>Nur OpenAI-artige und eigene Modelle: hört auf zu warten und bricht eine laufende Antwort ab.</summary>
    public CancellationToken Abbruch { get; set; }
}

/// <summary>Antwort der KI inkl. Denkprozess und Token-Verbrauch.</summary>
public sealed record AiAntwort(string Text, string Denkprozess, int TokensEin, int TokensAus);

/// <summary>
/// Chat-Client für OpenAI-kompatible Dienste und für Anthropic/Claude.
/// Der Aufruf wählt je nach "anbieter" das passende Format.
/// </summary>
public static class AiClient
{
    // Mit hohem Denkaufwand kann eine Antwort mehrere Minuten dauern.
    // Standardmäßig sind Ziele im eigenen Netz (localhost, 192.168.x.x, 10.x.x.x ...) gesperrt,
    // damit Nutzer den Server nicht als Sprungbrett (SSRF) missbrauchen können.
    // Für lokale Modelle (LM Studio, Ollama) per Konfiguration freischaltbar.
    public static bool PrivateZieleErlaubt { get; set; }

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectCallback = async (kontext, abbruch) =>
        {
            var adressen = await System.Net.Dns.GetHostAddressesAsync(kontext.DnsEndPoint.Host, abbruch);
            var erlaubt = adressen.Where(a => PrivateZieleErlaubt || !IstInternAdresse(a)).ToArray();
            if (erlaubt.Length == 0)
                throw new HttpRequestException("Ziele im lokalen Netz sind aus Sicherheitsgründen gesperrt.");

            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(erlaubt, kontext.DnsEndPoint.Port, abbruch);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }) { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>
    /// Eigener Client für das selbst gehostete Modell. Dieses läuft auf einer Adresse
    /// im eigenen Netz, die der normale Client bewusst sperrt. Die Trennung in zwei
    /// Clients sorgt dafür, dass die Freigabe wirklich nur für das eigene Modell gilt –
    /// und nicht für Basis-URLs, die Benutzer selbst eintragen können.
    /// Das Ziel gibt ausschließlich <see cref="LokaleKi"/> aus der Serverkonfiguration vor.
    /// </summary>
    // Lange Wartezeit: Das eigene Modell braucht für große Aufträge (z. B. 300 Karteikarten) viele Minuten.
    private static readonly HttpClient HttpIntern = new() { Timeout = TimeSpan.FromMinutes(30) };

    private static bool IstInternAdresse(System.Net.IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any))
            return true;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;

        var b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
            || b[0] == 0;
    }

    public static async Task<AiAntwort> SendeAsync(
        string anbieter,
        string baseUrl,
        string apiKey,
        string model,
        IEnumerable<(string Rolle, string Inhalt)> verlauf,
        string? systemPrompt = null,
        AiParameter? parameter = null)
    {
        parameter ??= new AiParameter();
        parameter.MaxTokens = Math.Clamp(parameter.MaxTokens, 256, 64000);

        // Leere Nachrichten (z. B. frühere Fehlschläge) nicht mitschicken –
        // manche APIs lehnen leere Inhalte ab.
        verlauf = verlauf.Where(m => !string.IsNullOrWhiteSpace(m.Inhalt)).ToList();

        return anbieter == "anthropic"
            ? await SendeAnthropicAsync(baseUrl, apiKey, model, verlauf, systemPrompt, parameter)
            : await SendeOpenAiAsync(anbieter, baseUrl, apiKey, model, verlauf, systemPrompt, parameter);
    }

    /// <summary>
    /// Das eigene Modell im Heimnetz darf nur über den internen Client angesprochen
    /// werden; alles andere geht über den Client mit der Sperre für private Ziele.
    /// </summary>
    private static HttpClient ClientFuer(string? anbieter)
        => LokaleKi.IstLokal(anbieter) ? HttpIntern : Http;

    /// <summary>Denk-Budget in Tokens für Claude (Extended Thinking). 0 = aus.</summary>
    public static int DenkBudget(string? denkAufwand) => denkAufwand switch
    {
        "minimal" => 1024,
        "niedrig" => 2048,
        "mittel" => 8000,
        "hoch" => 16000,
        "maximal" => 32000,
        _ => 0
    };

    /// <summary>
    /// true für OpenAI-Modelle mit eingebautem „Reasoning“ (o-Reihe, GPT-5).
    /// Nur diese verstehen reasoning_effort – dafür aber keine Temperatur/Top-P.
    /// </summary>
    public static bool IstOpenAiReasoningModell(string model)
    {
        var m = (model ?? "").Trim().ToLowerInvariant();
        if (m.StartsWith("gpt-5") && !m.Contains("chat"))
            return true;
        return m.Length >= 2 && m[0] == 'o' && char.IsDigit(m[1]);
    }

    private static bool IstGpt5(string model)
        => (model ?? "").Trim().StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Fragt das eigene Modell mit Streaming an und meldet den bisherigen Text laufend über
    /// <paramref name="beiText"/>. Bei Abbruch wird der bis dahin erzeugte Text zurückgegeben
    /// (die Verbindung wird geschlossen, llama.cpp hört dann auf zu rechnen).
    /// </summary>
    public static async Task<(string Text, bool Abgebrochen)> StreameLokalAsync(
        string baseUrl, string apiKey, string model,
        IEnumerable<(string Rolle, string Inhalt)> verlauf, string? systemPrompt,
        int maxTokens, double temperatur, Action<string> beiText, CancellationToken abbruch)
    {
        var basis = (baseUrl ?? "").Trim().TrimEnd('/');
        var nachrichten = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            nachrichten.Add(new { role = "system", content = systemPrompt });
        foreach (var m in verlauf.Where(m => !string.IsNullOrWhiteSpace(m.Inhalt)))
            nachrichten.Add(new { role = m.Rolle, content = m.Inhalt });

        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = nachrichten,
            ["stream"] = true,
            ["max_tokens"] = Math.Clamp(maxTokens, 256, 64000),
            ["temperature"] = Math.Clamp(temperatur, 0, 2),
            ["chat_template_kwargs"] = new Dictionary<string, object?> { ["enable_thinking"] = false }
        };

        await ModellBetrieb.AnfordernAsync(HttpIntern, basis, apiKey, model);
        using var freigabe = await ModellBetrieb.FreigabeAsync(abbruch);
        if (!await ModellBetrieb.IstGeladenAsync(HttpIntern, basis, apiKey, model))
            throw new InvalidOperationException("Das ausgewaehlte Modell ist nicht geladen.");

        using var request = new HttpRequestMessage(HttpMethod.Post, basis + "/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8, "application/json");

        var text = new StringBuilder();
        try
        {
            using var response = await HttpIntern.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, abbruch);
            if (!response.IsSuccessStatusCode)
                throw new Exception($"Fehler {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(abbruch)}");

            using var strom = await response.Content.ReadAsStreamAsync(abbruch);
            using var leser = new StreamReader(strom, Encoding.UTF8);
            while (await leser.ReadLineAsync(abbruch) is { } zeile)
            {
                if (!zeile.StartsWith("data:", StringComparison.Ordinal))
                    continue;
                var daten = zeile[5..].Trim();
                if (daten == "[DONE]")
                    break;
                using var json = JsonDocument.Parse(daten);
                var auswahl = json.RootElement.GetProperty("choices");
                if (auswahl.GetArrayLength() == 0)
                    continue;
                if (auswahl[0].TryGetProperty("delta", out var delta)
                    && delta.TryGetProperty("content", out var inhalt) && inhalt.ValueKind == JsonValueKind.String)
                {
                    text.Append(inhalt.GetString());
                    beiText(text.ToString());
                }
            }
        }
        catch (OperationCanceledException) when (abbruch.IsCancellationRequested)
        {
            return (text.ToString(), true);
        }
        return (text.ToString(), false);
    }

    private static async Task<AiAntwort> SendeOpenAiAsync(
        string anbieter, string baseUrl, string apiKey, string model,
        IEnumerable<(string Rolle, string Inhalt)> verlauf,
        string? systemPrompt, AiParameter p)
    {
        var client = ClientFuer(anbieter);
        var lokal = LokaleKi.IstLokal(anbieter);
        var basis = (baseUrl ?? "").Trim().TrimEnd('/');
        var url = basis + "/chat/completions";

        var nachrichten = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            nachrichten.Add(new { role = "system", content = systemPrompt });
        foreach (var m in verlauf)
            nachrichten.Add(new { role = m.Rolle, content = m.Inhalt });

        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = nachrichten
        };

        if (lokal)
        {
            // Das eigene Modell (Qwen3) denkt von Haus aus laut, und diese
            // Denk-Tokens zählen in max_tokens mit. Ohne Zutun verbraucht das
            // Denken das ganze Budget und „content“ bleibt leer. Deshalb wird das
            // Denken entweder ganz abgeschaltet oder bekommt eigene Reserve.
            var denktMit = p.DenkAufwand is not (null or "aus");
            if (denktMit)
            {
                // Reserve obendrauf, damit nach dem Denken noch Antwort übrig ist.
                body["max_tokens"] = p.MaxTokens + Math.Max(DenkBudget(p.DenkAufwand), 2048);
            }
            else
            {
                body["max_tokens"] = p.MaxTokens;
                body["chat_template_kwargs"] = new Dictionary<string, object?> { ["enable_thinking"] = false };
            }

            if (p.Temperatur is not null)
                body["temperature"] = Math.Clamp(p.Temperatur.Value, 0, 2);
            if (p.TopP is not null)
                body["top_p"] = Math.Clamp(p.TopP.Value, 0, 1);
        }
        else if (IstOpenAiReasoningModell(model))
        {
            // Reasoning-Modelle: Denkaufwand als reasoning_effort. Die Denk-Tokens
            // zählen bei OpenAI in max_completion_tokens mit – deshalb Reserve aufschlagen,
            // sonst bleibt bei hohem Aufwand für die eigentliche Antwort nichts übrig.
            var effort = p.DenkAufwand switch
            {
                "minimal" => IstGpt5(model) ? "minimal" : "low",
                "niedrig" => "low",
                "mittel" => "medium",
                "hoch" or "maximal" => "high",
                _ => null
            };
            if (effort is not null)
                body["reasoning_effort"] = effort;

            var reserve = Math.Max(DenkBudget(p.DenkAufwand), 4000);
            body["max_completion_tokens"] = p.MaxTokens + reserve;

            if (IstGpt5(model) && p.Ausfuehrlichkeit is "low" or "medium" or "high")
                body["verbosity"] = p.Ausfuehrlichkeit;
        }
        else
        {
            // Klassische Chat-Modelle (gpt-4o, gpt-4.1, lokale OpenAI-kompatible Server …).
            body["max_tokens"] = p.MaxTokens;
            if (p.Temperatur is not null)
                body["temperature"] = Math.Clamp(p.Temperatur.Value, 0, 2);
            if (p.TopP is not null)
                body["top_p"] = Math.Clamp(p.TopP.Value, 0, 1);
        }

        if (lokal)
        {
            // Das eigene Modell (Qwen3) denkt von Haus aus laut. Diese Denk-Tokens
            // zählen in max_tokens mit: Ohne Zutun verbraucht das Denken das ganze
            // Budget und „content“ bleibt leer. Deshalb entweder das Denken ganz
            // abschalten oder genug Reserve obendrauf geben.
            if (p.DenkAufwand is null or "aus")
            {
                body["chat_template_kwargs"] = new Dictionary<string, object?> { ["enable_thinking"] = false };
            }
            else
            {
                body["max_tokens"] = p.MaxTokens + Math.Max(DenkBudget(p.DenkAufwand), 2048);
            }
        }

        if (lokal && p.JsonSchema is { } schema)
            body["response_format"] = new { type = "json_schema", json_schema = new { name = "antwort", strict = true, schema } };

        if (lokal && !string.IsNullOrWhiteSpace(model))
        {
            await ModellBetrieb.AnfordernAsync(client, basis, apiKey, model);
        }
        using var freigabe = lokal ? await ModellBetrieb.FreigabeAsync(p.Abbruch) : null;
        if (lokal && !string.IsNullOrWhiteSpace(model)
            && !await ModellBetrieb.IstGeladenAsync(client, basis, apiKey, model))
        {
            throw new InvalidOperationException(
                "Das ausgewaehlte Modell ist nicht geladen. Zuerst auf dem Serverdesktop „KI-Modell wechseln“ verwenden.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = lokal
            ? new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Encoding.UTF8, "application/json")
            : JsonContent.Create(body);

        using var response = await client.SendAsync(request, p.Abbruch);
        var antwortText = await response.Content.ReadAsStringAsync(p.Abbruch);

        if (!response.IsSuccessStatusCode)
            throw new Exception($"OpenAI-Fehler {(int)response.StatusCode}: {antwortText}");

        using var json = JsonDocument.Parse(antwortText);
        var root = json.RootElement;

        var message = root.GetProperty("choices")[0].GetProperty("message");
        var text = message.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
            ? c.GetString() ?? ""
            : "";

        // Manche OpenAI-kompatiblen Anbieter (z. B. DeepSeek, OpenRouter) liefern
        // den Denkprozess als "reasoning_content" bzw. "reasoning" mit.
        var denken = "";
        if (message.TryGetProperty("reasoning_content", out var rc) && rc.ValueKind == JsonValueKind.String)
            denken = rc.GetString() ?? "";
        else if (message.TryGetProperty("reasoning", out var r) && r.ValueKind == JsonValueKind.String)
            denken = r.GetString() ?? "";

        int ein = 0, aus = 0;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            ein = ZahlOderNull(usage, "prompt_tokens");
            aus = ZahlOderNull(usage, "completion_tokens");
        }

        // Ein denkendes Modell kann sein ganzes Budget für den Denkprozess
        // verbrauchen. Dann ist "content" leer – ohne Hinweis sähe das für den
        // Benutzer wie eine kaputte Antwort aus, obwohl Tokens verbraucht wurden.
        if (text.Length == 0)
        {
            var grund = root.GetProperty("choices")[0];
            var abbruch = grund.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String
                ? fr.GetString()
                : null;
            if (abbruch == "length")
                text = denken.Length > 0
                    ? "⚠️ Abgeschnitten: Das Modell hat das gesamte Token-Budget für seinen Denkprozess verbraucht. "
                      + "Erhöhe „Maximale Tokens“ oder stelle den Denkaufwand auf „aus“."
                    : "⚠️ Abgeschnitten, bevor eine Antwort entstanden ist. Erhöhe „Maximale Tokens“.";
        }

        return new AiAntwort(text, denken, ein, aus);
    }

    private static async Task<AiAntwort> SendeAnthropicAsync(
        string baseUrl, string apiKey, string model, IEnumerable<(string Rolle, string Inhalt)> verlauf,
        string? systemPrompt, AiParameter p)
    {
        var url = (baseUrl ?? "").Trim().TrimEnd('/') + "/messages";

        var nachrichten = verlauf.Select(m => new { role = m.Rolle, content = m.Inhalt }).ToList();

        var budget = DenkBudget(p.DenkAufwand);
        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = nachrichten
        };

        if (!string.IsNullOrWhiteSpace(systemPrompt))
            body["system"] = systemPrompt;

        if (budget > 0)
        {
            // Extended Thinking: max_tokens muss größer sein als das Denk-Budget.
            // Temperatur/Top-P sind dabei nicht frei wählbar und werden weggelassen.
            body["max_tokens"] = p.MaxTokens + budget;
            body["thinking"] = new { type = "enabled", budget_tokens = budget };
        }
        else
        {
            body["max_tokens"] = p.MaxTokens;
            // Neuere Claude-Modelle erlauben nicht beides gleichzeitig –
            // Temperatur hat dann Vorrang.
            if (p.Temperatur is not null)
                body["temperature"] = Math.Clamp(p.Temperatur.Value, 0, 1);
            else if (p.TopP is not null)
                body["top_p"] = Math.Clamp(p.TopP.Value, 0, 1);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        request.Content = JsonContent.Create(body);

        using var response = await Http.SendAsync(request);
        var antwortText = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new Exception($"Anthropic-Fehler {(int)response.StatusCode}: {antwortText}");

        using var json = JsonDocument.Parse(antwortText);
        var root = json.RootElement;

        // Alle Textblöcke zusammensetzen – nicht nur den ersten. Denkblöcke getrennt sammeln.
        var sb = new StringBuilder();
        var denken = new StringBuilder();
        foreach (var block in root.GetProperty("content").EnumerateArray())
        {
            var typ = block.TryGetProperty("type", out var typEl) ? typEl.GetString() : null;
            if (typ == "text" && block.TryGetProperty("text", out var textEl))
            {
                sb.Append(textEl.GetString());
            }
            else if (typ == "thinking" && block.TryGetProperty("thinking", out var denkEl))
            {
                if (denken.Length > 0) denken.AppendLine().AppendLine();
                denken.Append(denkEl.GetString());
            }
            else if (typ == "redacted_thinking")
            {
                if (denken.Length > 0) denken.AppendLine().AppendLine();
                denken.Append("[Ein Teil des Denkprozesses wurde vom Anbieter verschlüsselt.]");
            }
        }

        int ein = 0, aus = 0;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            ein = ZahlOderNull(usage, "input_tokens");
            aus = ZahlOderNull(usage, "output_tokens");
        }

        // Abgeschnitten, weil die Antwortlänge nicht gereicht hat? Deutlich machen.
        if (root.TryGetProperty("stop_reason", out var stop) && stop.GetString() == "max_tokens")
            sb.Append("\n\n⚠️ Die Antwort wurde wegen der eingestellten maximalen Antwortlänge abgeschnitten.");

        return new AiAntwort(sb.ToString(), denken.ToString(), ein, aus);
    }

    private static int ZahlOderNull(JsonElement objekt, string name)
        => objekt.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var wert)
            ? wert
            : 0;

    /// <summary>
    /// Liest eine Dezimalzahl unabhängig von der Spracheinstellung des Servers
    /// (akzeptiert „0.7“ und „0,7“). Leer/ungültig = null.
    /// </summary>
    public static double? ZahlLesen(string? eingabe, double min, double max)
    {
        if (string.IsNullOrWhiteSpace(eingabe))
            return null;
        var normal = eingabe.Trim().Replace(',', '.');
        if (!double.TryParse(normal, NumberStyles.Float, CultureInfo.InvariantCulture, out var wert))
            return null;
        if (double.IsNaN(wert) || double.IsInfinity(wert))
            return null;
        return Math.Round(Math.Clamp(wert, min, max), 2);
    }

    /// <summary>Zahl für Formularfelder immer mit Punkt ausgeben (unabhängig von der Server-Kultur).</summary>
    public static string ZahlSchreiben(double? wert)
        => wert?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

    /// <summary>Listet die beim Anbieter mit dem übergebenen Schlüssel verfügbaren Modelle auf.</summary>
    public static async Task<string[]> ListeModelleAsync(string anbieter, string baseUrl, string apiKey)
    {
        var basis = (baseUrl ?? "").Trim().TrimEnd('/');
        var url = basis + "/models" + (anbieter == "anthropic" ? "?limit=1000" : "");

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (anbieter == "anthropic")
        {
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey ?? "");
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey ?? "");
        }

        using var response = await ClientFuer(anbieter).SendAsync(request);
        var antwortText = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new Exception($"Modellliste konnte nicht geladen werden ({(int)response.StatusCode}). Prüfe Schlüssel und Basis-URL.");

        using var json = JsonDocument.Parse(antwortText);
        var ids = new List<string>();
        foreach (var m in json.RootElement.GetProperty("data").EnumerateArray())
        {
            var id = m.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            if (!string.IsNullOrEmpty(id))
                ids.Add(id);
        }

        // Bei Claude nur die aktuelle Generation anzeigen (5.5 und 5.0),
        // veraltete 4.x-Modelle ausblenden.
        if (anbieter == "anthropic")
            ids = ids.Where(id => !id.Contains("-4-")).ToList();

        return ids.ToArray();
    }
}
