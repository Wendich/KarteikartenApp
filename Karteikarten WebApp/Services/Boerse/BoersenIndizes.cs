using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Indizes neben den großen aus indizes.json: die Krypto-Päckchen (krypto-indizes.json, erzeugt mit deploy/boerse/krypto_indizes.py) und die, die sich
/// Spieler selbst zusammenstellen. Beide stehen überall zur Wahl, wo ein Index gewählt wird, zählen aber nicht zu „Alle Indizes gemischt“.
/// </summary>
public sealed partial class BoersenSpiel
{
    /// <param name="Weg">Gelöscht oder durch eine geänderte Fassung ersetzt. Bleibt lesbar, weil ein laufender Massentest oder ein Meister aus Live noch darauf zeigen kann.</param>
    private sealed record EigenerIndex(string Id, string Nutzer, string Name, List<string[]> Werte, bool Weg = false);

    private const int IndizesJeNutzer = 50, WerteJeIndex = 600;
    private static readonly string EigeneDatei = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "boersen-indizes", "eigene.json");
    private static readonly Lock EigeneSchloss = new();
    private static List<EigenerIndex>? _eigene;

    private static List<EigenerIndex> Eigene()
    {
        lock (EigeneSchloss) return _eigene ??= File.Exists(EigeneDatei) ? JsonSerializer.Deserialize<List<EigenerIndex>>(File.ReadAllText(EigeneDatei)) ?? [] : [];
    }

    private List<EigenerIndex> KryptoIndizes()
    {
        using var raum = scopes.CreateScope();
        var pfad = Path.Combine(raum.ServiceProvider.GetRequiredService<IWebHostEnvironment>().WebRootPath, "boerse", "spiel", "krypto-indizes.json");
        if (!File.Exists(pfad)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(pfad));
        return [.. doc.RootElement.GetProperty("indizes").EnumerateArray().Select(i => new EigenerIndex(i.GetProperty("id").GetString()!, "", i.GetProperty("name").GetString()!,
            [.. i.GetProperty("werte").EnumerateArray().Select(w => new[] { w[0].GetString()!, w[1].GetString()! })]))];
    }

    /// <summary>Krypto oder eigener Index zu dieser Kennung, sonst null.</summary>
    private (string Name, List<(string Symbol, string Name)> Werte)? WeitererIndex(string id)
    {
        EigenerIndex? x;
        if (id.StartsWith("krypto-")) x = KryptoIndizes().FirstOrDefault(i => i.Id == id);
        else lock (EigeneSchloss) x = Eigene().FirstOrDefault(i => i.Id == id);
        return x is null ? null : (x.Name, [.. x.Werte.Select(w => (w[0], w[1]))]);
    }

    /// <summary>Für die Auswahl: Stufe 4 = Krypto, 5 = eigene.</summary>
    private IEnumerable<(string Id, string Name, int Stufe, int Anzahl)> WeitereIndizes(string nutzer)
    {
        foreach (var i in KryptoIndizes()) yield return (i.Id, i.Name, 4, i.Werte.Count);
        EigenerIndex[] meine;
        lock (EigeneSchloss) meine = [.. Eigene().Where(i => i.Nutzer == nutzer && !i.Weg)];
        foreach (var i in meine) yield return (i.Id, i.Name, 5, i.Werte.Count);
    }

    /// <summary>Mit allen Werten: für das Fenster „Eigene Indizes“, die Zufallsaktien und Live.</summary>
    public object EigeneIndizes(string nutzer)
    {
        static object Zeigen(EigenerIndex i) => new { id = i.Id, name = i.Name, werte = i.Werte };
        lock (EigeneSchloss) return new { krypto = KryptoIndizes().Select(Zeigen).ToArray(), eigene = Eigene().Where(i => i.Nutzer == nutzer && !i.Weg).OrderBy(i => i.Name).Select(Zeigen).ToArray() };
    }

    /// <summary>Legt einen eigenen Index an oder ändert ihn. Andere Aktien ergeben eine neue Kennung: Wer mit der alten rechnet, behält seine Liste.</summary>
    public object IndexSpeichern(string nutzer, JsonObject d)
    {
        var name = (Text(d, "name") ?? "").Trim();
        if (name.Length is 0 or > 60) throw new BoersenFehler("Gib dem Index einen Namen mit höchstens 60 Zeichen");
        var werte = (d["werte"] as JsonArray ?? []).OfType<JsonArray>().Where(w => w.Count > 0).Select(w =>
        {
            var symbol = BoersenKurse.SymbolPruefen(w[0] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);
            var n = w.Count > 1 && w[1] is JsonValue v2 && v2.TryGetValue<string>(out var t) && t.Trim().Length > 0 ? t.Trim() : symbol;
            return new[] { symbol, n.Length > 80 ? n[..80] : n };
        }).DistinctBy(w => w[0]).ToList();
        if (werte.Count is 0 or > WerteJeIndex) throw new BoersenFehler($"Ein Index braucht 1 bis {WerteJeIndex} Wertpapiere");
        var id = Text(d, "id");
        lock (EigeneSchloss)
        {
            var neu = Eigene().ToList();
            if (neu.Any(i => i.Nutzer == nutzer && !i.Weg && i.Id != id && string.Equals(i.Name, name, StringComparison.CurrentCultureIgnoreCase))) throw new BoersenFehler($"Einen Index „{name}“ hast du schon");
            var stelle = string.IsNullOrEmpty(id) ? -1 : neu.FindIndex(i => i.Id == id && i.Nutzer == nutzer && !i.Weg);
            if (!string.IsNullOrEmpty(id) && stelle < 0) throw new BoersenFehler("Diesen Index gibt es nicht mehr");
            if (stelle < 0 && neu.Count(i => i.Nutzer == nutzer && !i.Weg) >= IndizesJeNutzer) throw new BoersenFehler($"Höchstens {IndizesJeNutzer} eigene Indizes");
            if (stelle >= 0 && neu[stelle].Werte.Select(w => w[0]).SequenceEqual(werte.Select(w => w[0]))) neu[stelle] = neu[stelle] with { Name = name, Werte = werte };
            else
            {
                if (stelle >= 0) neu[stelle] = neu[stelle] with { Weg = true };
                id = "eigen-" + Guid.NewGuid().ToString("N")[..12];
                neu.Add(new(id, nutzer, name, werte));
            }
            EigeneSichern(neu);
        }
        return new { id, name };
    }

    public object IndexLoeschen(string nutzer, JsonObject d)
    {
        var id = Text(d, "id");
        lock (EigeneSchloss)
        {
            var neu = Eigene().ToList();
            var stelle = neu.FindIndex(i => i.Id == id && i.Nutzer == nutzer && !i.Weg);
            if (stelle < 0) throw new BoersenFehler("Diesen Index gibt es nicht mehr");
            neu[stelle] = neu[stelle] with { Weg = true };
            EigeneSichern(neu);
        }
        return new { ok = true };
    }

    /// <summary>Erst daneben schreiben, dann tauschen: Ein Abbruch lässt die alte Datei heil. Der Speicher folgt erst danach.</summary>
    private static void EigeneSichern(List<EigenerIndex> neu)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(EigeneDatei)!);
        File.WriteAllText(EigeneDatei + ".neu", JsonSerializer.Serialize(neu));
        File.Move(EigeneDatei + ".neu", EigeneDatei, true);
        _eigene = neu;
    }
}
