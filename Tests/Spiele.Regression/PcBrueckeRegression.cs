using System.Text.Json.Nodes;
using Karteikarten_WebApp.Services;

internal static class PcBrueckeRegression
{
    public static void Ausfuehren() => PruefenAsync().GetAwaiter().GetResult();

    private static void Pruefe(bool bedingung, string text)
    {
        if (!bedingung) throw new InvalidOperationException("PC-Brücke: " + text);
    }

    private static JsonObject Anfrage(int id, string methode, JsonObject? parameter = null)
        => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = methode, ["params"] = parameter ?? new JsonObject() };

    private static async Task PruefenAsync()
    {
        var v = new PcBrueckeVermittlung();
        var keine = CancellationToken.None;

        // MCP-Grundfunktionen
        var init = await PcBruecke.VerarbeitenAsync(Anfrage(1, "initialize",
            new JsonObject { ["protocolVersion"] = "2025-03-26" }), 7, v, keine);
        Pruefe(init?["result"]?["protocolVersion"]?.GetValue<string>() == "2025-03-26", "initialize spiegelt Protokollversion");
        Pruefe(await PcBruecke.VerarbeitenAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }, 7, v, keine) is null,
            "Benachrichtigungen ohne Antwort");
        var liste = await PcBruecke.VerarbeitenAsync(Anfrage(2, "tools/list"), 7, v, keine);
        Pruefe((liste?["result"]?["tools"] as JsonArray)?.Count == 7, "sieben Werkzeuge");
        Pruefe(await PcBruecke.VerarbeitenAsync(Anfrage(3, "gibtsnicht"), 7, v, keine) is { } f && f["error"]?["code"]?.GetValue<int>() == -32601,
            "unbekannte Methode");

        // Ohne verbundene Brücke: sofortiger Fehler statt Warten
        var ohne = await PcBruecke.VerarbeitenAsync(Anfrage(4, "tools/call",
            new JsonObject { ["name"] = "befehl_ausfuehren", ["arguments"] = new JsonObject { ["befehl"] = "ls" } }), 7, v, keine);
        Pruefe(ohne?["result"]?["isError"]?.GetValue<bool>() == true, "ohne Brücke isError");

        // Verbundene Brücke: Auftrag geht nur an das eigene Konto
        var abholen = v.AbholenAsync(7, "sitzung-aaaa", "System: Test", keine);
        var fremd = v.AbholenAsync(8, "sitzung-bbbb", "System: Fremd", keine);
        await Task.Delay(50);
        var aufruf = PcBruecke.VerarbeitenAsync(Anfrage(5, "tools/call",
            new JsonObject { ["name"] = "datei_lesen", ["arguments"] = new JsonObject { ["pfad"] = "a.txt" } }), 7, v, keine);
        var auftrag = await abholen.WaitAsync(TimeSpan.FromSeconds(5));
        Pruefe(auftrag?.Werkzeug == "datei_lesen" && auftrag.Argumente["pfad"]?.GetValue<string>() == "a.txt", "Auftrag zugestellt");
        Pruefe(!fremd.IsCompleted, "fremdes Konto erhält nichts");
        v.Melden(7, "falsche-sitzung", auftrag!.Id, new(true, "falsch"));
        Pruefe(!aufruf.IsCompleted, "Ergebnis fremder Sitzung ignoriert");
        v.Melden(7, "sitzung-aaaa", auftrag.Id, new(true, "Inhalt"));
        var antwort = await aufruf.WaitAsync(TimeSpan.FromSeconds(5));
        Pruefe(antwort?["result"]?["content"]?[0]?["text"]?.GetValue<string>() == "Inhalt"
            && antwort["result"]?["isError"]?.GetValue<bool>() == false, "Ergebnis zurückgegeben");

        // pc_info kommt aus den Anmeldedaten der Brücke
        var info = await PcBruecke.VerarbeitenAsync(Anfrage(6, "tools/call", new JsonObject { ["name"] = "pc_info" }), 7, v, keine);
        Pruefe(info?["result"]?["content"]?[0]?["text"]?.GetValue<string>() == "System: Test", "pc_info");

        // Neue Sitzung löst die alte ab
        var alt = v.AbholenAsync(7, "sitzung-aaaa", "System: Test", keine);
        await Task.Delay(50);
        var neu = v.AbholenAsync(7, "sitzung-cccc", "System: Neu", keine);
        var abgeloest = false;
        try { await alt.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (PcBrueckeVermittlung.AbgeloestException) { abgeloest = true; }
        Pruefe(abgeloest, "alte Sitzung abgelöst");
        Pruefe(!v.IstAktuelleSitzung(7, "sitzung-aaaa") && v.IstAktuelleSitzung(7, "sitzung-cccc"), "aktuelle Sitzung");

        // Die abgelöste Brücke darf die Verbindung nicht zurückholen (kein gegenseitiges Verdrängen).
        var zurueck = false;
        try { await v.AbholenAsync(7, "sitzung-aaaa", "System: Test", keine); }
        catch (PcBrueckeVermittlung.AbgeloestException) { zurueck = true; }
        Pruefe(zurueck && v.IstAktuelleSitzung(7, "sitzung-cccc") && !neu.IsCompleted, "abgelöste Sitzung bleibt abgewiesen");

        v.Trennen(7);
        v.Trennen(8);
        await Task.WhenAll(neu.ContinueWith(_ => { }), fremd.ContinueWith(_ => { }));

        // Lange Werkzeugausgaben werden für das Sprachmodell in der Mitte gekürzt.
        Pruefe(PcBruecke.FuerModellKuerzen("kurz") == "kurz" && PcBruecke.FuerModellKuerzen(null) == "", "kurze Ausgabe unverändert");
        var lang = "ANFANG" + new string('x', 200_000) + "FEHLER AM ENDE";
        var gekuerzt = PcBruecke.FuerModellKuerzen(lang);
        Pruefe(gekuerzt.Length <= PcBruecke.MaxText, "Ausgabe höchstens MaxText Zeichen");
        Pruefe(gekuerzt.StartsWith("ANFANG") && gekuerzt.EndsWith("FEHLER AM ENDE"), "Anfang und Ende bleiben");
        Pruefe(gekuerzt.Contains("Zeichen ausgelassen") && gekuerzt.Contains("ab_zeile"), "Hinweis zum gezielten Nachlesen");
        Pruefe(PcBruecke.FuerModellKuerzen(new string('y', PcBruecke.MaxText)).Length == PcBruecke.MaxText, "Grenzfall genau MaxText");
        Console.WriteLine("PC-Brücke: OK");
    }
}
