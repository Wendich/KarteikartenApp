using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Tiefentraining: dieselbe Rechnung und dieselben Stellschrauben wie im Kauftraining, nur gründlicher.
///
/// <para>Es ist mit Absicht keine zweite Rechnung. <see cref="An"/> ändert nur zwei Dinge: Der Lerner
/// unterscheidet 200 statt 45 Kursbilder (<see cref="BoersenGrenzen"/>), und die Suche probiert je
/// Stellschraube mehr Werte (<see cref="Wahl"/>) sowie einige davon in jeder Kombination. Jede
/// Verbesserung am Kauftraining gilt damit auch hier.</para>
///
/// <para><b>Eigenes Programm auf CPU 2.</b> Der Server hat zwei CPUs, jede mit eigenem Speicher (Knoten 0
/// und 1). Die Website läuft auf der ersten. Ein Tiefentraining startet deshalb diese App ein zweites Mal
/// mit <c>--tiefentraining</c>, von Anfang an festgesetzt auf die CPU von Knoten 1 – so liegt auch ihr
/// Speicher dort, und das Aufräumen großer Tabellen hält die Website nicht an. Der niedrigste Vorrang
/// lässt dem Sprachmodell, das ebenfalls dort rechnet, die Vorfahrt.</para>
/// </summary>
internal static class BoersenTief
{
    public const string Schalter = "--tiefentraining";
    private const string Nutzer = "tief";                  // Name im Rechenprogramm; der echte bleibt draußen
    private const string KnotenDatei = "/sys/devices/system/node/node1/cpulist";

    /// <summary>Zwei Tiefentrainings dürfen zugleich rechnen, weitere warten.</summary>
    private static readonly SemaphoreSlim Plaetze = new(2, 2);

    /// <summary>true nur im Rechenprogramm.</summary>
    public static bool An { get; private set; }

    /// <summary>Die Werteliste für diesen Lauf: die gewöhnliche oder die längere.</summary>
    public static T Wahl<T>(T gewoehnlich, T tief) => An ? tief : gewoehnlich;

    /// <summary>Wo der Fortschritt eines Laufs steht – je Lauf ein eigener, sonst teilten sich zwei einen Balken.</summary>
    public static string Schluessel(string nutzer, string lauf) => $"{nutzer}|tief|{lauf}";

    private static bool Gewuenscht(JsonObject d) => d["tief"] is JsonValue w && w.TryGetValue<bool>(out var t) && t;

    // ───────────────────────────── Auf der Seite der Website ─────────────────────────────

    /// <summary>Ruft die Rechnung auf – im eigenen Programm, wenn die Seite „tief“ mitschickt, sonst wie immer.</summary>
    public static async Task<object?> Rechnen(BoersenSpiel spiel, string nutzer, string art, JsonObject d,
        CancellationToken ende = default)
    {
        if (!Gewuenscht(d)) return await Aufrufen(spiel, nutzer, art, d);

        var lauf = d["lauf"] is JsonValue l && l.TryGetValue<string>(out var t) && t.Length is > 0 and <= 16
            && t.All(char.IsAsciiLetterOrDigit) ? t : "einzel";
        var balken = Schluessel(nutzer, lauf);
        BoersenFortschritt.Starten(balken, 1, "Tiefentraining", "wartet auf einen freien Platz – zwei Läufe rechnen schon");
        try
        {
            await Plaetze.WaitAsync(ende);
            try
            {
                BoersenFortschritt.Starten(balken, 1, "Tiefentraining", "Rechenprogramm auf CPU 2 starten");
                var auftrag = new JsonObject
                {
                    ["art"] = art, ["d"] = d.DeepClone(),
                    ["einstellungen"] = JsonSerializer.SerializeToNode(await spiel.EinstellungenAsync(nutzer)),
                };
                return await Starten(auftrag, balken, ende);
            }
            finally { Plaetze.Release(); }
        }
        finally { BoersenFortschritt.Fertig(balken); }
    }

