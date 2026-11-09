using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading.RateLimiting;
using System.Reflection;
using System.Collections;
using Karteikarten_WebApp.Spiele.OpenTtd;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

int checks = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception("FAIL: " + description);
    Console.WriteLine("PASS: " + description);
    checks++;
}

var binary = Path.GetFullPath(args.Length == 1 ? args[0] :
    "Karteikarten WebApp/App_Data/openttd/server/openttd");
Check(File.Exists(binary), "native binary installed");
Check(OpenTtdRaumManager.GueltigerCode("000123") &&
    !OpenTtdRaumManager.GueltigerCode("12345") &&
    !OpenTtdRaumManager.GueltigerCode("１２３４５６") &&
    !OpenTtdRaumManager.GueltigerCode("../123"), "strict ASCII room code validation");
var ctx = new DefaultHttpContext();
ctx.Request.Scheme = "https";
ctx.Request.Host = new HostString("example.test", 443);
Check(!OpenTtdEndpunkte.GleicheOrigin(ctx.Request), "missing Origin rejected");
foreach (var bad in new[] { "null", "https://evil.test", "https://example.test:443.evil.test",
    "https://user@example.test:443", "https://example.test:443/", "https://example.test:443/path",
    "https://example.test:443 https://evil.test" })
{
    ctx.Request.Headers.Origin = bad;
    Check(!OpenTtdEndpunkte.GleicheOrigin(ctx.Request), $"invalid Origin rejected: {bad}");
}
ctx.Request.Headers.Origin = "https://example.test:443";
Check(OpenTtdEndpunkte.GleicheOrigin(ctx.Request), "exact Origin accepted");
ctx.Request.Headers.Origin = new Microsoft.Extensions.Primitives.StringValues(
    ["https://example.test:443", "https://example.test:443"]);
Check(!OpenTtdEndpunkte.GleicheOrigin(ctx.Request), "multiple Origin headers rejected");

