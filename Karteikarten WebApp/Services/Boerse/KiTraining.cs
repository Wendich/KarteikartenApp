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
    /// <summary>Angstindex, Zinsen, Öl und Dollar: dieselben Kürzel wie REIHEN in trainieren.py.</summary>
    private static readonly string[] Reihen = ["^VIX", "^VIX3M", "^TNX", "CL=F", "EURUSD=X"];
    private static string Datei(string name) => Path.Combine(Ordner, name);
    private static string KursOrdner => Datei("kurse");

    private sealed record Wunsch(bool Aktiv, double Seit, string Art = "aktien");

    private volatile bool _aktiv;
    /// <summary>Was gerade lernt oder zuletzt gelernt hat: „aktien“ oder „krypto“. Auf die Karte passt nur eines.</summary>
    private volatile string _art = "aktien";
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

    internal IEnumerable<CockpitZeile> Cockpit()
    {
        var titel = _art == "krypto" ? "Live KI Training (Krypto)" : "Live KI Training (Aktien)";
        if (Karte() is { } k) yield return new("📈", titel, "Betreiber", k switch { "training" => "Lernt auf der Grafikkarte", "rueckgabe" => "Gibt die Grafikkarte zurück", _ => "Wartet auf die Grafikkarte" }, Zustand: k == "wartet" ? "wartet" : "laeuft");
        else if (_aktiv) yield return new("📈", titel, "Betreiber", _gaeste > 0 ? "Macht Platz für die Musik" : "Startet gleich", Zustand: "wartet");
    }

    internal static JsonNode? Lesen(string name)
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

    /// <summary><paramref name="krypto"/>: Zahlen der Krypto-KI statt der Aktien-KI. Wer die Karte hat, steht in „art“.</summary>
    public object Stand(string nutzer, bool krypto = false) => new
    {
        art = _art,
        jetzt = BoersenKurse.Jetzt(), darf = Darf(nutzer), aktiv = _aktiv, karte = Karte(), musik = _gaeste > 0, fehler = _fehler,
        geholt = _geholt, zuHolen = _holt is { IsCompleted: false } ? _zuHolen : 0,
        kurse = Lesen("kurse/kurse.json")?["ts"]?.GetValue<double>() ?? 0,
        geschaetzt = krypto ? KiKrypto.Lesen("schaetzung.json")?["ts"]?.GetValue<double>() ?? 0 : 0,
        anzeige = krypto ? KiKrypto.Lesen("anzeige.json") : Lesen("anzeige.json"),
    };

    /// <summary>Tag, Lage und Schwankung im Jahr, hintereinander, für jeden Tag seit Mitte 2023; null, wenn die KI die Aktie nicht kennt.</summary>
    internal static double[]? Schaetzung(string symbol, IReadOnlyList<Kerze>? kerzen = null)
    {
        if (KiKrypto.IstKrypto(symbol)) return KiKrypto.Schaetzung(symbol, kerzen);   // Münzen bekommen von selbst die Krypto-KI
        // Kürzel kommen aus der Anfrage: nur Namen, die auch eine Datei dieses Ordners sind
        var pfad = Path.Combine(Datei("schaetzung"), symbol + ".f64");
        if (symbol.AsSpan().IndexOfAny('/', '\\') >= 0 || !File.Exists(pfad)) return null;
        var roh = File.ReadAllBytes(pfad);
        return roh.Length < 24 ? null : System.Runtime.InteropServices.MemoryMarshal.Cast<byte, double>(roh).ToArray();
    }

    internal static JsonNode? SchaetzungVon(string symbol = "") => KiKrypto.IstKrypto(symbol) ? KiKrypto.Lesen("schaetzung.json") : Lesen("schaetzung.json");
    internal const string Kennt = "Sie lernt aus DAX, MDAX, SDAX, TecDAX, S&P 500, Nasdaq 100 und Stoxx Europe 600, die Krypto-KI aus den Münzen der Börse Binance.";

    /// <summary>Reiter „KI-Team“: das Muster-Depot der handelnden Netze, fertig gerechnet von team.py.</summary>
    public object Team() => new { anzeige = Lesen("team/anzeige.json"), lernen = Lesen("team/lernen.json"), lerntGerade = _teamLernt };

    public object? Prognosen() => Lesen("prognosen.json");

    public object Schalten(string nutzer, bool an, string? art = null)
    {
        if (!Darf(nutzer)) throw new BoersenFehler("Das Training belegt die Grafikkarte für alle. Starten und pausieren kann es nur der Betreiber.");
        if (an && art is not ("aktien" or "krypto")) throw new BoersenFehler("Wähle zuerst, was trainiert werden soll: Aktien oder Krypto");
        if (an && art == "krypto" && !KiKrypto.Bereit) throw new BoersenFehler("Für die Krypto-KI liegen noch keine Kurse bereit");
        var wechsel = an && art != _art;
        _fehler = null;
        if (an) _art = art!;
        _aktiv = an;
        _naechsterKursversuch = 0;
        Schreiben("wunsch.json", new Wunsch(an, BoersenKurse.Jetzt(), _art));
        // Beim Wechsel sichert die eine KI, danach startet SchrittAsync die andere.
        if ((!an || wechsel) && Karte() is not null) File.WriteAllText(Datei("halt"), "");
        return Stand(nutzer, _art == "krypto");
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
        try { if (JsonSerializer.Deserialize<Wunsch>(await File.ReadAllTextAsync(Datei("wunsch.json"), ende)) is { } w) (_aktiv, _art) = (w.Aktiv, w.Art == "krypto" ? "krypto" : "aktien"); }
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
                    Schreiben("wunsch.json", new Wunsch(false, BoersenKurse.Jetzt(), _art));
                }
                await Task.Delay(2000, ende);
            }
        }
        catch (OperationCanceledException) { /* Neustart der Website, das Training läuft weiter */ }
    }

    private double _naechsteSchaetzung, _naechstesTeam, _naechstesLernen;
    private bool _teamLernt;

    /// <summary>Gibt es neue Kurse, rechnet das KI-Team sein Spielgeld-Depot nach und entscheidet einmal je Woche neu: team_taeglich.sh, auf dem Prozessor. Läuft auch, während etwas lernt.</summary>
    private async Task TeamRechnenAsync(CancellationToken ende)
    {
        var jetzt = BoersenKurse.Jetzt();
        if (jetzt < _naechstesTeam || _holt is { IsCompleted: false } || !Directory.Exists(Datei("team/netze"))) return;
        var kurse = Lesen("kurse/kurse.json")?["ts"]?.GetValue<double>() ?? 0;
        if (kurse == 0 || (Lesen("team/anzeige.json")?["kurse"]?.GetValue<double>() ?? 0) >= kurse - 1) { _naechstesTeam = jetzt + 60; return; }
        _naechstesTeam = jetzt + 3600;   // klappt es nicht, in einer Stunde wieder
        await AusfuehrenAsync("systemd-run", ["--user", "--collect", "--unit=blueprinthub-kiteam", "--property=Nice=10", $"--setenv=BLUEPRINTHUB_KITRAINING={Ordner}",
            "--setenv=PATH=/usr/bin:/bin:/usr/local/bin", "bash", Path.Combine(Path.GetDirectoryName(Skript())!, "team_taeglich.sh")], ende);
    }

    /// <summary>
    /// Das lernende Team (team_lernen.py): Nach jedem Börsentag lernt ein neues Netz und ersetzt das älteste. Läuft auf dem Prozessor mit niedrigem Vorrang, das Sprachmodell
    /// bleibt dabei geladen. Die feste Mannschaft und ihre Beschlüsse bleiben unberührt.
    /// </summary>
    private async Task TeamLernenAsync(CancellationToken ende)
    {
        var jetzt = BoersenKurse.Jetzt();
        if (jetzt < _naechstesLernen || _holt is { IsCompleted: false } || !Directory.Exists(Datei("team/netze-lernend"))) return;
        _naechstesLernen = jetzt + 120;
        bool laeuft;
        try { await AusfuehrenAsync("systemctl", ["--user", "is-active", "--quiet", "blueprinthub-kiteam-lernen"], ende); laeuft = true; }
        catch (InvalidOperationException) { laeuft = false; }   // „is-active“ meldet „nein“ als Fehler
        _teamLernt = laeuft;
        var tag = (Lesen("team/anzeige.json")?["regionen"] as JsonArray)?.Max(r => r?["kurs"]?.GetValue<double>()) ?? 0;
        var gelernt = (Lesen("team/lernen.json") as JsonArray)?.LastOrDefault()?["kurse"]?.GetValue<double>() ?? 0;
        if (laeuft || tag <= gelernt) return;
        _naechstesLernen = jetzt + 6 * 3600;   // klappt es nicht, in sechs Stunden wieder
        _teamLernt = true;
        await AusfuehrenAsync("systemd-run", ["--user", "--collect", "--unit=blueprinthub-kiteam-lernen", "--property=Nice=15", $"--setenv=BLUEPRINTHUB_KITRAINING={Ordner}",
            "--setenv=PATH=/usr/bin:/bin:/usr/local/bin", "bash", Path.Combine(Path.GetDirectoryName(Skript())!, "team_taeglich.sh"), "lernen"], ende);
    }

    /// <summary>
    /// Auch wenn nichts lernt, schätzt der fertige Meister nach jedem Börsentag neu: erst frische Kurse, dann aktien_taeglich.sh als eigener Dienst auf dem
    /// Prozessor. Sonst würden die Schätzungen im Reiter „KI-Handel“ mit jedem Tag älter. Lernt die Aktien-KI gerade, macht sie beides selbst.
    /// </summary>
    private async Task TaeglichSchaetzenAsync(CancellationToken ende)
    {
        if (_aktiv && _art == "aktien" || !File.Exists(Datei("stand.pt")) || _holt is { IsCompleted: false }) return;
        // 22:15 Uhr Weltzeit ist auch in New York Schluss. Am Wochenende gilt noch der Freitag.
        var (jetzt, schluss) = (BoersenKurse.Jetzt(), DateTime.UtcNow.Date.AddHours(22.25));
        if (DateTime.UtcNow < schluss) schluss = schluss.AddDays(-1);
        while (schluss.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) schluss = schluss.AddDays(-1);
        var kurse = Lesen("kurse/kurse.json")?["ts"]?.GetValue<double>() ?? 0;
        if (kurse < new DateTimeOffset(schluss).ToUnixTimeSeconds())
        {
            if (jetzt < _naechsterKursversuch) return;
            _naechsterKursversuch = jetzt + 3600;
            _holt = KurseHolenAsync(ende);
        }
        else if (jetzt >= _naechsteSchaetzung && (Lesen("schaetzung.json")?["kurse"]?.GetValue<double>() ?? 0) < kurse - 1)
        {
            _naechsteSchaetzung = jetzt + 2 * 3600;   // klappt es nicht, in zwei Stunden wieder
            await AusfuehrenAsync("systemd-run", ["--user", "--collect", "--unit=blueprinthub-kiaktien", "--property=Nice=10", $"--setenv=BLUEPRINTHUB_KITRAINING={Ordner}",
                "--setenv=PATH=/usr/bin:/bin:/usr/local/bin", "bash", Path.Combine(Path.GetDirectoryName(Skript())!, "aktien_taeglich.sh")], ende);
        }
    }

    private async Task SchrittAsync(CancellationToken ende)
    {
        try { await TaeglichSchaetzenAsync(ende); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Aktien-KI: neu schätzen"); }
        try { await TeamRechnenAsync(ende); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "KI-Team"); }
        try { await TeamLernenAsync(ende); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "KI-Team lernen"); }
        if (!_aktiv) return;
        var karte = Karte();
        if (karte is null && Lesen("fehler.json") is { } f)
        {
            _fehler = f["text"]?.GetValue<string>() ?? "Das Training ist abgebrochen.";
            File.Delete(Datei("fehler.json"));
            _aktiv = false;
            Schreiben("wunsch.json", new Wunsch(false, BoersenKurse.Jetzt(), _art));
            return;
        }
        var art = _art;
        // Einmal am Tag frische Kurse. Das laufende Training nimmt sie sich beim nächsten Herausforderer.
        // Vor dem 27.12.2026 lagen die Kurse ohne Umsatz in .f64. „fassung“ steht erst da, wenn alle neuen geholt sind.
        var neu = Lesen("kurse/kurse.json")?["fassung"]?.GetValue<int>() == 6;
        var alter = neu ? BoersenKurse.Jetzt() - (Lesen("kurse/kurse.json")?["ts"]?.GetValue<double>() ?? 0) : double.MaxValue;
        if (art == "aktien" && alter > 24 * 3600 && _holt is not { IsCompleted: false } && BoersenKurse.Jetzt() >= _naechsterKursversuch)
        {
            _naechsterKursversuch = BoersenKurse.Jetzt() + 3600;
            _holt = KurseHolenAsync(ende);
        }
        if (karte is not null || Volatile.Read(ref _gaeste) > 0) return;
        if (art == "aktien" && !neu)   // die Münzkurse holt krypto_taeglich.sh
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
                $"--setenv=BLUEPRINTHUB_KITRAINING={Ordner}", $"--setenv=BLUEPRINTHUB_KIKRYPTO={KiKrypto.Ordner}", $"--setenv=KI_ART={art}", "--setenv=PATH=/usr/bin:/bin:/usr/local/bin", "python3", Skript()], ende);
            for (var i = 0; i < 20 && Karte() is null && !File.Exists(Datei("fehler.json")); i++) await Task.Delay(500, ende);
            if (Karte() is null && !File.Exists(Datei("fehler.json"))) throw new InvalidOperationException("Der Trainingsdienst meldet sich nicht.");
        }
        finally { _startet = false; }
        // Wer genau beim Starten auf Pause gedrückt hat, soll sie auch bekommen.
        if (!_aktiv || _art != art) await File.WriteAllTextAsync(Datei("halt"), "", ende);
    }

    internal static string Skript()
    {
        for (var o = new DirectoryInfo(AppContext.BaseDirectory); o is not null; o = o.Parent)
            if (Path.Combine(o.FullName, "deploy", "boerse", "kitraining", "kilauf.py") is var p && File.Exists(p)) return p;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "KI-Ordner", "Karteikarten App", "deploy", "boerse", "kitraining", "kilauf.py");
    }

    internal static async Task AusfuehrenAsync(string programm, string[] worte, CancellationToken ende)
    {
        var start = new ProcessStartInfo(programm) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var w in worte) start.ArgumentList.Add(w);
        using var p = Process.Start(start) ?? throw new InvalidOperationException($"{programm} fehlt");
        var (aus, err) = (p.StandardOutput.ReadToEndAsync(ende), p.StandardError.ReadToEndAsync(ende));
        await p.WaitForExitAsync(ende);
        await aus;
        if (p.ExitCode != 0) throw new InvalidOperationException((await err).Trim());
    }

    /// <summary>Eine Kursreihe seit 2005 als Zahlen: Tag, Eröffnung, Hoch, Tief, Schluss, Umsatz.</summary>
    private static async Task ReiheAsync(string symbol, double jetzt, double bisTag, CancellationToken ende)
    {
        var d = await BoersenKurse.HoleJsonAsync($"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?interval=1d&period1=1104537600&period2={(long)jetzt}&includePrePost=false");
        var r = d.GetProperty("chart").GetProperty("result")[0];
        if (!r.TryGetProperty("timestamp", out var ts)) throw new ArgumentException($"Keine Kurse für {symbol}");
        var q = r.GetProperty("indicators").GetProperty("quote")[0];
        double? Wert(string feld, int i) => q.TryGetProperty(feld, out var a) && a.ValueKind == JsonValueKind.Array && i < a.GetArrayLength() && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : null;
        var ziel = Path.Combine(KursOrdner, symbol + ".v6");
        await using (var s = new BinaryWriter(File.Create(ziel + ".neu")))
            for (var i = 0; i < ts.GetArrayLength(); i++)
            {
                // Plus drei Stunden: Der Tag einer Währung beginnt im Sommer schon um 23 Uhr des Vortags. Ohne das sähe die KI einen Tag in die Zukunft.
                var tag = Math.Floor((ts[i].GetDouble() + 10800) / 86400);
                if (tag >= bisTag || Wert("open", i) is not { } o || Wert("high", i) is not { } h || Wert("low", i) is not { } l || Wert("close", i) is not { } c) continue;
                foreach (var x in (double[])[tag, o, h, l, c, Wert("volume", i) ?? 0]) s.Write(x);
            }
        ende.ThrowIfCancellationRequested();
        File.Move(ziel + ".neu", ziel, true);
    }

    /// <summary>Tageskurse seit 2005 für trainieren.py. Fehlt eine Aktie, bleibt ihre alte Datei.</summary>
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
            // Ohne diese fünf rechnet das Training nicht; fehlt eine, bleiben die alten Kurse.
            foreach (var r in Reihen) await ReiheAsync(r, jetzt, bisTag, ende);
            await Parallel.ForEachAsync(werte.Keys, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ende }, async (symbol, ab) =>
            {
                for (var versuch = 0; versuch < 3; versuch++)
                    try
                    {
                        await ReiheAsync(symbol, jetzt, bisTag, ab);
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
            if (gut >= werte.Count * 0.8 && gut > 0) Schreiben("kurse/kurse.json", new { fassung = 6, ts = BoersenKurse.Jetzt(), zahl = gut, namen = werte });
            else logger.LogWarning("Live KI Training: nur {Gut} von {Alle} Aktien geholt, die alten Kurse bleiben", gut, werte.Count);
        }
        catch (OperationCanceledException) { /* Neustart */ }
        catch (Exception ex) { logger.LogWarning(ex, "Live KI Training: Kurse holen"); }
    }
}