    private static async Task<JsonNode> Starten(JsonObject auftrag, string balken, CancellationToken ende)
    {
        var selbst = Environment.ProcessPath ?? "dotnet";
        var info = new ProcessStartInfo { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        // taskset setzt die CPU, bevor .NET anläuft: Erst dadurch legt es seinen Speicher auf deren Knoten an.
        var cpus = Environment.GetEnvironmentVariable("BLUEPRINTHUB_TIEF_CPUS")
            ?? (File.Exists(KnotenDatei) ? (await File.ReadAllTextAsync(KnotenDatei, ende)).Trim() : "");
        if (cpus.Length > 0 && File.Exists("/usr/bin/taskset") && File.Exists("/usr/bin/nice"))
        {
            info.FileName = "/usr/bin/taskset";
            foreach (var a in new[] { "--cpu-list", cpus, "/usr/bin/nice", "-n", "19", selbst }) info.ArgumentList.Add(a);
        }
        else info.FileName = selbst;
        if (Path.GetFileNameWithoutExtension(selbst) == "dotnet") info.ArgumentList.Add(typeof(BoersenTief).Assembly.Location);
        info.ArgumentList.Add(Schalter);

        using var p = Process.Start(info) ?? throw new BoersenFehler("Das Rechenprogramm ließ sich nicht starten");
        try
        {
            await p.StandardInput.WriteLineAsync(auftrag.ToJsonString().AsMemory(), ende);
            JsonNode? ergebnis = null;
            // Je Zeile ein Kennbuchstabe: F = Fortschritt, E = Ergebnis, X = Fehlermeldung für den Nutzer
            while (await p.StandardOutput.ReadLineAsync(ende) is string zeile)
            {
                if (zeile.StartsWith("F ")) BoersenFortschritt.Uebernehmen(balken, JsonNode.Parse(zeile[2..]));
                else if (zeile.StartsWith("E ")) ergebnis = JsonNode.Parse(zeile[2..]);
                else if (zeile.StartsWith("X ")) throw new BoersenFehler(zeile[2..]);
            }
            return ergebnis ?? throw new BoersenFehler("Das Tiefentraining ist abgebrochen – bitte noch einmal starten");
        }
        finally
        {
            // Seite geschlossen oder Fehler: nicht unbemerkt weiterrechnen
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }

    private static Task<object> Aufrufen(BoersenSpiel s, string nutzer, string art, JsonObject d) => art switch
    {
        "kursanalyse" => s.KursAnalyseAsync(nutzer, d),
        "training" => s.TrainingAsync(nutzer, d),
        "automatik" => s.TrainingAutomatikAsync(nutzer, d),
        "weitertraining" => s.WeiterTrainingAsync(nutzer, d),
        "korbtraining" => s.KorbTrainingAsync(nutzer, d),
        "korbautomatik" => s.KorbAutomatikAsync(nutzer, d),
        _ => throw new BoersenFehler("Unbekannte Rechnung"),
    };

    // ───────────────────────────── Im Rechenprogramm ─────────────────────────────

    /// <summary>Liest einen Auftrag von der Eingabe, rechnet ihn und schreibt Fortschritt und Ergebnis hinaus.</summary>
    public static async Task ArbeiterAsync()
    {
        An = true;
        MischLast.Kerne = Math.Clamp(Environment.ProcessorCount / 2, 1, 48);
        var aus = Console.Out;
        var auftrag = (JsonObject)JsonNode.Parse(await Console.In.ReadLineAsync() ?? "{}")!;
        // Schließt die Website die Leitung, ist niemand mehr da, der das Ergebnis haben will.
        _ = Task.Run(async () => { while (await Console.In.ReadLineAsync() is not null) { } Environment.Exit(1); });
        var spiel = BoersenSpiel.NurRechnen(Nutzer, auftrag["einstellungen"].Deserialize<BoersenEinstellungen>() ?? new());
        var arbeit = Task.Run(() => Aufrufen(spiel, Nutzer, (string)auftrag["art"]!, (JsonObject)auftrag["d"]!));
        var zuletzt = "";
        while (await Task.WhenAny(arbeit, Task.Delay(500)) != arbeit)
        {
            var stand = JsonSerializer.Serialize(BoersenFortschritt.Lesen(Nutzer), JsonSerializerOptions.Web);
            if (stand != zuletzt && stand != "null") await aus.WriteLineAsync("F " + (zuletzt = stand));
        }
        try { await aus.WriteLineAsync("E " + JsonSerializer.Serialize(await arbeit, JsonSerializerOptions.Web)); }
        catch (Exception ex) when (ex is BoersenFehler or ArgumentException or KursdienstPause or InvalidOperationException)
        { await aus.WriteLineAsync("X " + ex.Message.ReplaceLineEndings(" ")); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        { await aus.WriteLineAsync("X Kursdienst gerade nicht erreichbar"); }
        await aus.FlushAsync();
        Environment.Exit(0);
    }
}
