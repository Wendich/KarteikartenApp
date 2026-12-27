using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Die zweite KI: schätzt die Schwankung von Kryptowährungen. Überall, wo das Spiel nach der Schätzung für ein Wertpapier fragt
/// (<see cref="KiTraining.Schaetzung"/>), bekommt eine Münze automatisch diese hier und eine Aktie die Aktien-KI.
/// <para>Gelernt hat sie auf einem Mietrechner aus Vier-Stunden-Kursen von 584 Münzen (Binance). Einmal am Tag holt deploy/boerse/kitraining/krypto_taeglich.sh
/// frische Kurse, dann schätzt der Meister neu. Das läuft auf dem Prozessor als eigener Dienst; Grafikkarte und Sprachmodell bleiben unberührt.
/// Weiterlernen kann sie auf der Grafikkarte über „Live KI Training“ (<see cref="KiTraining.Schalten"/> mit „krypto“); solange schätzt das Training selbst neu.</para>
/// </summary>
public sealed class KiKrypto(ILogger<KiKrypto> logger) : BackgroundService
{
    internal static readonly string Ordner = Environment.GetEnvironmentVariable("BLUEPRINTHUB_KIKRYPTO")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "kikrypto");
    private static string Datei(string name) => Path.Combine(Ordner, "stand", name);
    private static readonly ConcurrentDictionary<(string Muenze, double Tag), double> Schluesse = new();
    private static (DateTime Zeit, string Muenze)[] _geladen = [];
    private static readonly Lock Schloss = new();

    internal static JsonNode? Lesen(string name)
    {
        try { return File.Exists(Datei(name)) ? JsonNode.Parse(File.ReadAllText(Datei(name))) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    internal static bool IstKrypto(string symbol) => symbol.EndsWith("-EUR", StringComparison.Ordinal) || symbol.EndsWith("-USD", StringComparison.Ordinal);

    /// <summary>Das Kürzel, unter dem die KI diese Münze kennt, oder null. Der Kursdienst hängt manchmal eine Nummer an (UNI7083-EUR).</summary>
    internal static string? Muenze(string symbol)
    {
        if (!IstKrypto(symbol)) return null;
        var m = symbol[..^4];
        if (m.Length == 0 || !m.All(char.IsAsciiLetterOrDigit)) return null;
        bool Da(string x) => x.Length > 0 && File.Exists(Path.Combine(Datei("schaetzung"), x + ".f64"));
        return Da(m) ? m : m.TrimEnd([.. "0123456789"]) is var kurz && Da(kurz) ? kurz : null;
    }

    /// <summary>Tag, Lage und Schwankung im Jahr wie bei den Aktien. Mit <paramref name="k"/> wird am Preis geprüft, ob es wirklich dieselbe Münze ist:
    /// Manche Kürzel tragen beim Kursdienst eine andere als an der Kryptobörse.</summary>
    internal static double[]? Schaetzung(string symbol, IReadOnlyList<Kerze>? k)
    {
        if (Muenze(symbol) is not { } m || k is { Count: > 0 } && !Dieselbe(m, k)) return null;
        try
        {
            var roh = File.ReadAllBytes(Path.Combine(Datei("schaetzung"), m + ".f64"));
            return roh.Length < 24 ? null : MemoryMarshal.Cast<byte, double>(roh).ToArray();
        }
        catch (IOException) { return null; }
    }

    /// <summary>Der mittlere Preisunterschied gegen den Dollarkurs der Kryptobörse. Ein Euro kostete seit 2020 zwischen 0,95 und 1,25 Dollar.</summary>
    private static bool Dieselbe(string muenze, IReadOnlyList<Kerze> k)
    {
        List<double> v = [];
        var schritt = Math.Max(1, k.Count / 60);
        for (var i = k.Count - 1; i >= 0; i -= schritt)
            if (Schluss(muenze, Math.Floor(k[i].Ts / 86400)) is > 0 and var s && k[i].Close > 0) v.Add(k[i].Close / s);
        if (v.Count < 5) return false;
        v.Sort();
        return v[v.Count / 2] is > 0.7 and < 1.15;
    }

    private static double Schluss(string muenze, double tag)
    {
        var datei = Path.Combine(Ordner, "kurse", muenze + ".v6");
        if (!File.Exists(datei)) return 0;
        var zeit = File.GetLastWriteTimeUtc(datei);
        lock (Schloss)
            if (!_geladen.Contains((zeit, muenze)))
            {
                foreach (var x in Tage(muenze)) Schluesse[(muenze, x.Ts / 86400)] = x.Close;
                _geladen = [.. _geladen.Where(x => x.Muenze != muenze), (zeit, muenze)];
            }
        return Schluesse.GetValueOrDefault((muenze, tag));
    }

    /// <summary>Tageskurse in Dollar aus den Vier-Stunden-Kerzen, nur ganze Tage. Tag ist hier immer der Tag in Weltzeit.</summary>
    internal static List<Kerze> Tage(string muenze, double abTag = 0)
    {
        var z = MemoryMarshal.Cast<byte, double>(File.ReadAllBytes(Path.Combine(Ordner, "kurse", muenze + ".v6")));
        var (aus, tag, o, h, l) = (new List<Kerze>(), -1.0, 0.0, 0.0, 0.0);
        for (var i = 0; i + 6 <= z.Length; i += 6)
        {
            var t = Math.Floor(z[i] / 6);
            if (t < abTag || z[i + 4] <= 0) continue;
            if (t != tag) (tag, o, h, l) = (t, z[i + 1], z[i + 2], z[i + 3]);
            else (h, l) = (Math.Max(h, z[i + 2]), Math.Min(l, z[i + 3]));
            if (z[i] % 6 == 5) aus.Add(new Kerze(t * 86400, o, h, l, z[i + 4]));
        }
        return aus;
    }

    internal static bool Bereit => File.Exists(Datei("stand.pt")) && File.Exists(Path.Combine(Ordner, "kurse", "kurse.json"));

    public object? Prognosen() => Lesen("prognosen.json");

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        try
        {
            await Task.Delay(60000, ende);   // erst die Seite hochkommen lassen
            while (!ende.IsCancellationRequested)
            {
                // Der Tag endet bei Krypto um Mitternacht Weltzeit, zehn Minuten danach sind alle Kerzen da.
                var tag = Math.Floor((BoersenKurse.Jetzt() - 600) / 86400);
                var zuletzt = Lesen("schaetzung.json")?["ts"]?.GetValue<double>() ?? 0;
                var warten = TimeSpan.FromMinutes(10);
                if (File.Exists(Datei("stand.pt")) && Math.Floor((zuletzt - 600) / 86400) < tag)
                {
                    try
                    {
                        await KiTraining.AusfuehrenAsync("systemd-run", ["--user", "--collect", "--unit=blueprinthub-kikrypto", "--property=Nice=10", $"--setenv=BLUEPRINTHUB_KIKRYPTO={Ordner}",
                            "--setenv=PATH=/usr/bin:/bin:/usr/local/bin", "bash", Path.Combine(Path.GetDirectoryName(KiTraining.Skript())!, "krypto_taeglich.sh")], ende);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Krypto-KI: neu schätzen"); }
                    warten = TimeSpan.FromHours(2);   // klappt es nicht, in zwei Stunden wieder
                }
                await Task.Delay(warten, ende);
            }
        }
        catch (OperationCanceledException) { /* Neustart der Website */ }
    }
}
