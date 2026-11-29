using Karteikarten_WebApp.Services;

if (args[1] == "live")
{
    var keyFile = Environment.GetEnvironmentVariable("BLUEPRINTHUB_LIVE_MODEL_KEY_FILE")
        ?? throw new Exception("Keine private Schluesseldatei fuer den Live-Test angegeben.");
    var key = File.ReadAllText(keyFile).Trim();
    var antwort = await AiClient.SendeAsync("lokal", args[0], key, args[2],
        [("user", "Antworte genau mit OK.")], parameter: new AiParameter { MaxTokens = 256 });
    if (string.IsNullOrWhiteSpace(antwort.Text))
    {
        throw new Exception("Live-Modell hat keine Antwort geliefert.");
    }
    using var client = new HttpClient();
    using var request = new HttpRequestMessage(HttpMethod.Get, args[0].TrimEnd('/') + "/models");
    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
    using var response = await client.SendAsync(request);
    response.EnsureSuccessStatusCode();
    using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    var ids = json.RootElement.GetProperty("data").EnumerateArray()
        .Select(e => e.GetProperty("id").GetString()).ToArray();
    if (ids.Length != 1 || ids[0] != args[2])
    {
        throw new Exception("Live-Modell-ID entspricht nicht der automatischen Anforderung.");
    }
    Console.WriteLine($"OK: Automatisch angefordert {args[2]}, aktive ID bestaetigt, Antwort nicht leer.");
    return;
}

var erwartet = args[1];
var modell = erwartet switch
{
    "inaktiv" => "test-inaktiv",
    "automatisch" => "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K",
    _ => "test-qwen"
};
try
{
    var antwort = await AiClient.SendeAsync("lokal", args[0], "test-intern-nicht-an-browser",
        modell, [("user", "Hallo")]);
    if (erwartet is not ("bereit" or "automatisch") || antwort.Text != "Test")
    {
        throw new Exception("Legacy-Anfrage hat ein unerwartetes Ergebnis geliefert.");
    }
}
catch (ModellwechselException) when (erwartet == "gesperrt")
{
    Console.WriteLine("OK: Legacy-KI respektiert Modellwechselsperre.");
    return;
}
catch (InvalidOperationException fehler) when (erwartet == "inaktiv"
    && fehler is not ModellwechselException && fehler.Message.Contains("nicht geladen", StringComparison.Ordinal))
{
    Console.WriteLine("OK: Legacy-KI lehnt inaktive Modell-ID ab.");
    return;
}
if (erwartet is not ("bereit" or "automatisch"))
{
    throw new Exception("Legacy-Anfrage wurde nicht wie erwartet abgewiesen.");
}
Console.WriteLine("OK: Legacy-KI mit passender Modell-ID funktioniert.");
