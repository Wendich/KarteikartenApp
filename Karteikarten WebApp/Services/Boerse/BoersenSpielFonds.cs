using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Fonds: das im Schnell-Training antrainierte Kaufverhalten, aufgehoben und durchnummeriert.
//
// ───── Warum es das gibt ─────
// Ein Training rechnet eine halbe Minute und wirft Zahlen aus, die beim nächsten Klick weg sind.
// Wer mehrere Wertpapiere, Zeiträume und Umschichtungen durchprobiert, hat nach einer Stunde
// nichts in der Hand, womit sich vergleichen ließe. Ein Fonds hält genau das fest: welche Papiere
// zusammen trainiert wurden, welche Einstellung jeder Lerner bekam, nach welcher Regel
// umgeschichtet wurde – und was im Prüfteil dabei herauskam.
//
// ───── Was ein Fonds NICHT ist ─────
// Er handelt nicht. Im Motor taucht er nirgends auf, er besitzt nichts und kauft nichts. Er ist
// eine Aufzeichnung, aus der sich mit einem Knopf echte Agenten anlegen lassen – einer je
// Wertpapier, denn im Spiel gehört jeder Agent zu genau einem Papier. Das Anlegen läuft über den
// gewöhnlichen Weg (/boerse/api/agent), damit für Fonds-Agenten dieselben Prüfungen gelten wie für
// alle anderen.
//
// ───── Woher die Zahlen kommen ─────
// Sie kommen aus dem Trainingsergebnis, das die Oberfläche zurückschickt. Das ist Absicht: Der
// Fonds soll genau das festhalten, was der Nutzer gesehen hat, und ein zweiter Lauf auf dem Server
// würde dieselbe halbe Minute noch einmal kosten und könnte sogar leicht abweichen. Gerechnet wird
// mit diesen Zahlen nichts – sie werden nur angezeigt. Trotzdem wird alles geprüft und begrenzt,
// damit kein verbogener Aufruf den Spielstand verschmutzt.
//
// Gegenstück in der Oberfläche: wwwroot/boerse/spiel/fonds.js (eigener Reiter „Fonds“).
public sealed partial class BoersenSpiel
{
    private const int MaxFonds = 40;

