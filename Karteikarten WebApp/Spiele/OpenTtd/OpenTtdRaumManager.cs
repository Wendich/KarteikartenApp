using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Karteikarten_WebApp.Spiele.OpenTtd;

/// <summary>Owns only processes and temporary directories that this instance creates.</summary>
public sealed class OpenTtdRaumManager : BackgroundService
{
    public const int MaxRaeume = 3;
    public const int MaxVerbindungen = 32;
    public static readonly TimeSpan Leerlaufzeit = TimeSpan.FromMinutes(10);
    private readonly object sync = new();
    private readonly Dictionary<string, Raum> raeume = new(StringComparer.Ordinal);
    private readonly List<Raum> nichtBeendet = new();
    private readonly SemaphoreSlim anlage = new(1, 1);
    private readonly CancellationTokenSource ende = new();
    private readonly ILogger<OpenTtdRaumManager> logger;
    private readonly string binary;
    private readonly CancellationTokenRegistration applicationStopping;
    private int disposed;

    public OpenTtdRaumManager(IOptions<OpenTtdOptionen> options, IHostEnvironment env,
        ILogger<OpenTtdRaumManager> logger, IHostApplicationLifetime? lifetime = null)
    {
        this.logger = logger;
        binary = Path.GetFullPath(options.Value.InstalledNativeBinary, env.ContentRootPath);
        // Kestrel may drain requests BEFORE our HostedService.StopAsync is called.
        // Close proxy loops as soon as the host signals stopping, not after that drain deadline.
        if (lifetime != null)
            applicationStopping = lifetime.ApplicationStopping.Register(StopAnfordern);
    }

    public OpenTtdRaeumeDto Liste()
    {
        lock (sync)
        {
            bool bereit = File.Exists(binary) && !ende.IsCancellationRequested && nichtBeendet.Count == 0;
            return new(bereit, bereit ? null : "Der OpenTTD-Server ist nicht verfügbar. Bitte Installation und Serverprotokoll prüfen.",
                MaxRaeume, raeume.Values.Where(r => !r.Prozess.HasExited)
                    .Select(Dto).OrderBy(r => r.ErstelltAm).ToArray());
        }
    }

    public static bool GueltigerCode(string code) =>
        code.Length == 6 && code.All(c => c is >= '0' and <= '9');

    public OpenTtdRaumDto Hole(string code)
    {
        lock (sync) return Dto(Finde(code));
    }

    private Raum Finde(string code)
    {
        if (!GueltigerCode(code) || !raeume.TryGetValue(code, out var r))
            throw new OpenTtdFehler(404, "Dieser OpenTTD-Raum existiert nicht mehr.");
        if (r.Prozess.HasExited || r.Ende.IsCancellationRequested)
            throw new OpenTtdFehler(410, "Der native OpenTTD-Server dieses Raums wurde beendet.");
        return r;
    }

    private static OpenTtdRaumDto Dto(Raum r) => new(r.Code, $"OpenTTD-Tisch-{r.Code}",
        r.Verbindungen, r.ErstelltAm);

