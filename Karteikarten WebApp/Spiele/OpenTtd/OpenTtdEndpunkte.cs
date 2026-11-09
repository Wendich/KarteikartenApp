using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;

namespace Karteikarten_WebApp.Spiele.OpenTtd;

public static class OpenTtdEndpunkte
{
    public const int MaxNachrichtBytes = 1024 * 1024;

    public static void MapOpenTtdEndpunkte(this WebApplication app)
    {
        app.MapGet("/spiele/openttd/raeume", (OpenTtdRaumManager manager) => manager.Liste())
            .AllowAnonymous().RequireRateLimiting("spiel");
        app.MapPost("/spiele/openttd/raeume", async (HttpRequest request, OpenTtdRaumManager manager, CancellationToken ct) =>
        {
            if (!GleicheOrigin(request))
                return Results.Problem(statusCode: 403, title: "Raumerstellung von dieser Origin nicht erlaubt.");
            if (request.ContentLength is > 1024)
                return Results.Problem(statusCode: 413, title: "Die Anfrage zur Raumerstellung ist zu groß.");
            var body = new byte[1025];
            var length = 0;
            while (length < body.Length)
            {
                var read = await request.Body.ReadAsync(body.AsMemory(length), ct);
                if (read == 0) break;
                length += read;
            }
            if (length > 1024)
                return Results.Problem(statusCode: 413, title: "Die Anfrage zur Raumerstellung ist zu groß.");
            if (length > 0 && !request.HasJsonContentType())
                return Results.Problem(statusCode: 415, title: "Für die Raumerstellung wird JSON erwartet.");
            try
            {
                var room = await manager.ErstelleAsync(ct);
                return Results.Created($"/spiele/openttd/raeume/{room.Code}", room);
            }
            catch (OpenTtdFehler ex) { return Problem(ex); }
        }).AllowAnonymous().RequireRateLimiting("openttd-erstellen");
        app.MapGet("/spiele/openttd/raeume/{code}", (string code, OpenTtdRaumManager manager) =>
        {
            try { return Results.Ok(manager.Hole(code)); }
            catch (OpenTtdFehler ex) { return Problem(ex); }
        }).AllowAnonymous().RequireRateLimiting("spiel");
        app.MapGet("/spiele/openttd/raeume/{code}/socket", ProxyAsync)
            .AllowAnonymous().RequireRateLimiting("spiel");
    }

    private static IResult Problem(OpenTtdFehler ex) =>
        Results.Problem(statusCode: ex.Status, title: "OpenTTD-Raum nicht verfügbar", detail: ex.Message);

    public static bool GleicheOrigin(HttpRequest request)
    {
        var origins = request.Headers.Origin;
        if (origins.Count != 1 || string.IsNullOrEmpty(origins[0])) return false;
        string expected = $"{request.Scheme}://{request.Host}";
        // No "null", credentials, paths, trailing slash or multiple origins accepted.
        // Compare the exact browser serialization, not suffixes/substring host matches.
        return string.Equals(origins[0], expected, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task ProxyAsync(HttpContext context, string code, OpenTtdRaumManager manager,
        ILogger<OpenTtdRaumManager> logger)
    {
        if (!GleicheOrigin(context.Request))
        {
            await Results.Problem(statusCode: 403, title: "WebSocket-Origin nicht erlaubt").ExecuteAsync(context);
            return;
        }
        if (!context.WebSockets.IsWebSocketRequest)
        {
            await Results.Problem(statusCode: 400, title: "Ein binärer WebSocket ist erforderlich.").ExecuteAsync(context);
            return;
        }
        OpenTtdRaumManager.Verbindung lease;
        try { lease = manager.Verbinde(code); }
        catch (OpenTtdFehler ex) { await Problem(ex).ExecuteAsync(context); return; }
        using (lease)
        using (var tcp = new TcpClient { NoDelay = true })
        using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lease.Beendet))
        {
            try
            {
                using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                connect.CancelAfter(TimeSpan.FromSeconds(5));
                await tcp.ConnectAsync(IPAddress.Loopback, lease.Port, connect.Token);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                await Results.Problem(statusCode: 503, title: "Der native Raum ist nicht erreichbar.").ExecuteAsync(context);
                return;
            }
            var protocol = context.WebSockets.WebSocketRequestedProtocols.Contains("binary") ? "binary" : null;
            using var ws = await context.WebSockets.AcceptWebSocketAsync(protocol);
            var stream = tcp.GetStream();
            var up = ZumServerAsync(ws, stream, cancel.Token);
            var down = ZumBrowserAsync(ws, stream, cancel.Token);
            WebSocketCloseStatus close = WebSocketCloseStatus.NormalClosure;
            string reason = "Verbindung beendet.";
            try
            {
                var first = await Task.WhenAny(up, down);
                await first;
                if (lease.Beendet.IsCancellationRequested)
                {
                    close = WebSocketCloseStatus.EndpointUnavailable;
                    reason = "Der OpenTTD-Raum wurde beendet.";
                }
            }
            catch (ProxyFehler ex) { close = ex.Close; reason = ex.Message; }
            catch (OperationCanceledException) { close = WebSocketCloseStatus.EndpointUnavailable; reason = "Raum oder Verbindung beendet."; }
            catch (Exception ex) when (ex is WebSocketException or IOException or SocketException)
            {
                close = WebSocketCloseStatus.InternalServerError;
                reason = "Die Verbindung zum nativen Raum wurde unterbrochen.";
                logger.LogDebug("OpenTTD-Proxy für Raum {Code} unterbrochen ({Typ}).", code, ex.GetType().Name);
            }
            finally
            {
                cancel.Cancel();
                // Await both loops before disposal; no orphan receives/sends remain.
                try { await Task.WhenAll(up, down); }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or SocketException or ProxyFehler) { }
            }
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await ws.CloseOutputAsync(close, reason, closeTimeout.Token); }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { ws.Abort(); }
            }
        }
    }

    private static async Task ZumServerAsync(WebSocket ws, NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        int messageBytes = 0;
        while (true)
        {
            var result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close) return;
            if (result.MessageType != WebSocketMessageType.Binary)
                throw new ProxyFehler(WebSocketCloseStatus.InvalidMessageType, "Nur binäre Nachrichten sind erlaubt.");
            messageBytes += result.Count;
            if (messageBytes > MaxNachrichtBytes)
                throw new ProxyFehler(WebSocketCloseStatus.MessageTooBig, "Die Nachricht ist zu groß.");
            // No reassembly allocation: native TCP receives exactly the bytes, with backpressure.
            if (result.Count > 0) await stream.WriteAsync(buffer.AsMemory(0, result.Count), ct);
            if (result.EndOfMessage) messageBytes = 0;
        }
    }

    private static async Task ZumBrowserAsync(WebSocket ws, NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) != 0)
            await ws.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, ct);
    }

    private sealed class ProxyFehler(WebSocketCloseStatus close, string message) : Exception(message)
    {
        public WebSocketCloseStatus Close { get; } = close;
    }
}
