using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Die Listen der Indizes und die kurze Ergebniszeile eines Trainings, benutzt von Massentest, Live und KI-Marathon.
// Die Index-Reihe im Kauftraining, für die beides entstand, gibt es seit dem 30.12.2026 nicht mehr: Ganze Listen rechnet der Massentest.
public sealed partial class BoersenSpiel
{
    /// <summary>Eine fertig gerechnete Zeile der Reihe – ein Wertpapier.</summary>
    public sealed record ReihenZeile(
        string Symbol,
        string Name,
        double Pruef,
        double Halten,
        double Unterschied,
        double Lern,
        int Handel,
        double Rueckschlag,
        double GebuehrAnteil,
        double UnbekanntAnteil,
        int Takte,
        /// <summary>Der p-Wert aus dem Zufallstest (BoersenSpielProbe). −1 heißt: nicht gerechnet,
        /// weil der Lerner im Prüfteil nie im Markt war.</summary>
        double PWert,
        double Perzentil,
        /// <summary>Beobachtungen je gesehener Marktlage im Lernteil – die Zahl, die über allen
        /// anderen steht: Unter etwa 3 kann die Q-Tabelle nichts enthalten als Rauschen.</summary>
        double JeLage,
        string Einstellung,
        string Takt,
        string TaktName,
        double Sekunden,
        string? Fehler,
        /// <summary>Abstand zu „genauso viel Geld im Markt, aber einfach gehalten“, in Punkten.</summary>
        double? Fair = null);

    /// <summary>
    /// Die Mitglieder eines Index aus wwwroot/boerse/spiel/indizes.json – dieselbe Datei, aus der
    /// auch der Marktüberblick seine Kurse zieht. Sie wird bei jedem Start frisch gelesen: Eine
    /// Reihe startet selten, und so wirkt eine neu erzeugte Datei sofort.
    /// </summary>
    internal (string Name, List<(string Symbol, string Name)> Werte) IndexLesen(string id)
    {
        if (WeitererIndex(id) is { } weiterer) return weiterer;
        using var raum = scopes.CreateScope();
        var umgebung = raum.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        var pfad = Path.Combine(umgebung.WebRootPath, "boerse", "spiel", "indizes.json");
        if (!File.Exists(pfad)) throw new BoersenFehler("Die Liste der Indizes fehlt auf dem Server");
        using var doc = JsonDocument.Parse(File.ReadAllText(pfad));
        // „alle“: jede Aktie nur einmal, auch wenn sie in mehreren Indizes steht
        if (id == "alle")
            return ("Alle Indizes", [.. doc.RootElement.GetProperty("indizes").EnumerateArray().SelectMany(i => i.GetProperty("werte").EnumerateArray())
                .Select(w => (Symbol: w[0].GetString() ?? "", Name: w[1].GetString() ?? "")).Where(x => x.Symbol.Length > 0).DistinctBy(x => x.Symbol)]);
        foreach (var i in doc.RootElement.GetProperty("indizes").EnumerateArray())
        {
            if (!string.Equals(i.GetProperty("id").GetString(), id, StringComparison.OrdinalIgnoreCase)) continue;
            var werte = new List<(string, string)>();
            foreach (var w in i.GetProperty("werte").EnumerateArray())
            {
                var sym = w[0].GetString();
                if (string.IsNullOrWhiteSpace(sym)) continue;
                werte.Add((sym, w[1].GetString() ?? sym));
            }
            return (i.GetProperty("name").GetString() ?? id, werte);
        }
        throw new BoersenFehler($"Index „{id}“ ist nicht bekannt");
    }