    public async Task<OpenTtdRaumDto> ErstelleAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ende.Token);
        var ct = linked.Token;
        // Do not queue an unbounded number of expensive creations.
        if (!await anlage.WaitAsync(0, ct))
            throw new OpenTtdFehler(429, "Ein Raum wird gerade gestartet. Bitte kurz warten.");
        Raum? r = null;
        try
        {
            lock (sync)
            {
                if (nichtBeendet.Count != 0)
                    throw new OpenTtdFehler(503, "Ein nativer Prozess konnte nicht beendet werden. Die Raumanlage ist aus Sicherheitsgründen gesperrt.");
                if (raeume.Count >= MaxRaeume)
                    throw new OpenTtdFehler(409, "Es sind bereits drei OpenTTD-Räume geöffnet.");
            }
            if (!File.Exists(binary))
                throw new OpenTtdFehler(503, "Der native OpenTTD-Server ist noch nicht installiert.");
            string code;
            lock (sync)
                do { code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6"); }
                while (raeume.ContainsKey(code));

            var dir = Directory.CreateTempSubdirectory("karteikarten-openttd-");
            r = new Raum(code, dir.FullName);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(dir.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            // A short-lived reservation chooses a loopback port. A race with another local process
            // makes startup fail explicitly; we never connect the proxy until our process is ready.
            var reserve = new TcpListener(IPAddress.Loopback, 0);
            reserve.Start();
            r.Port = ((IPEndPoint)reserve.LocalEndpoint).Port;
            reserve.Stop();
            var cfg = Path.Combine(dir.FullName, "raum.cfg");
            await File.WriteAllTextAsync(cfg, Konfiguration(code, r.Port), ct);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "private.cfg"), $"""
                [network]
                server_name = OpenTTD-Tisch-{code}
                use_relay_service = never
                participate_survey = no
                """, ct);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "scripts"));
            // OpenTTD executes this only after successfully binding its own game listener.
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "scripts", "on_dedicated.scr"),
                "echo KARTEIKARTEN_RAUM_BEREIT\n", ct);
            var start = new ProcessStartInfo(binary)
            {
                WorkingDirectory = dir.FullName,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in new[] { $"-D127.0.0.1:{r.Port}", "-x", "-X", "-c", cfg })
                start.ArgumentList.Add(arg);
            r.Prozess.StartInfo = start;
            if (!r.Prozess.Start()) throw new IOException("Native process did not start.");
            r.Gestartet = true;
            r.Ausgabe = Task.WhenAll(LeseAusgabeAsync(r, r.Prozess.StandardOutput),
                LeseAusgabeAsync(r, r.Prozess.StandardError));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(40));
            await WarteBereitAsync(r, timeout.Token);
            ct.ThrowIfCancellationRequested();
            lock (sync)
            {
                ct.ThrowIfCancellationRequested();
                r.ErstelltAm = DateTimeOffset.UtcNow;
                r.LeerSeit = r.ErstelltAm;
                raeume.Add(code, r);
            }
            logger.LogInformation("OpenTTD-Raum {Code} mit eigenem Prozess {Pid} gestartet.", code, r.Prozess.Id);
            return Dto(r);
        }
        catch (Exception ex)
        {
            if (r != null) await BeendeAsync(r);
            if (ex is OpenTtdFehler) throw;
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            logger.LogError(ex, "Nativer OpenTTD-Raum konnte nicht gestartet werden.");
            throw new OpenTtdFehler(503, "Der native OpenTTD-Raum konnte nicht innerhalb von 40 Sekunden gestartet werden. Bitte die Serverinstallation prüfen.");
        }
        finally { anlage.Release(); }
    }

    private static async Task WarteBereitAsync(Raum r, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (r.Prozess.HasExited) throw new IOException("Native OpenTTD exited during startup.");
            // The console's startup line proves that OUR server has bound the port (not a racing process).
            if (r.HatServerGestartet)
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, r.Port, ct);
                if (r.Prozess.HasExited) throw new IOException("Native OpenTTD exited during readiness.");
                return;
            }
            await Task.Delay(100, ct);
        }
    }

    private async Task LeseAusgabeAsync(Raum r, StreamReader reader)
    {
        var buffer = new char[1024];
        string tail = "";
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buffer)) > 0)
            {
                var text = new string(buffer, 0, n);
                lock (r.Logs)
                {
                    if (r.Logs.Count == 16) r.Logs.Dequeue();
                    r.Logs.Enqueue(text);
                }
                tail += text;
                if (tail.Contains("KARTEIKARTEN_RAUM_BEREIT", StringComparison.Ordinal))
                    r.HatServerGestartet = true;
                tail = tail.Length > 128 ? tail[^128..] : tail;
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    public Verbindung Verbinde(string code)
    {
        lock (sync)
        {
            var r = Finde(code);
            if (r.Verbindungen >= MaxVerbindungen)
                throw new OpenTtdFehler(429, "Dieser Raum hat bereits 32 offene Verbindungen.");
            r.Verbindungen++;
            r.LeerSeit = null;
            return new Verbindung(r.Port, r.Ende.Token, () =>
            {
                lock (sync)
                {
                    r.Verbindungen--;
                    if (r.Verbindungen == 0) r.LeerSeit = DateTimeOffset.UtcNow;
                }
            });
        }
    }

    public sealed class Verbindung(int port, CancellationToken beendet, Action release) : IDisposable
    {
        private Action? release = release;
        public int Port { get; } = port;
        public CancellationToken Beendet { get; } = beendet;
        public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                // Keep capacity reserved until removed processes have actually stopped.
                await anlage.WaitAsync(stoppingToken);
                try
                {
                    List<Raum> entfernen;
                    lock (sync)
                    {
                        entfernen = raeume.Values.Where(r => r.Prozess.HasExited ||
                            (r.LeerSeit is { } seit && DateTimeOffset.UtcNow - seit >= Leerlaufzeit)).ToList();
                        foreach (var r in entfernen) raeume.Remove(r.Code);
                    }
                    await Task.WhenAll(entfernen.Select(async r =>
                    {
                        if (r.Prozess.HasExited)
                        {
                            string ausgabe;
                            lock (r.Logs) ausgabe = string.Join("", r.Logs);
                            logger.LogWarning("Nativer OpenTTD-Raum {Code} unerwartet beendet (Exit {Exit}). Letzte Ausgabe: {Ausgabe}",
                                r.Code, r.Prozess.ExitCode, ausgabe);
                        }
                        await BeendeAsync(r);
                    }));
                }
                finally { anlage.Release(); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        StopAnfordern();
        // Each process gets at most 3 seconds graceful shutdown, then its specific PID is killed.
        // Parallel shutdown stays well below the default .NET host shutdown deadline.
        await base.StopAsync(cancellationToken);
        await anlage.WaitAsync(CancellationToken.None);
        try
        {
            Raum[] alle;
            lock (sync)
            {
                alle = raeume.Values.Concat(nichtBeendet).Distinct().ToArray();
                raeume.Clear();
                nichtBeendet.Clear();
            }
            await Task.WhenAll(alle.Select(BeendeAsync));
        }
        finally { anlage.Release(); }
    }

    private void StopAnfordern()
    {
        ende.Cancel();
        lock (sync)
            foreach (var r in raeume.Values.Concat(nichtBeendet))
                r.Ende.Cancel();
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        // Also cover disposal by a test/container that did not call StopAsync first.
        try { StopAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        finally
        {
            applicationStopping.Dispose();
            base.Dispose();
            ende.Dispose();
            anlage.Dispose();
        }
    }

    private async Task BeendeAsync(Raum r)
    {
        r.Ende.Cancel();
        try
        {
            if (r.Gestartet && !r.Prozess.HasExited)
            {
                try
                {
                    using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await r.Prozess.StandardInput.WriteLineAsync("quit".AsMemory(), grace.Token);
                    await r.Prozess.StandardInput.FlushAsync(grace.Token);
                    await r.Prozess.WaitForExitAsync(grace.Token);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException)
                {
                    if (!r.Prozess.HasExited) r.Prozess.Kill(entireProcessTree: true);
                }
                using var killed = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await r.Prozess.WaitForExitAsync(killed.Token);
            }
            if (r.Gestartet) await r.Ausgabe.WaitAsync(TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) { logger.LogError(ex, "Eigener OpenTTD-Prozess für {Code} konnte nicht vollständig beendet werden.", r.Code); }
        finally
        {
            bool tot = !r.Gestartet || r.Prozess.HasExited;
            if (!tot)
            {
                // Never free a process slot by pretending an unkillable child is gone.
                // Keep its handle for one more targeted shutdown attempt.
                lock (sync)
                    if (!nichtBeendet.Contains(r)) nichtBeendet.Add(r);
            }
            // This exact random directory was created above; never delete an App_Data root.
            if (tot)
            {
                r.Prozess.Dispose();
                try { Directory.Delete(r.Verzeichnis, recursive: true); }
                catch (IOException ex) { logger.LogWarning(ex, "Temporärer OpenTTD-Raum {Code} konnte nicht entfernt werden.", r.Code); }
                catch (UnauthorizedAccessException ex) { logger.LogWarning(ex, "Temporärer OpenTTD-Raum {Code} konnte nicht entfernt werden.", r.Code); }
            }
            if (tot) lock (sync) r.Ende.Dispose();
        }
    }

    private sealed class Raum(string code, string verzeichnis)
    {
        public string Code { get; } = code;
        public string Verzeichnis { get; } = verzeichnis;
        public int Port { get; set; }
        public Process Prozess { get; } = new();
        public bool Gestartet { get; set; }
        public volatile bool HatServerGestartet;
        public Task Ausgabe { get; set; } = Task.CompletedTask;
        public Queue<string> Logs { get; } = new();
        public CancellationTokenSource Ende { get; } = new();
        public DateTimeOffset ErstelltAm { get; set; }
        public DateTimeOffset? LeerSeit { get; set; }
        public int Verbindungen { get; set; }
    }

    // Setting section + names verified against OpenTTD 15.3 src/table/settings/*.ini.
    public static string Konfiguration(string code, int port) => $$"""
        [version]
        ini_version = 7
        [network]
        server_port = {{port}}
        server_game_type = local
        min_active_clients = 1
        max_clients = 32
        max_companies = 8
        pause_on_join = true
        [game_creation]
        map_x = 8
        map_y = 8
        starting_year = 1950
        [difficulty]
        max_no_competitors = 0
        number_towns = 2
        industry_density = 2
        terrain_type = 1
        quantity_sea_lakes = 0
        vehicle_breakdowns = 0
        disasters = false
        [ai]
        ai_in_multiplayer = false
        [gui]
        autosave_interval = 0
        autosave_on_exit = false
        autosave_on_network_disconnect = false
        """;
}
