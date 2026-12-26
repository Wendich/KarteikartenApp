using System.Globalization;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Vorlagen für den KI-Agenten: eine Einstellung unter einem Namen aufheben und später wieder laden.
//
// Warum im Spielstand und nicht im Browser: Eine Vorlage entsteht meistens nach einem Probelauf,
// der eine halbe Minute gerechnet hat. Sie darf nicht verschwinden, nur weil der Browser aufgeräumt
// oder das Gerät gewechselt wird. Gespeichert wird ausschließlich, was der Nutzer eingestellt hat
// (Art, Sätze, Geld, Stufen, die Einstellungen der beiden Lerner, dazu Takt und Zeitraum des
// Probelaufs) – nichts Gelerntes und kein Bestand. Eine Vorlage ist also kein Agent: Sie handelt
// nicht und taucht im Motor nirgends auf.
//
// Gegenstück in der Oberfläche: wwwroot/boerse/spiel/agent.js (Abschnitt „Vorlagen“).
public sealed partial class BoersenSpiel
{
    private const int MaxVorlagen = 40;

    /// <summary>
    /// Vorlage anlegen oder ändern. Eine vorhandene wird überschrieben, wenn ihre „id“ mitkommt
    /// oder wenn schon eine Vorlage genauso heißt – so legt zweimaliges Speichern unter demselben
    /// Namen keine zweite an.
    /// </summary>
    public async Task<object> VorlageAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var id = Text(d, "id");

        var name = (Text(d, "name") ?? "").Trim();
        if (name.Length == 0) throw new BoersenFehler("Gib der Vorlage einen Namen");
        if (name.Length > 60) name = name[..60];

        var typ = Text(d, "typ") switch { "q" => "q", "lernen" => "lernen", _ => "saetze" };
        // Die Sätze werden gelesen wie beim Agenten – eine unlesbare Vorlage wäre später eine böse
        // Überraschung. Pflicht sind sie nicht: Der Q-Lerner kommt ganz ohne aus.
        var saetze = (SaetzeLesen(d["saetze"], pflicht: false) ?? []).Select(r => r.Satz).ToList();

        var betrag = Zahl(d["amount"], "Einsatz je Stufe", pflicht: false) ?? 100;
        if (betrag is < 1 or > 1e9) throw new BoersenFehler("Der Einsatz je Stufe muss zwischen 1 und einer Milliarde liegen");
        var stufen = (int)(Zahl(d["maxSteps"], "Stufen", pflicht: false) ?? 3);
        if (stufen is < 1 or > 10) throw new BoersenFehler("Stufen: 1 bis 10");
        var verkaufAnteil = Zahl(d["verkaufAnteil"], "Verkaufsanteil", pflicht: false) ?? 100;
        if (verkaufAnteil is < 1 or > 100)
            throw new BoersenFehler("Der Verkaufsanteil muss zwischen 1 und 100 Prozent liegen");

        var takt = d["takt"] is null ? null : BoersenTakt.Lesen(Text(d, "takt")).Schluessel;
        // positiv: false – 0 heißt „in dieser Vorlage ist kein Startguthaben hinterlegt“ und ist
        // gültig, wie die Prüfung in der nächsten Zeile selbst zulässt (sie fängt erst unter 0 an).
        // Ohne das warf Zahl() vorher „Startguthaben muss größer 0 sein“, und das Aufheben einer
        // Vorlage mit leerem Feld scheiterte. Dieselbe Regel wie bei der Kaufspanne: Steht hinter
        // dem Aufruf ein „?? 0“, muss positiv: false dabeistehen.
        var startGeld = Zahl(d["start"], "Startguthaben", pflicht: false, positiv: false) ?? 0;
        if (startGeld is < 0 or > 1e12) throw new BoersenFehler("Das Startguthaben ist zu groß");
        var vorlage = new BoersenVorlage
        {
            Name = name, Typ = typ, Saetze = saetze,
            Amount = Math.Round(betrag, 2), MaxSteps = stufen, VerkaufAnteil = verkaufAnteil,
            Mode = Text(d, "mode") == "auto" ? "auto" : "ask",
            Lernen = LernenLesen(d["lernen"]) ?? new BoersenLernen(),
            Q = QLesen(d["q"]) ?? new BoersenQLernen(),
            Start = Math.Round(startGeld, 2), Takt = takt,
            Stufenprofil = BoersenStufen.ProfilOder(Text(d, "stufenprofil")).Id is var pid && pid.StartsWith("eigen:") ? pid : "",
            Von = Datum(Text(d, "von")), Bis = Datum(Text(d, "bis")),
            Symbol = Text(d, "symbol") is string sym && sym.Length is > 0 and <= 40 ? sym : null,
            SymbolName = Kurz(Text(d, "symbolName"), 80),
            // Die Liste eines Korbs. Geprüft wie jedes Symbol, höchstens sechs – mehr rechnet das
            // Korb-Training ohnehin nicht (BoersenKorbLauf.MaxKorb).
            Symbole = [.. (d["symbole"] as JsonArray ?? [])
                .Select(x => x?.GetValue<string>() ?? "")
                .Where(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 40)
                .Select(BoersenKurse.SymbolPruefen)
                .Distinct()
                .Take(BoersenKorbLauf.MaxKorb)],
            Notiz = Kurz(Text(d, "notiz"), 200),
        };
        // Was der Lern-Agent zuletzt geschätzt hat, gehört zu seinem Agenten, nicht zur Vorlage.
        vorlage.Lernen.Stand = null; vorlage.Lernen.Gelernt = null; vorlage.Lernen.Hinweis = null;
        vorlage.Q.Gelernt = null; vorlage.Q.Lage = null; vorlage.Q.Aktion = null;
        vorlage.Q.Werte = null; vorlage.Q.Hinweis = null;
        // Die Art steht in „typ“; damit eine geladene Vorlage sofort stimmt, passt der Schalter dazu.
        vorlage.Lernen.Aktiv = typ == "lernen";

        (string, long) auftrag;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var alt = s.Vorlagen.FirstOrDefault(v => v.Id == id)
                ?? s.Vorlagen.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (alt is null)
            {
                if (s.Vorlagen.Count >= MaxVorlagen)
                    throw new BoersenFehler($"Höchstens {MaxVorlagen} Vorlagen – lösche zuerst eine alte");
                vorlage.Id = NeueId();
                vorlage.Created = BoersenKurse.Jetzt();
                s.Vorlagen.Add(vorlage);
            }
            else
            {
                vorlage.Id = alt.Id;
                vorlage.Created = alt.Created;
                s.Vorlagen[s.Vorlagen.IndexOf(alt)] = vorlage;
            }
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { id = vorlage.Id, name = vorlage.Name };
    }

    public async Task VorlageLoeschenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            if (s.Vorlagen.RemoveAll(v => v.Id == id) == 0) throw new BoersenFehler("Vorlage nicht gefunden");
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    /// <summary>Ein Datum „2024-01-31“ – alles andere wird verworfen, statt den Stand zu verschmutzen.</summary>
    private static string? Datum(string? s) =>
        s is { Length: 10 } && DateOnly.TryParse(s, CultureInfo.InvariantCulture, out var d) ? d.ToString("yyyy-MM-dd") : null;

    private static string? Kurz(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= max ? s.Trim() : s.Trim()[..max];
}
