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

    /// <summary>Was ein laufendes Duell schon ergeben hat (Meister fertig, Herausforderer rechnet noch), je Balken.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonNode> Zwischen = new();

    /// <summary>Die Eingabe der laufenden Rechenprogramme, je Balken.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, StreamWriter> Eingaben = new();
    private const string EndeWort = "ENDE";

    /// <summary>„Zum Ende kommen“: im Tiefentraining an das Rechenprogramm weitergeben, sonst gilt es gleich hier.</summary>
    public static async Task<object> BeendenAsync(string nutzer, JsonObject d)
    {
        if (d["lauf"] is not JsonValue l || !l.TryGetValue<string>(out var lauf) || lauf.Length == 0)
            return BoersenFortschritt.Beenden(nutzer) ? new { ok = true } : throw new BoersenFehler("Gerade läuft keine Rechnung");
        if (!Eingaben.TryGetValue(Schluessel(nutzer, lauf), out var ein)) throw new BoersenFehler("Diese Rechnung hat noch nicht begonnen oder ist schon fertig");
        try { await ein.WriteLineAsync(EndeWort); await ein.FlushAsync(); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { throw new BoersenFehler("Diese Rechnung ist gerade fertig geworden"); }
        return new { ok = true };
    }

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
                return await Starten(auftrag, balken, KnotenDatei, ende);
            }
            finally { Plaetze.Release(); }
        }
        finally { BoersenFortschritt.Fertig(balken); }
    }

    /// <summary>Eine Rechnung von Massentest oder Live im eigenen Programm auf den Kernen seines Platzes.</summary>
    public static async Task<JsonNode> ImProgramm(BoersenEinstellungen einstellungen, JsonObject d, string kurse, bool tief, int platz, string balken, CancellationToken ende, string art, Action<JsonNode>? teil = null)
    {
        BoersenFortschritt.Starten(balken, 1, "Rechnung", "startet");
        try { platz = await PlatzNehmenAsync(platz, art, ende); }
        catch { BoersenFortschritt.Fertig(balken); throw; }
        try
        {
            var auftrag = new JsonObject
            {
                ["art"] = art, ["d"] = d.DeepClone(), ["kauf"] = !tief, ["kurse"] = kurse,
                ["einstellungen"] = JsonSerializer.SerializeToNode(einstellungen),
            };
            return await Starten(auftrag, balken, tief ? KnotenDatei : KnotenDatei.Replace("node1", "node0"), ende,
                platz >= 0 ? RechenPlaetze[platz] : null, teil);
        }
        finally { PlatzFrei(platz, art); BoersenFortschritt.Fertig(balken); }
    }

    /// <summary>Kerne je Rechnung und Kerne von CPU 1, die der Website bleiben.</summary>
    private const int KerneJePlatz = 4, KerneFuerWebsite = 16;

    /// <summary>
    /// Die Plätze für Massentest und Live, je vier Kerne: erst CPU 1 ohne die Kerne der Website, dann ganz CPU 2.
    ///
    /// <para>Gemessen am 27.12.2026 auf CPU 2 (Aktien je Stunde): Kauf 2 × 24 Kerne 1469, 4 × 12 2511, 6 × 8 3391, 8 × 6 3995, 12 × 4 4797,
    /// 16 × 3 4665. Tief 2 × 24 1105, 6 × 8 2716, 12 × 4 4010. Viele kleine Rechnungen schlagen wenige große, weil jede
    /// Rechnung Strecken hat, die nur ein Kern abarbeiten kann.</para>
    ///
    /// <para>Seit dem Abend des 27.12.2026 gibt es jeden Platz zweimal. Jeder Kern kann zwei Aufgaben zugleich, eine Rechnung nutzt aber nur eine
    /// (MischLast.Kerne in ArbeiterAsync). Gemessen auf 16 Kernen: 16 Rechnungen in 20,1 statt 31,2 Sekunden, 8 × 2 Kerne 22,7, die Ergebnisse
    /// gleich. Der zweite Platz (Nummer + Hälfte) wird erst vergeben, wenn alle ersten besetzt sind.</para>
    /// </summary>
    public static readonly string[] RechenPlaetze = PlaetzeBauen();

    private static readonly bool[] Belegt = new bool[RechenPlaetze.Length];
    private static readonly Dictionary<string, int> Rechnet = [];
    /// <summary>Wann die letzten Plätze vergeben wurden: Ein frisches Programm hat seinen Speicher noch nicht belegt.</summary>
    private static readonly List<long> Frisch = [];
    /// <summary>
    /// Reicht der Arbeitsspeicher für noch eine Rechnung auf schon besetzten Kernen? Ein Tiefentraining wächst auf 2 bis 4 GB, vierzig davon füllen fast
    /// den ganzen Rechner. Frei bleiben sollen 16 GB, dazu 3 GB für jede Rechnung der letzten Minute. Sparsamere Speicherverwaltung (DOTNET_gcServer=0)
    /// half nicht: gleich viel Speicher, aber 40 bis 70 % langsamer.
    /// </summary>
    private static bool SpeicherReicht()
    {
        Frisch.RemoveAll(x => x < Environment.TickCount64 - 60_000);
        try
        {
            var frei = File.ReadLines("/proc/meminfo").First(x => x.StartsWith("MemAvailable:")).Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
            return long.Parse(frei) / 1048576.0 >= 16 + 3 * Frisch.Count;
        }
        catch (Exception ex) when (ex is IOException or FormatException or InvalidOperationException) { return true; }
    }
    private static readonly LinkedList<(int Wunsch, string Wer, TaskCompletionSource<int> Platz)> Schlange = [];
    /// <summary>Massentest und Live (mit allem, was zu ihm gehört) teilen sich die Plätze.</summary>
    private static string Wer(string art) => art == "massentest" ? art : "live";

    /// <summary>
    /// Massentest und Live können zugleich laufen und wünschen sich dieselben Plätze. Ist der gewünschte besetzt, gibt es den nächsten freien.
    /// Sind alle besetzt, wird gewartet, und ein frei werdender Platz geht an den, der gerade am wenigsten rechnet. So bekommt jeder die
    /// Hälfte, ohne dass sich zwei Rechnungen vier Kerne teilen. Rechnet nur einer, hat er alles.
    /// </summary>
    private static async Task<int> PlatzNehmenAsync(int wunsch, string art, CancellationToken ende)
    {
        if (wunsch < 0 || wunsch >= Belegt.Length) return -1;
        var ich = (Wunsch: wunsch, Wer: Wer(art), Platz: new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (Belegt) { Schlange.AddLast(ich); Verteilen(); }
        using var weg = ende.Register(() => { lock (Belegt) if (Schlange.Remove(ich)) ich.Platz.TrySetCanceled(ende); });
        return await ich.Platz.Task;
    }

    private static void PlatzFrei(int platz, string art)
    {
        if (platz < 0) return;
        lock (Belegt) { Belegt[platz] = false; Rechnet[Wer(art)]--; Verteilen(); }
    }

    /// <summary>Nur unter lock (Belegt).</summary>
    private static void Verteilen()
    {
        while (Schlange.Count > 0 && Belegt.Contains(false))
        {
            var x = Schlange.MinBy(x => Rechnet.GetValueOrDefault(x.Wer));   // bei Gleichstand, wer länger wartet
            var halb = Belegt.Length / 2;
            var platz = Enumerable.Range(0, Belegt.Length).Where(i => !Belegt[i]).OrderBy(i => Belegt[(i + halb) % Belegt.Length]).ThenBy(i => Math.Abs(i % halb - x.Wunsch % halb)).First();
            // Der Partnerplatz rechnet schon: Diesen gibt es nur bei genug Speicher. Weiter geht es, sobald eine Rechnung fertig ist.
            if (Belegt[(platz + halb) % Belegt.Length] && !SpeicherReicht()) return;
            Frisch.Add(Environment.TickCount64);
            Schlange.Remove(x);
            Belegt[platz] = true;
            Rechnet[x.Wer] = Rechnet.GetValueOrDefault(x.Wer) + 1;
            x.Platz.SetResult(platz);
        }
    }

    private static string[] PlaetzeBauen()
    {
        try
        {
            string[] Knoten(string datei, int frei) => !File.Exists(datei) ? [] : File.ReadAllText(datei).Trim().Split(',')
                .SelectMany(x => x.Split('-').Select(int.Parse).ToArray() is [var a, .. var r] ? Enumerable.Range(a, (r.Length > 0 ? r[0] : a) - a + 1) : [])
                // Beide Hälften eines Kerns gehören zusammen; jeder Kern steht dadurch genau einmal da.
                .Select(x => File.ReadAllText($"/sys/devices/system/cpu/cpu{x}/topology/thread_siblings_list").Trim()).Distinct()
                .Skip(frei).Chunk(KerneJePlatz).Where(x => x.Length == KerneJePlatz).Select(x => string.Join(',', x)).ToArray();
            string[] einmal = [.. Knoten(KnotenDatei.Replace("node1", "node0"), KerneFuerWebsite), .. Knoten(KnotenDatei, 0)];
            return [.. einmal, .. einmal];
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// Microsofts eigene .NET-Laufzeit nur für die Rechenprogramme, geholt von deploy/boerse/dotnet_holen.sh. Die aus den Ubuntu-Paketen stürzte am
    /// 27.12.2026 siebenmal mit „Internal CLR error“ ab, die von Microsoft bei 415 Starts nie. Fehlt sie, rechnet alles mit der Laufzeit der Website.
    /// </summary>
    private static readonly string RechenDotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "dotnet", "aktuell", "dotnet");
    private const int Anlaeufe = 3;
    /// <summary>Das Programm wurde von einem Signal beendet, das .NET selbst auslöst: SIGABRT oder SIGSEGV. Fehler in der Rechnung kommen dagegen als „X“-Zeile.</summary>
    private sealed class Absturz(int code) : Exception($"Rechenprogramm abgestürzt (Code {code})");

    /// <summary>Rechnet einen Auftrag. Stürzt das Programm ab, fängt es bis zu zweimal von vorn an, auf demselben Platz und mit demselben Seed.</summary>
    private static async Task<JsonNode> Starten(JsonObject auftrag, string balken, string knoten, CancellationToken ende, string? kerne = null, Action<JsonNode>? teil = null)
    {
        var gemeldet = 0;
        for (var anlauf = 1; ; anlauf++)
        {
            // Ein neuer Anlauf rechnet dieselben Versuche in derselben Reihenfolge. Was schon gemeldet ist, darf nicht doppelt zählen.
            var stelle = 0;
            try { return await EinAnlauf(auftrag, balken, knoten, ende, kerne, teil is null ? null : t => { if (++stelle > gemeldet) { gemeldet = stelle; teil(t); } }); }
            catch (Absturz ex)
            {
                await Console.Error.WriteLineAsync($"Börse: {ex.Message}, {balken}, Anlauf {anlauf} von {Anlaeufe}");
                if (anlauf >= Anlaeufe) throw new BoersenFehler("Das Rechenprogramm ist mehrmals abgestürzt – bitte noch einmal starten");
                await Task.Delay(1000 * anlauf, ende);
            }
        }
    }

    private static async Task<JsonNode> EinAnlauf(JsonObject auftrag, string balken, string knoten, CancellationToken ende, string? kerne, Action<JsonNode>? teil)
    {
        var selbst = File.Exists(RechenDotnet) ? RechenDotnet : Environment.ProcessPath ?? "dotnet";
        var info = new ProcessStartInfo { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        // taskset setzt die CPU, bevor .NET anläuft: Erst dadurch legt es seinen Speicher auf deren Knoten an.
        var cpus = kerne ?? (knoten == KnotenDatei ? Environment.GetEnvironmentVariable("BLUEPRINTHUB_TIEF_CPUS") : null)
            ?? (File.Exists(knoten) ? (await File.ReadAllTextAsync(knoten, ende)).Trim() : "");
        if (cpus.Length > 0 && File.Exists("/usr/bin/taskset") && File.Exists("/usr/bin/nice"))
        {
            info.FileName = "/usr/bin/taskset";
            // Von Hand Gestartetes geht Massentest und Live vor, beides dem Sprachmodell nach.
            foreach (var a in new[] { "--cpu-list", cpus, "/usr/bin/nice", "-n", kerne is null ? "10" : "19", selbst }) info.ArgumentList.Add(a);
        }
        else info.FileName = selbst;
        if (Path.GetFileNameWithoutExtension(selbst) == "dotnet") info.ArgumentList.Add(typeof(BoersenTief).Assembly.Location);
        info.ArgumentList.Add(Schalter);

        using var p = Process.Start(info) ?? throw new BoersenFehler("Das Rechenprogramm ließ sich nicht starten");
        try
        {
            try
            {
                await p.StandardInput.WriteLineAsync(auftrag.ToJsonString().AsMemory(), ende);
                await p.StandardInput.FlushAsync(ende);
            }
            catch (IOException) { /* schon beim Anlaufen abgestürzt, das zeigt gleich der Code */ }
            Eingaben[balken] = p.StandardInput;
            JsonNode? ergebnis = null;
            // Je Zeile ein Kennbuchstabe: F = Fortschritt, Z = Zwischenergebnis, T = ein fertiger Teil, E = Ergebnis, X = Fehlermeldung für den Nutzer
            while (await p.StandardOutput.ReadLineAsync(ende) is string zeile)
            {
                if (zeile.StartsWith("F ")) BoersenFortschritt.Uebernehmen(balken, JsonNode.Parse(zeile[2..]));
                else if (zeile.StartsWith("Z ")) Zwischen[balken] = JsonNode.Parse(zeile[2..])!;
                else if (zeile.StartsWith("T ")) teil?.Invoke(JsonNode.Parse(zeile[2..])!);
                else if (zeile.StartsWith("E ")) ergebnis = JsonNode.Parse(zeile[2..]);
                else if (zeile.StartsWith("X ")) throw new BoersenFehler(zeile[2..]);
            }
            if (ergebnis is null)
            {
                await p.WaitForExitAsync(ende);
                if (p.ExitCode is 134 or 139) throw new Absturz(p.ExitCode);
            }
            return ergebnis ?? throw new BoersenFehler("Die Rechnung ist abgebrochen – bitte noch einmal starten");
        }
        finally
        {
            Zwischen.TryRemove(balken, out _);
            Eingaben.TryRemove(balken, out _);
            // Seite geschlossen oder Fehler: nicht unbemerkt weiterrechnen
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }

    private static Task<object> Aufrufen(BoersenSpiel s, string nutzer, string art, JsonObject d) => art switch
    {
        "kursanalyse" => s.KursAnalyseAsync(nutzer, d),
        "training" => s.TrainingAsync(nutzer, d),
        "automatik" => s.TrainingAutomatikAsync(nutzer, d),
        "korbtraining" => s.KorbTrainingAsync(nutzer, d),
        "korbautomatik" => s.KorbAutomatikAsync(nutzer, d),
        "duell" => DuellAsync(s, nutzer, d),
        "meisterfonds" => MeisterFondsAsync(s, nutzer, d),
        "massentest" => MassentestAsync(s, nutzer, d),
        "tagestraining" => s.TagesschrittAsync(nutzer, d),
        _ => throw new BoersenFehler("Unbekannte Rechnung"),
    };

    // ───────────────────────────── Im Rechenprogramm ─────────────────────────────

    /// <summary>Ein Versuch oder eine Prüfung im Massentest (BoersenMassentest). „bisTs“ ist der letzte Kurstag, „pruefTage“ die Länge des Prüfteils statt eines Drittels.</summary>
    private static async Task<object> MassentestAsync(BoersenSpiel s, string nutzer, JsonObject d)
    {
        BoersenSpiel.MessEnde = DateTimeOffset.FromUnixTimeSeconds(d["bisTs"]!.GetValue<long>());
        BoersenSpiel.MessPruefTage = d["pruefTage"]?.GetValue<int>() ?? 0;
        BoersenSpiel.MessWegMerken = true;
        var (voll, teile) = (d["voll"]?.GetValue<bool>() == true, d["teile"]?.GetValue<int>() ?? 1);
        foreach (var x in new[] { "bisTs", "pruefTage", "voll", "teile" }) d.Remove(x);
        var roh = JsonSerializer.SerializeToNode(await s.TrainingAutomatikAsync(nutzer, d), JsonSerializerOptions.Web)!;
        var z = BoersenSpiel.ZeileLesen(roh, (string)d["symbol"]!, "", 0);
        var t = roh["training"]!;
        return new { pruef = z.Pruef, halten = z.Halten, handel = z.Handel, name = z.Name, fair = z.Fair, teile = Teile(BoersenSpiel.MessWeg ?? [], teile), fonds = voll ? FondsDaten(t) : null, diagramm = voll ? t["diagramm"] : null, grundstock = t["grundstock"] is not null };
    }

    /// <summary>Abstand zum Halten in jedem Monat des Prüfteils, der neueste zuerst. Die Stücke sind gleich lang, rund 30 Tage. Leer, wenn es zu wenige Kurse sind.</summary>
    private static double[]? Monate(List<(double Ts, double Wert, double Anteil, double Kurs)> weg, double grundstock)
    {
        if (weg.Count < 2) return null;
        var teile = Teile(weg, Math.Max(1, (int)Math.Round((weg[^1].Ts - weg[0].Ts) / 86400 / 30.4)));
        // Der Grundstock ist selbst Halten, deshalb zählt vom Abstand nur der Teil des Lerners.
        return teile.Length == 0 ? null : [.. teile.Reverse().Select(x => Math.Round((1 - grundstock / 100) * (x[0] - x[1]), 2))];
    }

    /// <summary>Den Prüfteil in gleich lange Stücke: je Stück, was der Lerner machte, was Halten brachte (Prozent) und welcher Teil seines Geldes im
    /// Mittel im Markt war. Ohne Grundstock, der ist einfaches Halten und lässt sich danach dazurechnen.</summary>
    private static double[][] Teile(List<(double Ts, double Wert, double Anteil, double Kurs)> weg, int zahl)
    {
        if (weg.Count < 2 * zahl || zahl < 1) return [];
        return [.. Enumerable.Range(0, zahl).Select(n =>
        {
            var (a, b) = (n * (weg.Count - 1) / zahl, (n + 1) * (weg.Count - 1) / zahl);
            return new[] { (weg[b].Wert / weg[a].Wert - 1) * 100, (weg[b].Kurs / weg[a].Kurs - 1) * 100, weg.Skip(a).Take(b - a).Average(x => x.Anteil) };
        })];
    }

    /// <summary>Eine Aktie mit dem Meister aus dem Live-Modus, fertig für einen Fonds.</summary>
    private static async Task<object> MeisterFondsAsync(BoersenSpiel s, string nutzer, JsonObject d)
    {
        if ((d["zurueck"]?.GetValue<int>() ?? 0) is > 0 and var tage) BoersenSpiel.MessEnde = BoersenSpiel.MessEnde?.AddDays(-tage);
        var (x, tief, automatik) = BoersenMeister.Anfrage((JsonObject)d["meister"]!, (string)d["symbol"]!, (string)d["takt"]!, d["jahre"]!.GetValue<double>(), d["seed"]!.GetValue<int>());
        if (d["startgeld"]?.GetValue<double>() is { } geld) (x["start"], x["einsatz"]) = (geld, geld);
        An = tief;
        object roh = automatik ? await s.TrainingAutomatikAsync(nutzer, x) : new { training = await s.TrainingAsync(nutzer, x) };
        var t = JsonSerializer.SerializeToNode(roh, JsonSerializerOptions.Web)!["training"]!;
        return new { fonds = FondsDaten(t), diagramm = t["diagramm"], grundstock = t["grundstock"] is not null };
    }

    /// <summary>Was ein Fonds von einem Training wissen muss. Dieselben Felder trägt fondsAufheben in training.js zusammen, bitte beide
    /// gleich halten. Der Grundstock bleibt draußen: Die Agenten eines Fonds handeln nur.</summary>
    private static JsonObject FondsDaten(JsonNode r)
    {
        var (g, stock) = (r["gewaehlt"]!, r["grundstock"]);
        JsonNode? K(JsonNode? x) => x?.DeepClone();
        JsonNode? Zahlen(string teil)
        {
            var a = K(r[teil]);
            if (stock is null || a is null || stock[teil] is not { } t) return a;
            (a["endwert"], a["ertrag"], a["rueckschlag"]) = (K(t["lernerEnde"]), K(t["lernerErtrag"]), K(t["lernerRueckschlag"]));
            a["halten"] = stock["lerner"]!.GetValue<double>() * (1 + a["haltenErtrag"]!.GetValue<double>() / 100);
            return a;
        }
        return new()
        {
            ["art"] = "einzel", ["takt"] = K(r["takt"]), ["von"] = K(r["von"]), ["bis"] = K(r["bis"]), ["takteLernen"] = K(r["takteLernen"]), ["taktePruefen"] = K(r["taktePruefen"]),
            ["start"] = K(stock?["lerner"] ?? r["start"]), ["einsatz"] = K(r["einsatz"]), ["stufen"] = K(r["stufen"]), ["verlust"] = K(r["verlust"]),
            ["verkaufAnteil"] = K(r["verkaufAnteil"]), ["satz"] = K(r["satz"]), ["stufenprofil"] = K(r["stufenProfil"]) ?? "gleich", ["rasterWeite"] = K(r["raster"]?["weite"]) ?? 1.0,
            ["satz2"] = K(r["mitnahme"]?["satz"]) ?? "", ["mindestHalten"] = K(r["halten"]?["takte"]) ?? 0.0, ["sturmFaktor"] = K(r["sturm"]?["faktor"]) ?? 0.0,
            ["sturmRaus"] = K(r["sturm"]?["raus"]) ?? false, ["kauffreude"] = K(r["kaufFreude"]) ?? 0.0, ["lern"] = Zahlen("lern"), ["pruefung"] = Zahlen("pruefung"),
            ["papiere"] = new JsonArray(new JsonObject
            {
                ["symbol"] = K(r["symbol"]), ["name"] = K(r["name"]), ["einstellung"] = K(g["name"]), ["abgeleitet"] = K(r["abgeleitetGewonnen"]) ?? false,
                ["lernfenster"] = K(g["lernfenster"]), ["episoden"] = K(g["episoden"]), ["neuAlle"] = K(g["neuAlle"]), ["weitblick"] = K(g["weitblick"]) ?? 0, ["fein"] = K(g["fein"]) ?? false, ["wissen"] = K(g["wissen"]) ?? false,
                ["schwankung"] = K(r["analyse"]?["schwankungJahr"]) ?? 0.0, ["verlustVorschlag"] = K(r["analyse"]?["verlust"]) ?? 0.0, ["pause"] = K(r["pause"]) ?? 0, ["kaufSatz"] = K(r["kaufSatz"]?["id"]) ?? "",
            }),
        };
    }

    /// <summary>Meister und Herausforderer (BoersenMeister) an derselben Aktie, mit demselben Seed und demselben Endtag.</summary>
    private static async Task<object> DuellAsync(BoersenSpiel s, string nutzer, JsonObject d)
    {
        if (d["zurueck"]!.GetValue<int>() is > 0 and var tage) BoersenSpiel.MessEnde = BoersenSpiel.MessEnde?.AddDays(-tage);
        BoersenSpiel.MessPruefTage = d["pruefTage"]?.GetValue<int>() ?? 0;
        BoersenSpiel.MessWegMerken = true;
        async Task<BoersenSpiel.ReihenZeile> Rechnen(string wer)
        {
            BoersenSpiel.MessWeg = null;
            var (x, tief, automatik) = BoersenMeister.Anfrage((JsonObject)d[wer]!, (string)d["symbol"]!, (string)d["takt"]!, d["jahre"]!.GetValue<double>(), d["seed"]!.GetValue<int>(), BoersenSpiel.MessPruefTage);
            An = tief;
            object roh = automatik ? await s.TrainingAutomatikAsync(nutzer, x) : new { training = await s.TrainingAsync(nutzer, x) };
            return BoersenSpiel.ZeileLesen(roh, (string)d["symbol"]!, "", 0);
        }
        var m = await Rechnen("meister");
        var monate = Monate(BoersenSpiel.MessWeg ?? [], 0);
        await Console.Out.WriteLineAsync("Z " + JsonSerializer.Serialize(new { meister = m.Pruef, halten = m.Halten }));
        var g = await Rechnen("gegner");
        return new { meister = m.Pruef, gegner = g.Pruef, halten = m.Halten, haltenGegner = g.Halten, handelMeister = m.Handel, handelGegner = g.Handel, fairMeister = m.Fair, fairGegner = g.Fair, monate };
    }

    /// <summary>Liest einen Auftrag von der Eingabe, rechnet ihn und schreibt Fortschritt und Ergebnis hinaus.</summary>
    public static async Task ArbeiterAsync()
    {
        MischLast.Kerne = Math.Clamp(Environment.ProcessorCount / 2, 1, 48);
        var aus = Console.Out;
        var auftrag = (JsonObject)JsonNode.Parse(await Console.In.ReadLineAsync() ?? "{}")!;
        An = !(auftrag["kauf"]?.GetValue<bool>() ?? false);   // der Massentest rechnet hier auch das gewöhnliche Kauftraining
        BoersenKurse.Ablage = auftrag["kurse"]?.GetValue<string>();
        // Live rechnet bis Mitternacht: Endete der Zeitraum „jetzt“, wäre er jede Sekunde ein anderer, und die
        // abgelegten Kurse passten nie (bis zum 27.12.2026 wurde jede Aktie bei jeder Rechnung neu geholt).
        if (BoersenKurse.Ablage is not null) BoersenSpiel.MessEnde = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        // Schließt die Website die Leitung, ist niemand mehr da, der das Ergebnis haben will.
        _ = Task.Run(async () => { while (await Console.In.ReadLineAsync() is { } wort) if (wort == EndeWort) BoersenFortschritt.Beenden(Nutzer); Environment.Exit(1); });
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
