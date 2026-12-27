using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Reiter „Live KI Training“: Auf der Grafikkarte lernt eine KI, wie stark Aktien in den nächsten 5 und 20 Tagen schwanken.
/// <para>Hier wird nur gesteuert. Gerechnet wird in deploy/boerse/kitraining/trainieren.py, den Tausch mit dem Sprachmodell macht kilauf.py
/// (entweder Sprachmodell oder Training). Beides läuft als eigener Dienst und überlebt deshalb einen Neustart der Website. Verständigt wird sich
/// über Dateien im <see cref="Ordner"/>: wunsch.json (soll es laufen?), halt (bitte sichern und aufhören), grafikkarte.json (wer hat die Karte),
/// anzeige.json und prognosen.json (für die Seite), fehler.json.</para>
/// <para>Musik braucht dieselbe Karte: <see cref="PlatzMachenAsync"/> hält das Training so lange an, danach geht es von selbst weiter.</para>
/// </summary>
public sealed class KiTraining(BoersenSpiel spiel, ILogger<KiTraining> logger) : BackgroundService
{
    internal static readonly string Ordner = Environment.GetEnvironmentVariable("BLUEPRINTHUB_KITRAINING")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "kitraining");
    private const string Dienst = "blueprinthub-kitraining";
    /// <summary>USA und Europa. Weitere Börsen brächten mehr Kurse, schließen aber zu anderen Zeiten.</summary>
    private static readonly string[] Listen = ["dax", "mdax", "tecdax", "sdax", "sp500", "ndx", "stoxx600"];
    private static string Datei(string name) => Path.Combine(Ordner, name);
    private static string KursOrdner => Datei("kurse");

    private sealed record Wunsch(bool Aktiv, double Seit);

    private volatile bool _aktiv;
    private int _gaeste, _geholt, _zuHolen;
    private double _naechsterKursversuch;
    private Task? _holt;
    private string? _fehler;

    /// <summary>Was kilauf.py gerade mit der Karte macht (wartet, uebergabe, training, rueckgabe), oder null, wenn es nicht läuft.</summary>
    internal static string? Karte()
    {
        try
        {
            if (Lesen("grafikkarte.json") is not { } m) return null;
            // Nach einem Absturz bleibt die Datei liegen. Dann gibt es den Vorgang nicht mehr.
            return File.ReadAllText($"/proc/{m["pid"]!.GetValue<int>()}/cmdline").Contains("kilauf.py") ? m["zustand"]!.GetValue<string>() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NullReferenceException) { return null; }
    }

    private static JsonNode? Lesen(string name)
    {
        try { return File.Exists(Datei(name)) ? JsonNode.Parse(File.ReadAllText(Datei(name))) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static void Schreiben(string name, object daten)
    {
        Directory.CreateDirectory(Ordner);
        File.WriteAllText(Datei(name + ".neu"), JsonSerializer.Serialize(daten));
        File.Move(Datei(name + ".neu"), Datei(name), true);
    }

    /// <summary>Starten und Pausieren nimmt allen das Sprachmodell weg, das dürfen nur die Konten des Betreibers.</summary>
    private static bool Darf(string nutzer) => Musik.MusikAuftraege.KontoOhneTagesgrenze(nutzer);

    public object Stand(string nutzer) => new
    {
        jetzt = BoersenKurse.Jetzt(), darf = Darf(nutzer), aktiv = _aktiv, karte = Karte(), musik = _gaeste > 0, fehler = _fehler,
        geholt = _geholt, zuHolen = _holt is { IsCompleted: false } ? _zuHolen : 0,
        kurse = Lesen("kurse/kurse.json")?["ts"]?.GetValue<double>() ?? 0,
        anzeige = Lesen("anzeige.json"),
    };

    public object? Prognosen() => Lesen("prognosen.json");

    public object Schalten(string nutzer, bool an)
    {
        if (!Darf(nutzer)) throw new BoersenFehler("Das Training belegt die Grafikkarte für alle. Starten und pausieren kann es nur der Betreiber.");
        _fehler = null;
        _aktiv = an;
        _naechsterKursversuch = 0;
        Schreiben("wunsch.json", new Wunsch(an, BoersenKurse.Jetzt()));
        if (!an && Karte() is not null) File.WriteAllText(Datei("halt"), "");
        return Stand(nutzer);
    }

    /// <summary>Für die Musik: Training anhalten und warten, bis die Karte abgegeben ist. Nach dem Dispose läuft es weiter.</summary>
    public async Task<IDisposable> PlatzMachenAsync(CancellationToken abbruch)
    {
        Interlocked.Increment(ref _gaeste);
        var gast = new Gast(this);
        try
        {
            while (Karte() is not null || _startet)
            {
                if (!_startet) File.WriteAllText(Datei("halt"), "");
                await Task.Delay(1000, abbruch);
            }
            return gast;
        }
        catch { gast.Dispose(); throw; }
    }

    private volatile bool _startet;

    private sealed class Gast(KiTraining k) : IDisposable
    {
        private int _weg;
        public void Dispose() { if (Interlocked.Exchange(ref _weg, 1) == 0) Interlocked.Decrement(ref k._gaeste); }
    }

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        try { _aktiv = JsonSerializer.Deserialize<Wunsch>(await File.ReadAllTextAsync(Datei("wunsch.json"), ende))?.Aktiv ?? false; }
        catch (Exception ex) when (ex is IOException or JsonException) { /* noch nie gestartet */ }
        try
        {
            // Liegt die Marke noch da, aber niemand rechnet, wurde es abgeschossen: Das Sprachmodell zurückholen.
            if (!_aktiv && Karte() is null && File.Exists(Datei("grafikkarte.json"))) await AusfuehrenAsync("python3", [Skript(), "aufraeumen"], ende);
            await Task.Delay(8000, ende);   // erst die Seite hochkommen lassen
            while (!ende.IsCancellationRequested)
            {
                try { await SchrittAsync(ende); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Live KI Training");
                    _fehler = "Das Training ließ sich nicht starten: " + ex.Message;
                    _aktiv = false;
                    Schreiben("wunsch.json", new Wunsch(false, BoersenKurse.Jetzt()));
                }
                await Task.Delay(2000, ende);
            }
        }
        catch (OperationCanceledException) { /* Neustart der Website, das Training läuft weiter */ }
    }

    private async Task SchrittAsync(CancellationToken ende)
    {
        if (!_aktiv) return;
        var karte = Karte();
        if (karte is null && Lesen("fehler.json") is { } f)
        {
            _fehler = f["text"]?.GetValue<string>() ?? "Das Training ist abgebrochen.";
            File.Delete(Datei("fehler.json"));
            _aktiv = false;
            Schreiben("wunsch.json", new Wunsch(false, BoersenKurse.Jetzt()));
            return;
        }
        // Einmal am Tag frische Kurse. Das laufende Training nimmt sie sich beim nächsten Herausforderer.
        var alter = BoersenKurse.Jetzt() - (Lesen("kurse/kurse.json")?["ts"]?.GetValue<double>() ?? 0);
        if (alter > 24 * 3600 && _holt is not { IsCompleted: false } && BoersenKurse.Jetzt() >= _naechsterKursversuch)
        {
            _naechsterKursversuch = BoersenKurse.Jetzt() + 3600;
            _holt = KurseHolenAsync(ende);
        }
        if (karte is not null || Volatile.Read(ref _gaeste) > 0) return;
        if (!File.Exists(Datei("kurse/kurse.json")))
        {
            if (_holt is { IsCompleted: true }) throw new InvalidOperationException("Der Kursdienst liefert gerade nichts. Bitte später noch einmal.");
            return;   // beim ersten Mal auf die Kurse warten, so lange bleibt das Sprachmodell da
        }
        _startet = true;
        try
        {
            if (Volatile.Read(ref _gaeste) > 0 || !_aktiv) return;
            File.Delete(Datei("halt"));
            await AusfuehrenAsync("systemd-run", ["--user", "--collect", $"--unit={Dienst}", "--property=KillMode=mixed", "--property=TimeoutStopSec=90",
                $"--setenv=BLUEPRINTHUB_KITRAINING={Ordner}", "--setenv=PATH=/usr/bin:/bin:/usr/local/bin", "python3", Skript()], ende);
            for (var i = 0; i < 20 && Karte() is null && !File.Exists(Datei("fehler.json")); i++) await Task.Delay(500, ende);
            if (Karte() is null && !File.Exists(Datei("fehler.json"))) throw new InvalidOperationException("Der Trainingsdienst meldet sich nicht.");
        }
        finally { _startet = false; }
        // Wer genau beim Starten auf Pause gedrückt hat, soll sie auch bekommen.
        if (!_aktiv) await File.WriteAllTextAsync(Datei("halt"), "", ende);
    }

    private static string Skript()
    {
        for (var o = new DirectoryInfo(AppContext.BaseDirectory); o is not null; o = o.Parent)
            if (Path.Combine(o.FullName, "deploy", "boerse", "kitraining", "kilauf.py") is var p && File.Exists(p)) return p;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "KI-Ordner", "Karteikarten App", "deploy", "boerse", "kitraining", "kilauf.py");
    }

    private static async Task AusfuehrenAsync(string programm, string[] worte, CancellationToken ende)
    {
        var start = new ProcessStartInfo(programm) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var w in worte) start.ArgumentList.Add(w);
        using var p = Process.Start(start) ?? throw new InvalidOperationException($"{programm} fehlt");
        var (aus, err) = (p.StandardOutput.ReadToEndAsync(ende), p.StandardError.ReadToEndAsync(ende));
        await p.WaitForExitAsync(ende);
        await aus;
        if (p.ExitCode != 0) throw new InvalidOperationException((await err).Trim());
    }

    /// <summary>Tageskurse seit 2005 als Zahlenreihen (Tag, Eröffnung, Hoch, Tief, Schluss) für trainieren.py. Fehlt eine Aktie, bleibt ihre alte Datei.</summary>
    private async Task KurseHolenAsync(CancellationToken ende)
    {
        try
        {
            var werte = new Dictionary<string, string>();
            foreach (var l in Listen)
                try { foreach (var (symbol, name) in spiel.IndexLesen(l).Werte) werte.TryAdd(symbol, name); }
                catch (BoersenFehler) { /* Liste umbenannt: ohne sie */ }
            Directory.CreateDirectory(KursOrdner);
            (_geholt, _zuHolen) = (0, werte.Count);
            var jetzt = BoersenKurse.Jetzt();
            // Der heutige Tag zählt erst, wenn auch in New York Schluss ist.
            var bisTag = Math.Floor(jetzt / 86400) + (DateTime.UtcNow.Hour >= 22 ? 1 : 0);
            var gut = 0;
            await Parallel.ForEachAsync(werte.Keys, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ende }, async (symbol, ab) =>
            {
                for (var versuch = 0; versuch < 3; versuch++)
                    try
                    {
                        var (kerzen, _) = await BoersenKurse.VerlaufAsync(symbol, 1104537600, Math.Floor(jetzt), "1d");
                        var ziel = Path.Combine(KursOrdner, symbol + ".f64");
                        await using (var s = new BinaryWriter(File.Create(ziel + ".neu")))
                            foreach (var k in kerzen.Where(k => !k.Pseudo && Math.Floor(k.Ts / 86400) < bisTag))
                                foreach (var x in (double[])[Math.Floor(k.Ts / 86400), k.Open, k.High, k.Low, k.Close]) s.Write(x);
                        File.Move(ziel + ".neu", ziel, true);
                        Interlocked.Increment(ref gut);
                        await Task.Delay(400, ab);
                        break;
                    }
                    catch (KursdienstPause) { await Task.Delay(60000, ab); }
                    catch (ArgumentException) { break; }
                    catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or IOException or TaskCanceledException && !ab.IsCancellationRequested) { await Task.Delay(3000, ab); }
                Interlocked.Increment(ref _geholt);
            });
            // Nur eine fast vollständige Runde gilt als neuer Stand.
            if (gut >= werte.Count * 0.8 && gut > 0) Schreiben("kurse/kurse.json", new { ts = BoersenKurse.Jetzt(), zahl = gut, namen = werte });
            else logger.LogWarning("Live KI Training: nur {Gut} von {Alle} Aktien geholt, die alten Kurse bleiben", gut, werte.Count);
        }
        catch (OperationCanceledException) { /* Neustart */ }
        catch (Exception ex) { logger.LogWarning(ex, "Live KI Training: Kurse holen"); }
    }
}