// Focused stream-unit check: a synthetic fragmented WS with a draining local TCP sink.
// The real OpenTTD parser would disconnect deliberately invalid megabyte packets earlier.
using (var sink = new TcpListener(IPAddress.Loopback, 0))
using (var source = new TcpClient())
using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
{
    sink.Start();
    var accept = sink.AcceptTcpClientAsync(deadline.Token);
    await source.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)sink.LocalEndpoint).Port, deadline.Token);
    using var accepted = await accept;
    var drain = Task.Run(async () =>
    {
        var buffer = new byte[16384];
        try { while (await accepted.GetStream().ReadAsync(buffer, deadline.Token) > 0) { } }
        catch (OperationCanceledException) { }
    });
    using var fragments = new FragmentSocket();
    var upload = (Task)typeof(OpenTtdEndpunkte).GetMethod("ZumServerAsync",
        BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null,
        [fragments, source.GetStream(), deadline.Token])!;
    try { await upload; throw new Exception("fragmented message bound bypass"); }
    catch (Exception ex) when (ex.GetType().Name == "ProxyFehler")
    {
        Check((WebSocketCloseStatus)ex.GetType().GetProperty("Close")!.GetValue(ex)! ==
            WebSocketCloseStatus.MessageTooBig, "fragmented cumulative >1 MiB rejected with 1009");
    }
    deadline.Cancel();
    await drain;
}

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.Configure<OpenTtdOptionen>(o => o.InstalledNativeBinary = binary);
builder.Services.AddSingleton<OpenTtdRaumManager>();
builder.Services.AddHostedService<OpenTtdRaumManager>(sp => sp.GetRequiredService<OpenTtdRaumManager>());
builder.Services.AddRateLimiter(o =>
{
    foreach (var name in new[] { "spiel", "openttd-erstellen" })
        o.AddFixedWindowLimiter(name, x =>
        {
            x.PermitLimit = 1000;
            x.Window = TimeSpan.FromMinutes(1);
            x.QueueLimit = 0;
        });
});
await using var app = builder.Build();
app.UseRateLimiter();
app.UseWebSockets();
app.MapOpenTtdEndpunkte();
var before = Directory.GetDirectories(Path.GetTempPath(), "karteikarten-openttd-*").ToHashSet();
var ownProcesses = new List<Process>();
try
{
    await app.StartAsync();
    var address = app.Services.GetRequiredService<IServer>().Features
        .Get<IServerAddressesFeature>()!.Addresses.Single();
    using var http = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(50) };
    using (var rejected = await http.PostAsync("/spiele/openttd/raeume", null))
        Check(rejected.StatusCode == HttpStatusCode.Forbidden, "room creation rejects absent Origin");
    http.DefaultRequestHeaders.Add("Origin", "https://evil.test");
    using (var rejected = await http.PostAsync("/spiele/openttd/raeume", null))
        Check(rejected.StatusCode == HttpStatusCode.Forbidden, "room creation rejects foreign Origin");
    http.DefaultRequestHeaders.Remove("Origin");
    http.DefaultRequestHeaders.Add("Origin", address);
    using (var rejected = await http.PostAsync("/spiele/openttd/raeume", new StringContent("x")))
        Check(rejected.StatusCode == HttpStatusCode.UnsupportedMediaType, "room creation rejects non-JSON body");
    using (var rejected = await http.PostAsync("/spiele/openttd/raeume", new StringContent(new string('x', 1025))))
        Check(rejected.StatusCode == HttpStatusCode.RequestEntityTooLarge, "room creation caps request size");
    var manager = app.Services.GetRequiredService<OpenTtdRaumManager>();
    var status = await http.GetFromJsonAsync<OpenTtdRaeumeDto>("/spiele/openttd/raeume");
    Check(status is { Verfuegbar: true, MaxRaeume: 3 } && status.Raeume.Count == 0,
        "anonymous empty lobby contract");
    var missing = await http.GetAsync("/spiele/openttd/raeume/123456");
    Check(missing.StatusCode == HttpStatusCode.NotFound &&
        missing.Content.Headers.ContentType?.MediaType == "application/problem+json", "unknown room -> 404 Problem");
    using var absent = new OpenTtdRaumManager(Options.Create(new OpenTtdOptionen
    {
        InstalledNativeBinary = "/not-installed-openttd"
    }), builder.Environment, app.Services.GetRequiredService<ILogger<OpenTtdRaumManager>>());
    Check(!absent.Liste().Verfuegbar, "missing binary explicit unavailable");
    try { await absent.ErstelleAsync(default); throw new Exception("unexpected missing install success"); }
    catch (OpenTtdFehler ex) { Check(ex.Status == 503, "missing binary creation -> 503"); }
    using (var exits = new OpenTtdRaumManager(Options.Create(new OpenTtdOptionen
    {
        InstalledNativeBinary = "/usr/bin/false"
    }), builder.Environment, app.Services.GetRequiredService<ILogger<OpenTtdRaumManager>>()))
    {
        var oldDirs = Directory.GetDirectories(Path.GetTempPath(), "karteikarten-openttd-*").ToHashSet();
        try { await exits.ErstelleAsync(default); throw new Exception("unexpected failed process success"); }
        catch (OpenTtdFehler ex) { Check(ex.Status == 503, "native startup exit -> explicit 503, no fallback"); }
        Check(Directory.GetDirectories(Path.GetTempPath(), "karteikarten-openttd-*")
            .All(oldDirs.Contains), "failed startup removes only its new temporary directory");
    }
    using (var cancelled = new CancellationTokenSource())
    {
        cancelled.Cancel();
        try { await manager.ErstelleAsync(cancelled.Token); throw new Exception("cancellation ignored"); }
        catch (OperationCanceledException) { Check(true, "cancelled creation does not start a native server"); }
    }
    using (var cancelStart = new CancellationTokenSource())
    {
        var oldDirs = Directory.GetDirectories(Path.GetTempPath(), "karteikarten-openttd-*").ToHashSet();
        var starting = manager.ErstelleAsync(cancelStart.Token);
        try { await manager.ErstelleAsync(default); throw new Exception("parallel creation allowed"); }
        catch (OpenTtdFehler ex) { Check(ex.Status == 429, "creation semaphore rejects simultaneous creation"); }
        cancelStart.Cancel();
        try { await starting; throw new Exception("in-flight creation cancellation ignored"); }
        catch (OperationCanceledException) { Check(true, "in-flight creation cancellation observed"); }
        Check(Directory.GetDirectories(Path.GetTempPath(), "karteikarten-openttd-*").All(oldDirs.Contains),
            "in-flight creation cancellation cleans its directory/process");
    }

    var rooms = new List<OpenTtdRaumDto>();
    for (int i = 0; i < 3; i++)
    {
        using var created = await http.PostAsync("/spiele/openttd/raeume",
            i == 0 ? null : JsonContent.Create(new { }));
        var body = await created.Content.ReadAsStringAsync();
        Check(created.StatusCode == HttpStatusCode.Created, $"real native room {i + 1} -> 201 ({body})");
        var room = System.Text.Json.JsonSerializer.Deserialize<OpenTtdRaumDto>(body,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        rooms.Add(room);
        Check(room.Name == $"OpenTTD-Tisch-{room.Code}" && room.Verbindungen == 0,
            "room name / connection count DTO");
    }
    var dirs = Directory.GetDirectories(Path.GetTempPath(), "karteikarten-openttd-*")
        .Where(d => !before.Contains(d)).ToArray();
    Check(dirs.Length == 3, "three dedicated private directories");
    foreach (var dir in dirs)
    {
        if (!OperatingSystem.IsWindows())
            Check(File.GetUnixFileMode(dir) == (UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute), "temporary room directory mode 0700");
        var cfg = await File.ReadAllTextAsync(Path.Combine(dir, "raum.cfg"));
        Check(cfg.Contains("map_x = 8") && cfg.Contains("map_y = 8") &&
            cfg.Contains("min_active_clients = 1") && cfg.Contains("server_game_type = local"),
            "small local paused world configured");
    }
    using var fourth = await http.PostAsync("/spiele/openttd/raeume", null);
    Check(fourth.StatusCode == HttpStatusCode.Conflict, "fourth room rejected with 409");

    var roomCode = rooms[0].Code;
    var sockets = new List<OpenTtdRaumManager.Verbindung>();
    try
    {
        for (int i = 0; i < OpenTtdRaumManager.MaxVerbindungen; i++) sockets.Add(manager.Verbinde(roomCode));
        Check(manager.Hole(roomCode).Verbindungen == 32, "connection leases counted, not players");
        try { manager.Verbinde(roomCode); throw new Exception("cap failed"); }
        catch (OpenTtdFehler ex) { Check(ex.Status == 429, "socket capacity rejects connection 33"); }
    }
    finally { foreach (var lease in sockets) lease.Dispose(); }
    Check(manager.Hole(roomCode).Verbindungen == 0, "leases released without count leak");

    // Test private lifecycle state without adding production-only clock/TTL options or waiting 10 min.
    var dictionary = (IDictionary)typeof(OpenTtdRaumManager)
        .GetField("raeume", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;
    object State(string code) => dictionary[code]!;
    DateTimeOffset? Idle(string code) => (DateTimeOffset?)State(code).GetType()
        .GetProperty("LeerSeit")!.GetValue(State(code));
    Check(Idle(rooms[1].Code) == rooms[1].ErstelltAm, "no-client TTL begins after successful creation");
    using (manager.Verbinde(roomCode))
        Check(Idle(roomCode) == null, "active connection disables idle TTL");
    Check(Idle(roomCode) >= rooms[0].ErstelltAm, "last disconnect resets idle TTL");

    using (var lease = manager.Verbinde(roomCode))
    using (var client = new TcpClient())
    {
        await client.ConnectAsync(IPAddress.Loopback, lease.Port);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await client.GetStream().WriteAsync(new byte[] { 3, 0, 7 }, timeout.Token);
        var buffer = new byte[4096];
        await client.GetStream().ReadExactlyAsync(buffer.AsMemory(0, 3), timeout.Token);
        var count = buffer[0] | (buffer[1] << 8);
        await client.GetStream().ReadExactlyAsync(buffer.AsMemory(3, count - 3), timeout.Token);
        Check(count > 3 && buffer[2] == 6 &&
            Encoding.UTF8.GetString(buffer, 0, count).Contains($"OpenTTD-Tisch-{roomCode}"),
            "real TCP OpenTTD game-info request answered with correct server name");
        Check(BitConverter.ToUInt16(buffer, count - 6) == 256 &&
            BitConverter.ToUInt16(buffer, count - 4) == 256,
            "actual native game-info confirms 256x256 world");
        Check(buffer[3] == 7 && BitConverter.ToUInt32(buffer, 13) == uint.MaxValue && buffer[18] == 0,
            "actual native game-info confirms no game script or external NewGRFs");
        var portHex = lease.Port.ToString("X4");
        foreach (var procNet in new[] { "/proc/net/tcp", "/proc/net/udp", "/proc/net/tcp6", "/proc/net/udp6" })
        {
            var bindings = (await File.ReadAllLinesAsync(procNet)).Skip(1)
                .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1])
                .Where(a => a.EndsWith(":" + portHex)).ToArray();
            Check(bindings.All(a => a == "0100007F:" + portHex),
                $"native game port bound only to IPv4 loopback ({procNet})");
        }
    }
    var wsUri = new Uri(address.Replace("http://", "ws://") + $"/spiele/openttd/raeume/{roomCode}/socket");
    foreach (var origin in new string?[] { null, "https://evil.test" })
    {
        using var bad = new ClientWebSocket();
        if (origin != null) bad.Options.SetRequestHeader("Origin", origin);
        try { await bad.ConnectAsync(wsUri, default); throw new Exception("origin bypass"); }
        catch (WebSocketException) { Check(true, "real WS handshake rejects absent/foreign Origin"); }
    }
    using (var ws = new ClientWebSocket())
    {
        ws.Options.SetRequestHeader("Origin", address);
        ws.Options.AddSubProtocol("binary");
        await ws.ConnectAsync(wsUri, default);
        Check(ws.SubProtocol == "binary", "binary WS subprotocol negotiated");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await ws.SendAsync(new byte[] { 3 }, WebSocketMessageType.Binary, false, timeout.Token);
        await ws.SendAsync(new byte[] { 0, 7 }, WebSocketMessageType.Binary, true, timeout.Token);
        var buffer = new byte[4096];
        var result = await ws.ReceiveAsync(buffer, timeout.Token);
        Check(result.MessageType == WebSocketMessageType.Binary && result.Count > 3 && buffer[2] == 6,
            "fragmented WS -> transparent native TCP -> binary WS response");
        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "test complete", timeout.Token);
    }
    using (var ws = new ClientWebSocket())
    {
        ws.Options.SetRequestHeader("Origin", address);
        await ws.ConnectAsync(wsUri, default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await ws.SendAsync(Encoding.UTF8.GetBytes("text"), WebSocketMessageType.Text, true, timeout.Token);
        var result = await ws.ReceiveAsync(new byte[64], timeout.Token);
        Check(result.CloseStatus == WebSocketCloseStatus.InvalidMessageType, "text WS rejected with 1003");
    }
    // Discover ONLY processes whose command line contains our newly created config path.
    // Never use name-based kill; cleanup remains manager-owned.
    foreach (var procPath in Directory.GetDirectories("/proc"))
    {
        if (!int.TryParse(Path.GetFileName(procPath), out var pid)) continue;
        try
        {
            var cmd = await File.ReadAllTextAsync(Path.Combine(procPath, "cmdline"));
            if (dirs.Any(d => cmd.Contains(Path.Combine(d, "raum.cfg") + '\0')))
                ownProcesses.Add(Process.GetProcessById(pid));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }
    Check(ownProcesses.Count == 3, "exactly three owned native processes");

    // Terminate only this test's second server; the manager must expose its real death, not fallback success.
    var second = State(rooms[1].Code);
    var secondProcess = (Process)second.GetType().GetProperty("Prozess")!.GetValue(second)!;
    secondProcess.Kill();
    await secondProcess.WaitForExitAsync();
    using (var dead = await http.GetAsync($"/spiele/openttd/raeume/{rooms[1].Code}"))
        Check(dead.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound,
            "actual native exit -> explicit unavailable/removed room");
    var third = State(rooms[2].Code);
    third.GetType().GetProperty("LeerSeit")!.SetValue(third,
        DateTimeOffset.UtcNow - OpenTtdRaumManager.Leerlaufzeit - TimeSpan.FromSeconds(1));
    var sweepLimit = Stopwatch.StartNew();
    while (sweepLimit.Elapsed < TimeSpan.FromSeconds(10) && manager.Liste().Raeume.Count > 1)
        await Task.Delay(100);
    Check(manager.Liste().Raeume.Count == 1, "idle TTL and exited-room sweeper remove only expired/dead rooms");
    Check(manager.Hole(roomCode).Code == roomCode, "non-expired room survives cleanup");
    await app.StopAsync();
    Check(ownProcesses.All(p => p.HasExited), "host shutdown quits all owned processes");
    Check(dirs.All(d => !Directory.Exists(d)), "host shutdown deletes only owned temporary directories");
    Console.WriteLine($"PASS: {checks} focused checks complete");
}
finally
{
    await app.StopAsync();
    foreach (var p in ownProcesses) p.Dispose();
}

sealed class FragmentSocket : WebSocket
{
    public override WebSocketCloseStatus? CloseStatus => null;
    public override string? CloseStatusDescription => null;
    public override WebSocketState State => WebSocketState.Open;
    public override string? SubProtocol => null;
    public override void Abort() { }
    public override void Dispose() { }
    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription,
        CancellationToken cancellationToken) => Task.CompletedTask;
    public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription,
        CancellationToken cancellationToken) => Task.CompletedTask;
    public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        buffer.AsSpan().Clear();
        return Task.FromResult(new WebSocketReceiveResult(buffer.Count, WebSocketMessageType.Binary, false));
    }
    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType,
        bool endOfMessage, CancellationToken cancellationToken) => Task.CompletedTask;
}