    /// <summary>Einen Fonds aus einem Trainingsergebnis anlegen. Die Nummer zählt eins hoch.</summary>
    public async Task<object> FondsAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);

        var art = Text(d, "art") == "korb" ? "korb" : "einzel";
        var takt = BoersenTakt.Lesen(Text(d, "takt"));

        var papiere = (d["papiere"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(x => new BoersenFondsPapier
            {
                Symbol = BoersenKurse.SymbolPruefen(Text(x, "symbol")),
                Name = Kurz(Text(x, "name"), 80) ?? "",
                Einstellung = Kurz(Text(x, "einstellung"), 80) ?? "",
                Abgeleitet = Wahr(x, "abgeleitet") ?? false,
                Lernfenster = Ganz(x["lernfenster"], 60, 4000),
                Episoden = Ganz(x["episoden"], 1, 1000),
                NeuAlle = Ganz(x["neuAlle"], 1, 250),
                Beitrag = Begrenzt(x["beitrag"], -1e12, 1e12),
                HaltAnteil = Begrenzt(x["haltAnteil"], 0, 100),
                Schwankung = Begrenzt(x["schwankung"], 0, 100000),
                VerlustVorschlag = Begrenzt(x["verlustVorschlag"], 0, 100),
            })
            .Where(x => x.Symbol.Length > 0)
            .DistinctBy(x => x.Symbol)
            .Take(BoersenKorbLauf.MaxKorb)
            .ToList();
        if (papiere.Count == 0) throw new BoersenFehler("Ohne Wertpapier gibt es nichts aufzuheben");
        if (art == "korb" && papiere.Count < 2)
            throw new BoersenFehler("Ein Korb braucht mindestens zwei Wertpapiere");

        var fonds = new BoersenFonds
        {
            Art = art,
            Takt = takt.Schluessel,
            TaktName = takt.Name,
            Von = Begrenzt(d["von"], 0, 4e9),
            Bis = Begrenzt(d["bis"], 0, 4e9),
            TakteLernen = Ganz(d["takteLernen"], 0, 1_000_000),
            TaktePruefen = Ganz(d["taktePruefen"], 0, 1_000_000),
            Waehrung = s.Settings.Currency,
            Start = Begrenzt(d["start"], 0, 1e12),
            Einsatz = Begrenzt(d["einsatz"], 0, 1e12),
            Stufen = Ganz(d["stufen"], 1, 10),
            Verlust = Begrenzt(d["verlust"], 0, 100),
            VerkaufAnteil = Begrenzt(d["verkaufAnteil"], 1, 100),
            Satz = Kurz(Text(d, "satz"), 200) ?? "",
            Umschichtung = Kurz(Text(d, "umschichtung"), 40),
            UmschichtungName = Kurz(Text(d, "umschichtungName"), 80),
            UmschichtungErklaerung = Kurz(Text(d, "umschichtungErklaerung"), 400),
            Papiere = papiere,
            Lern = ZahlenLesen(d["lern"]),
            Pruefung = ZahlenLesen(d["pruefung"]),
            Notiz = Kurz(Text(d, "notiz"), 300),
        };

        (string, long) auftrag;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            if (s.Fonds.Count >= MaxFonds)
                throw new BoersenFehler($"Höchstens {MaxFonds} Fonds – lösche zuerst einen alten");
            // Der Zähler steht im Spielstand und wird nicht aus der Liste errechnet: So bekommt
            // auch nach dem Löschen kein zweiter Fonds dieselbe Nummer.
            s.FondsZaehler = Math.Max(s.FondsZaehler, s.Fonds.Count == 0 ? 0 : s.Fonds.Max(f => f.Nummer)) + 1;
            fonds.Nummer = s.FondsZaehler;
            fonds.Name = $"Fonds {fonds.Nummer}";
            fonds.Id = NeueId();
            fonds.Created = BoersenKurse.Jetzt();
            s.Fonds.Add(fonds);
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = fonds.Id, nummer = fonds.Nummer, name = fonds.Name };
    }

    public async Task FondsLoeschenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            if (s.Fonds.RemoveAll(f => f.Id == id) == 0) throw new BoersenFehler("Fonds nicht gefunden");
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    /// <summary>
    /// Merkt sich, dass aus einem Fonds Agenten angelegt wurden. Die Agenten selbst legt die
    /// Oberfläche über den gewöhnlichen Weg an (/boerse/api/agent), einen je Wertpapier – damit für
    /// sie dieselben Prüfungen gelten wie für jeden anderen Agenten und diese Prüfungen nicht an
    /// zwei Stellen stehen.
    /// </summary>
    public async Task<object> FondsAngelegtAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        int wievielmal;
        lock (e)
        {
            var f = s.Fonds.FirstOrDefault(x => x.Id == id) ?? throw new BoersenFehler("Fonds nicht gefunden");
            f.Angelegt++;
            wievielmal = f.Angelegt;
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { angelegt = wievielmal };
    }

    private static BoersenFondsZahlen? ZahlenLesen(JsonNode? n) => n is not JsonObject o ? null : new BoersenFondsZahlen
    {
        Endwert = Begrenzt(o["endwert"], -1e12, 1e12),
        Ertrag = Begrenzt(o["ertrag"], -1e6, 1e6),
        Halten = Begrenzt(o["halten"], -1e12, 1e12),
        HaltenErtrag = Begrenzt(o["haltenErtrag"], -1e6, 1e6),
        Rueckschlag = Begrenzt(o["rueckschlag"], 0, 100),
        Kaeufe = Ganz(o["kaeufe"], 0, 1_000_000),
        Verkaeufe = Ganz(o["verkaeufe"], 0, 1_000_000),
        Notbremsen = Ganz(o["notbremsen"], 0, 1_000_000),
        Umschichtungen = Ganz(o["umschichtungen"], 0, 1_000_000),
    };

    /// <summary>
    /// Eine Zahl aus der Oberfläche, auf einen Bereich gestutzt. Was keine Zahl ist, wird zu 0
    /// statt zu einem Fehler: Ein Fonds ist eine Aufzeichnung, da soll ein fehlendes Feld nicht das
    /// Speichern verhindern, nachdem das Training eine halbe Minute gerechnet hat.
    /// </summary>
    private static double Begrenzt(JsonNode? n, double von, double bis)
    {
        if (n is not JsonValue v || !v.TryGetValue<double>(out var x)) return 0;
        if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
        return Math.Round(Math.Clamp(x, von, bis), 4);
    }

    private static int Ganz(JsonNode? n, int von, int bis) => (int)Begrenzt(n, von, bis);
}
