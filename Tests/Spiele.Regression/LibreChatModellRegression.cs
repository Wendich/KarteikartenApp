using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Yarp.ReverseProxy.Forwarder;

internal static class LibreChatModellRegression
{
    public static void Ausfuehren()
    {
        // Zwei Systemnachrichten (Agent-Anweisung + MCP-Hinweis) und zwei Nutzernachrichten hintereinander.
        var anfrage = JsonNode.Parse("""
        {"model":"x","messages":[
          {"role":"system","content":"Anweisung A"},
          {"role":"system","content":"MCP-Hinweis B"},
          {"role":"user","content":"Hallo"},
          {"role":"user","content":[{"type":"text","text":"Noch was"}]},
          {"role":"assistant","content":null,"tool_calls":[{"id":"1","type":"function","function":{"name":"pc_info","arguments":"{}"}}]},
          {"role":"tool","tool_call_id":"1","content":"System: Linux"},
          {"role":"assistant","content":"Erledigt."},
          {"role":"system","content":"Spaeter C"},
          {"role":"user","content":"Danke"}
        ]}
        """)!.AsObject();
        Pruefe(LibreChatModell.NachrichtenOrdnen(anfrage), "Änderung erkannt");
        var n = anfrage["messages"]!.AsArray();
        var rollen = string.Join(",", n.Select(m => m!["role"]!.GetValue<string>()));
        Pruefe(rollen == "system,user,assistant,tool,assistant,user", "Rollen geordnet: " + rollen);
        Pruefe(n[0]!["content"]!.GetValue<string>() == "Anweisung A\n\nMCP-Hinweis B\n\nSpaeter C", "Systemtexte zusammengefasst");
        var nutzer = n[1]!["content"]!.AsArray();
        Pruefe(nutzer.Count == 2 && nutzer[0]!["text"]!.GetValue<string>() == "Hallo"
            && nutzer[1]!["text"]!.GetValue<string>() == "Noch was", "Text und Teile-Liste zusammengefügt");
        Pruefe(n[2]!["tool_calls"] is JsonArray && n[3]!["tool_call_id"]!.GetValue<string>() == "1", "Werkzeugaufruf unverändert");

        // Bereits korrekte Verläufe bleiben unangetastet.
        var korrekt = JsonNode.Parse("""
        {"messages":[{"role":"system","content":"S"},{"role":"user","content":"U"},{"role":"assistant","content":"A"}]}
        """)!.AsObject();
        var vorher = korrekt.ToJsonString();
        Pruefe(!LibreChatModell.NachrichtenOrdnen(korrekt) && korrekt.ToJsonString() == vorher, "korrekter Verlauf unverändert");

        // Unbekannte Formen werden nicht angefasst.
        Pruefe(!LibreChatModell.NachrichtenOrdnen(new JsonObject { ["prompt"] = "x" }), "ohne messages unverändert");

        WeiterleitungPruefenAsync().GetAwaiter().GetResult();
        Console.WriteLine("LibreChat-Modell: OK");
    }

    /// <summary>Echter YARP-Weg wie im Produktionsendpunkt: umgeordneter Körper muss vollständig beim Modell ankommen.</summary>
    private static async Task WeiterleitungPruefenAsync()
    {
        using var ziel = new HttpListener();
        var port = Random.Shared.Next(41000, 49000);
        ziel.Prefixes.Add($"http://127.0.0.1:{port}/");
        ziel.Start();
        var empfangen = Task.Run(async () =>
        {
            var k = await ziel.GetContextAsync();
            using var leser = new StreamReader(k.Request.InputStream, Encoding.UTF8);
            var text = await leser.ReadToEndAsync();
            var auth = k.Request.Headers["Authorization"];
            var antwort = Encoding.UTF8.GetBytes("{\"ok\":true}");
            k.Response.ContentType = "application/json";
            await k.Response.OutputStream.WriteAsync(antwort);
            k.Response.Close();
            return (text, auth, k.Request.Url!.AbsolutePath, k.Request.ContentLength64);
        });

        var dienste = new ServiceCollection().AddLogging().AddHttpForwarder().BuildServiceProvider();
        var forwarder = dienste.GetRequiredService<IHttpForwarder>();
        var anfrage = """{"model":"m","messages":[{"role":"system","content":"A"},{"role":"system","content":"B"},{"role":"user","content":"U1"},{"role":"user","content":"U2 äöü"}]}""";
        var kontext = new DefaultHttpContext { RequestServices = dienste };
        kontext.Request.Method = "POST";
        kontext.Request.ContentType = "application/json";
        kontext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(anfrage));
        kontext.Request.ContentLength = kontext.Request.Body.Length;
        kontext.Response.Body = new MemoryStream();
        kontext.Request.EnableBuffering();

        await LibreChatModell.KoerperOrdnenAsync(kontext);
        using var client = new HttpMessageInvoker(new SocketsHttpHandler { UseProxy = false });
        var fehler = await forwarder.SendAsync(kontext, $"http://127.0.0.1:{port}/", client,
            ForwarderRequestConfig.Empty, LibreChatModell.Transformation("chat/completions", "geheim"));
        Pruefe(fehler == ForwarderError.None, "Weiterleitung ohne Fehler (war: " + fehler + ")");
        var (text, auth, pfad, laenge) = await empfangen.WaitAsync(TimeSpan.FromSeconds(10));
        var daten = JsonNode.Parse(text)!.AsObject();
        var rollen = string.Join(",", daten["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()));
        Pruefe(rollen == "system,user", "geordnet weitergeleitet: " + rollen);
        Pruefe(daten["messages"]![1]!["content"]!.GetValue<string>() == "U1\n\nU2 äöü", "Inhalt samt Umlauten vollständig");
        Pruefe(laenge == Encoding.UTF8.GetByteCount(text), "Content-Length passt zum neuen Körper");
        Pruefe(auth == "Bearer geheim" && pfad == "/chat/completions", "Schlüssel und Pfad gesetzt");
        Pruefe(kontext.Response.StatusCode == 200, "Antwort durchgereicht");
    }

    private static void Pruefe(bool bedingung, string text)
    {
        if (!bedingung) throw new InvalidOperationException("LibreChat-Modell: " + text);
    }
}
