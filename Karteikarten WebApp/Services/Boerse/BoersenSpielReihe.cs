using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Karteikarten_WebApp.Services.Boerse;

// Massenabfertigung: das Kauftraining im Automatik-Modus über jedes Wertpapier eines ganzen
// Index laufen lassen und am Ende eine Rangliste ausgeben.
//
// ───── Warum das im Hintergrund läuft und nicht in der Anfrage ─────
// Ein einzelner Automatik-Lauf braucht eine halbe bis eine Minute. Der DAX 40
// sind vierzig davon, der Stoxx 600 sechshundert. Vor der App sitzt ein Cloudflare-Tunnel, der
// nach 100 Sekunden abbricht (Fehler 524) – eine Reihe könnte also niemals in einer Antwort
// zurückkommen, auch nicht mit dem Rieseln aus BoerseLang. Deshalb: Die Anfrage startet die Reihe
// und kehrt sofort zurück, die Arbeit läuft in einem eigenen Task weiter, und die Oberfläche holt
// sich den Stand alle paar Sekunden ab. Das überlebt auch ein Neuladen der Seite.
//
// ───── Was eine Reihe NICHT ist ─────
// Sie ist kein Suchlauf nach dem besten Papier der Welt. Vierzig Papiere durchzurechnen und das
// beste zu nehmen heißt, aus vierzig Zufallszahlen die größte zu ziehen: Das Beste aus N Versuchen
// liegt allein durch Glück rund √(2·ln N) Streuungen über dem Mittel, beim DAX 40 also gut zwei
// Streuungen. Darum steht in der Antwort immer beides – der Ertrag UND der Abstand zum bloßen
// Halten – und darum nennt die Oberfläche diese Zahl. Wer nur die Spitze der Liste liest, hat
// nicht die besten Papiere gefunden, sondern die glücklichsten.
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

    private sealed class ReihenStand
    {
        public string IndexId = "";
        public string IndexName = "";
        public int Gesamt;
        public string Laeuft = "";
        public string LaeuftName = "";
        public bool Aktiv;
        public volatile bool Abbruch;
        public long Beginn;
        public double Jahre;
        public long Ende;
        public string? Fehler;
        public readonly List<ReihenZeile> Zeilen = [];
        /// <summary>Ein Lerner für alle statt einer je Papier (BoersenSpielGemeinsam.cs).</summary>
        public bool IstGemeinsam;
        public int Geladen;
        public volatile object? Gemeinsam;
        /// <summary>Dasselbe Ergebnis, fertig zum Speichern, und der Name, sobald es gespeichert ist.</summary>
        public volatile BoersenFonds? AlsFonds;
        public volatile string? FondsName;
    }

    private static readonly ConcurrentDictionary<string, ReihenStand> Reihen = new();

    /// <summary>Mehr als das rechnet eine Reihe nicht in einem Stück – sonst läuft sie tagelang.</summary>
    private const int ReiheHoechstens = 600;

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
    /// Eine Reihe starten. Kehrt sofort zurück; gerechnet wird im Hintergrund.
    /// </summary>
    public object ReiheStarten(string nutzer, JsonObject d)
    {
        if (Reihen.TryGetValue(nutzer, out var alt) && alt.Aktiv)
            throw new BoersenFehler($"Es läuft schon eine Reihe über {alt.IndexName} "
                + $"({alt.Zeilen.Count} von {alt.Gesamt} fertig). Halte sie erst an.");

        var id = Text(d, "index") ?? throw new BoersenFehler("Kein Index gewählt");
        var (indexName, werte) = IndexLesen(id);
        if (werte.Count == 0) throw new BoersenFehler($"{indexName} enthält keine Wertpapiere");

        // Der Nutzer darf die Reihe kürzen – „nur die ersten 20“ ist der normale Weg, ein Gefühl
        // dafür zu bekommen, bevor man eine Stunde rechnen lässt.
        var hoechstens = (int)Math.Clamp(Zahl(d["hoechstens"], "Höchstzahl", pflicht: false) ?? werte.Count,
            1, ReiheHoechstens);
        if (werte.Count > hoechstens) werte = werte.Take(hoechstens).ToList();

        // Die Einstellungen werden einmal geprüft, indem genau die Felder übernommen werden, die
        // die Automatik ohnehin liest. Ein Fehler darin soll beim Start auffallen, nicht erst beim
        // siebzehnten Papier.
        var vorlage = new JsonObject
        {
            ["runden"] = 40,   // kurz, sonst dauert ein ganzer Index viele Stunden
            ["start"] = Pflicht(d["start"], "Startguthaben"),
            ["einsatz"] = Pflicht(d["einsatz"], "Einsatz"),
            ["jahre"] = Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 2,
            ["takt"] = Text(d, "takt") ?? "1d",
            ["takte"] = d["takte"]?.GetValue<bool>() ?? false,
            // Müssen mit, sonst rechnet die Reihe mit anderen Werten als ein Einzellauf desselben
            // Papiers – und dann vergleicht man Zahlen, die nicht vergleichbar sind.
            ["stufen"] = Zahl(d["stufen"], "Stufenzahl", pflicht: false) ?? TrainingStufen,
            ["rasterWeite"] = Zahl(d["rasterWeite"], "Rasterweite", pflicht: false, positiv: false) ?? 1,
        };
        FreudeUndQuoteWeiter(d, vorlage);
        if (d["kauffreude"] is not null) vorlage["kauffreude"] = d["kauffreude"]!.DeepClone();
        if (d["stufenBetraege"] is JsonArray { Count: > 0 }) vorlage["stufenBetraege"] = d["stufenBetraege"]!.DeepClone();
        if (d["pause"] is not null) vorlage["pause"] = d["pause"]!.DeepClone();

        var stand = new ReihenStand
        {
            IndexId = id,
            IndexName = indexName,
            Gesamt = werte.Count,
            Aktiv = true,
            Beginn = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Jahre = vorlage["jahre"]!.GetValue<double>(),
            IstGemeinsam = Text(d, "art") == "gemeinsam",
        };
        Reihen[nutzer] = stand;

        // Bewusst nicht an die Anfrage gehängt: Die Reihe soll weiterlaufen, wenn der Browser die
        // Verbindung schließt oder der Nutzer die Seite neu lädt.
        _ = Task.Run(() => stand.IstGemeinsam
            ? GemeinsamRechnenAsync(nutzer, stand, werte, vorlage)
            : ReiheRechnenAsync(nutzer, stand, werte, vorlage));

        return new
        {
            ok = true,
            index = indexName,
            gesamt = werte.Count,
            hinweis = $"{indexName}: {werte.Count} Wertpapiere {(stand.IstGemeinsam ? "gemeinsam" : "nacheinander")}. "
                + "Die Reihe läuft im Hintergrund weiter, auch wenn du die Seite verlässt.",
        };
    }

    /// <summary>Die Schleife. Ein Papier nach dem anderen; ein Fehler bei einem beendet nichts.</summary>
    private async Task ReiheRechnenAsync(string nutzer, ReihenStand stand,
        List<(string Symbol, string Name)> werte, JsonObject vorlage)
    {
        try
        {
            foreach (var (sym, name) in werte)
            {
                if (stand.Abbruch) break;
                stand.Laeuft = sym;
                stand.LaeuftName = name;
                var beginn = DateTimeOffset.UtcNow;
                try
                {
                    var anfrage = vorlage.DeepClone().AsObject();
                    anfrage["symbol"] = sym;
                    var roh = await TrainingAutomatikAsync(nutzer, anfrage);
                    var zeile = ZeileLesen(roh, sym, name,
                        (DateTimeOffset.UtcNow - beginn).TotalSeconds);
                    lock (stand.Zeilen) stand.Zeilen.Add(zeile);
                }
                catch (Exception ex) when (ex is BoersenFehler or ArgumentException or KursdienstPause
                    or InvalidOperationException or HttpRequestException or JsonException)
                {
                    // Ein Papier, das der Kursdienst nicht hergibt, darf die Reihe nicht abräumen –
                    // in jedem Index stecken ein paar, die zu jung sind oder gerade nicht geliefert
                    // werden. Es kommt mit seinem Grund in die Liste und die Reihe geht weiter.
                    lock (stand.Zeilen)
                        stand.Zeilen.Add(new ReihenZeile(sym, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, 0, "", "", "",
                            (DateTimeOffset.UtcNow - beginn).TotalSeconds, ex.Message));
                }
                // Dem Kursdienst eine Atempause: Vierzig Abrufe in Folge sind sonst der sicherste
                // Weg, von ihm eine Sperre zu bekommen, und dann scheitern alle restlichen Papiere.
                if (!stand.Abbruch) await Task.Delay(1500);
            }
        }
        catch (Exception ex)
        {
            stand.Fehler = ex.Message;
            logger.LogError(ex, "Reihe über {Index} für {Nutzer} abgebrochen", stand.IndexName, nutzer);
        }
        finally
        {
            stand.Aktiv = false;
            stand.Laeuft = "";
            stand.LaeuftName = "";
            stand.Ende = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            BoersenFortschritt.Fertig(nutzer);
        }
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

    /// <summary>Der Stand einer Reihe – von der Oberfläche alle paar Sekunden abgeholt.</summary>
    public object ReiheStand(string nutzer)
    {
        if (!Reihen.TryGetValue(nutzer, out var stand)) return new { da = false };
        ReihenZeile[] zeilen;
        lock (stand.Zeilen) zeilen = [.. stand.Zeilen];

        // Eine ehrliche Restzeit: der Schnitt der bisherigen Läufe mal der Rest. Beim ersten Papier
        // gibt es noch keinen Schnitt, dann steht hier nichts.
        var gerechnet = zeilen.Where(x => x.Fehler is null).ToArray();
        var schnitt = gerechnet.Length > 0 ? gerechnet.Average(x => x.Sekunden) : 0;
        // Beim gemeinsamen Lerner ist das Laden die Wartezeit, das Rechnen dauert Sekunden.
        if (stand.IstGemeinsam) schnitt = 0;
        var rest = stand.Aktiv && schnitt > 0
            ? (int)Math.Round((stand.Gesamt - zeilen.Length) * (schnitt + 1.5)) : 0;

        return new
        {
            da = true,
            index = stand.IndexId,
            jahre = stand.Jahre,
            indexName = stand.IndexName,
            gesamt = stand.Gesamt,
            fertig = stand.IstGemeinsam ? stand.Geladen : zeilen.Length,
            istGemeinsam = stand.IstGemeinsam,
            gemeinsam = stand.Gemeinsam,
            fondsName = stand.FondsName,
            aktiv = stand.Aktiv,
            laeuft = stand.Laeuft,
            laeuftName = stand.LaeuftName,
            beginn = stand.Beginn,
            ende = stand.Ende,
            restSekunden = rest,
            fehler = stand.Fehler,
            zeilen = zeilen.Select(x => new
            {
                symbol = x.Symbol, name = x.Name,
                pruef = x.Pruef, halten = x.Halten, unterschied = x.Unterschied, lern = x.Lern,
                handel = x.Handel, rueckschlag = x.Rueckschlag,
                gebuehrAnteil = x.GebuehrAnteil, unbekanntAnteil = x.UnbekanntAnteil, takte = x.Takte,
                pWert = x.PWert, perzentil = x.Perzentil, jeLage = x.JeLage,
                einstellung = x.Einstellung, takt = x.Takt, taktName = x.TaktName,
                sekunden = x.Sekunden, fehler = x.Fehler,
            }),
        };
    }

    /// <summary>Eine laufende Reihe anhalten. Das gerade laufende Papier wird noch fertig.</summary>
    public object ReiheStoppen(string nutzer)
    {
        if (!Reihen.TryGetValue(nutzer, out var stand) || !stand.Aktiv)
            return new { ok = true, hinweis = "Es läuft keine Reihe." };
        stand.Abbruch = true;
        return new
        {
            ok = true,
            hinweis = stand.IstGemeinsam ? "Angehalten. Ohne alle Kurse gibt es kein gemeinsames Ergebnis."
                : $"Angehalten. Das gerade laufende Wertpapier ({stand.LaeuftName}) wird noch "
                + "fertig gerechnet, danach bleibt die Liste stehen.",
        };
    }

    /// <summary>Die Liste wegräumen – nur, wenn nichts mehr läuft.</summary>
    public object ReiheLeeren(string nutzer)
    {
        if (Reihen.TryGetValue(nutzer, out var stand) && stand.Aktiv)
            throw new BoersenFehler("Die Reihe läuft noch. Halte sie erst an.");
        Reihen.TryRemove(nutzer, out _);
        return new { ok = true };
    }
}