    /// <summary>Welche Indizes es gibt – für die Auswahl in der Oberfläche.</summary>
    public object ReihenIndizes(string nutzer)
    {
        using var raum = scopes.CreateScope();
        var umgebung = raum.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        var pfad = Path.Combine(umgebung.WebRootPath, "boerse", "spiel", "indizes.json");
        if (!File.Exists(pfad)) return new { indizes = Array.Empty<object>() };
        using var doc = JsonDocument.Parse(File.ReadAllText(pfad));
        var aus = doc.RootElement.GetProperty("indizes").EnumerateArray().Select(i => new
        {
            id = i.GetProperty("id").GetString(),
            name = i.GetProperty("name").GetString(),
            stufe = i.GetProperty("stufe").GetInt32(),
            anzahl = i.GetProperty("werte").GetArrayLength(),
        }).Concat(WeitereIndizes(nutzer).Select(i => new { id = (string?)i.Id, name = (string?)i.Name, stufe = i.Stufe, anzahl = i.Anzahl })).OrderBy(x => x.stufe).ThenBy(x => x.name).ToArray();
        return new { indizes = aus, stand = doc.RootElement.GetProperty("stand").GetString() };
    }

    /// <summary>
    /// Aus der Antwort der Automatik die Zeile für die Rangliste ziehen. Gerechnet wird hier
    /// nichts – es werden genau die Zahlen übernommen, die ein einzelner Lauf auch anzeigt.
    /// </summary>
    internal static ReihenZeile ZeileLesen(object roh, string sym, string name, double sekunden)
    {
        var j = JsonSerializer.SerializeToNode(roh)?.AsObject()
            ?? throw new BoersenFehler("Die Automatik hat nichts zurückgegeben");
        var t = j["training"]?.AsObject() ?? throw new BoersenFehler("Kein Trainingsteil in der Antwort");
        var p = t["pruefung"]?.AsObject();
        var l = t["lern"]?.AsObject();
        double Z(JsonObject? o, string f) => o?[f]?.GetValue<double>() ?? 0;

        var pruef = Z(p, "ertrag");
        var halten = Z(p, "haltenErtrag");
        return new ReihenZeile(
            Symbol: sym,
            Name: t["name"]?.GetValue<string>() ?? name,
            Pruef: pruef,
            Halten: halten,
            Unterschied: pruef - halten,
            Lern: Z(l, "ertrag"),
            // Der Prüfteil hat KEIN Feld „handel“ – nur „kaeufe“ und „verkaeufe“ getrennt. Vorher
            // stand hier Z(p, "handel"), und die Spalte zeigte deshalb bei jedem Wertpapier eine
            // Null. Das sah aus, als hätte der Lerner nie gehandelt, und verdeckte zugleich die
            // einzige Zahl, an der man die wahre Ursache eines schlechten Prüfteils ablesen kann.
            Handel: (int)(Z(p, "kaeufe") + Z(p, "verkaeufe")),
            Rueckschlag: Z(p, "rueckschlag"),
            // Die drei Zahlen, die einen schlechten Prüfteil erklären, statt ihn nur zu melden:
            // wie viel vom Startgeld in Gebühren ging, wie oft der Lerner vor einer Lage stand,
            // die er nie gelernt hat, und wie viele Takte der Prüfteil überhaupt lang war.
            GebuehrAnteil: Z(p, "gebuehrenAnteil"),
            UnbekanntAnteil: Z(p, "unbekanntAnteil"),
            Takte: (int)Z(p, "takte"),
            // Der Zufallstest beantwortet in einer Reihe die eigentliche Frage: Welche Kandidaten
            // hatten Können, nicht bloß Glück? Vierzig Papiere nach rohem Ertrag zu sortieren
            // liefert die glücklichsten; nach dem p-Wert sortiert liefert es die, bei denen die
            // Zeitpunkte etwas taugten. Fehlt der Block (nie im Markt gewesen), steht hier −1.
            PWert: t["zufall"]?["pWert"]?.GetValue<double>() ?? -1,
            Perzentil: t["zufall"]?["perzentil"]?.GetValue<double>() ?? 0,
            JeLage: t["datenlage"]?["jeLage"]?.GetValue<double>() ?? 0,
            Einstellung: t["gewaehlt"]?["name"]?.GetValue<string>() ?? "",
            Takt: t["takt"]?.GetValue<string>() ?? "",
            TaktName: t["taktName"]?.GetValue<string>() ?? "",
            Sekunden: Math.Round(sekunden, 1),
            Fehler: null,
            Fair: p?["gleichViel"] is { } gleich ? pruef - gleich.GetValue<double>() : null);
    }
}
