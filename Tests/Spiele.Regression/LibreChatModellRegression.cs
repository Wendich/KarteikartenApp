using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services;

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
        Console.WriteLine("LibreChat-Modell: OK");
    }

    private static void Pruefe(bool bedingung, string text)
    {
        if (!bedingung) throw new InvalidOperationException("LibreChat-Modell: " + text);
    }
}
