using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GlamourLens.Core.Endpoint;

/// <summary>
/// A deliberately small HTTP/1.1 server: loopback only, one request per connection,
/// bounded head and body, no CORS headers ever. Requests pass <see cref="EndpointGuard"/>
/// before their body is read.
/// </summary>
public sealed class LoopbackServer : IDisposable
{
    private const int MaxHeadBytes = 16 * 1024;
    private const int MaxBodyBytes = 256 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly EndpointGuard guard;
    private readonly Func<string, CancellationToken, Task<string?>> handleJson;
    private readonly Action<string> audit;
    private readonly CancellationTokenSource cts = new();
    private TcpListener? listener;

    /// <param name="handleJson">Gets the request body; returns a JSON response, or null for 202 Accepted (notifications).</param>
    /// <param name="audit">Receives one line per request, accepted or refused.</param>
    public LoopbackServer(EndpointGuard guard, Func<string, CancellationToken, Task<string?>> handleJson, Action<string> audit)
    {
        this.guard = guard;
        this.handleJson = handleJson;
        this.audit = audit;
    }

    public int Port { get; private set; }

    public void Start(int port)
    {
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Server.ExclusiveAddressUse = true;
        l.Start();
        listener = l;
        Port = ((IPEndPoint)l.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptLoop(l, cts.Token));
    }

    private async Task AcceptLoop(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await l.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch { break; }
            _ = Task.Run(() => Serve(client, ct), CancellationToken.None);
        }
    }

    private async Task Serve(TcpClient client, CancellationToken outer)
    {
        using var _ = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(outer);
        timeout.CancelAfter(RequestTimeout);
        var ct = timeout.Token;
        try
        {
            // Belt and braces: the socket is bound to loopback, but check the peer anyway.
            if (client.Client.RemoteEndPoint is not IPEndPoint { Address: var addr } || !IPAddress.IsLoopback(addr))
                return;

            var stream = client.GetStream();
            var (head, leftover) = await ReadHead(stream, ct).ConfigureAwait(false);
            if (head is null)
            {
                await Respond(stream, 400, "{\"error\":\"malformed request\"}", ct).ConfigureAwait(false);
                audit("refused 400: malformed request head");
                return;
            }

            var verdict = guard.Check(head);
            if (!verdict.Allowed)
            {
                audit($"refused {verdict.Status} {head.Method} {head.Path}: {verdict.Reason}");
                await Respond(stream, verdict.Status, $"{{\"error\":{System.Text.Json.JsonSerializer.Serialize(verdict.Reason)}}}", ct).ConfigureAwait(false);
                return;
            }

            if (!int.TryParse(head.Header("content-length"), out var length) || length < 0 || length > MaxBodyBytes)
            {
                audit("refused 411/413: missing or oversized Content-Length");
                await Respond(stream, 413, "{\"error\":\"Content-Length required, at most 256 KiB\"}", ct).ConfigureAwait(false);
                return;
            }

            var body = new byte[length];
            var have = Math.Min(leftover.Length, length);
            leftover.AsSpan(0, have).CopyTo(body);
            while (have < length)
            {
                var n = await stream.ReadAsync(body.AsMemory(have, length - have), ct).ConfigureAwait(false);
                if (n == 0) return;
                have += n;
            }

            // The read timeout stops slow or stalled clients; it must not cut off a tool that is
            // still running, or a Display Action would happen with no reply and be retried.
            var response = await handleJson(Encoding.UTF8.GetString(body), outer).ConfigureAwait(false);
            if (response is null) await Respond(stream, 202, null, outer).ConfigureAwait(false);
            else await Respond(stream, 200, response, outer).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (Exception ex) { audit($"error: {ex.GetType().Name}: {ex.Message}"); }
    }

    private static async Task<(RequestHead?, byte[])> ReadHead(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeadBytes];
        var filled = 0;
        while (filled < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(filled), ct).ConfigureAwait(false);
            if (n == 0) return (null, []);
            filled += n;
            var end = buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8);
            if (end < 0) continue;

            var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
            var start = lines[0].Split(' ');
            if (start.Length != 3 || !start[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return (null, []);

            var headers = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon <= 0) return (null, []);
                var name = line[..colon].Trim().ToLowerInvariant();
                // Duplicate security-relevant headers are ambiguous; refuse rather than pick one.
                if (!headers.TryAdd(name, line[(colon + 1)..].Trim())) return (null, []);
            }

            return (new RequestHead(start[0], start[1], headers), buffer[(end + 4)..filled]);
        }

        return (null, []);
    }

    private static async Task Respond(NetworkStream stream, int status, string? json, CancellationToken ct)
    {
        var payload = json is null ? [] : Encoding.UTF8.GetBytes(json);
        var head = new StringBuilder()
            .Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n")
            .Append("Content-Length: ").Append(payload.Length).Append("\r\n")
            .Append("Cache-Control: no-store\r\n")
            .Append("Connection: close\r\n");
        if (json is not null) head.Append("Content-Type: application/json; charset=utf-8\r\n");
        head.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct).ConfigureAwait(false);
        if (payload.Length > 0) await stream.WriteAsync(payload, ct).ConfigureAwait(false);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK", 202 => "Accepted", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden",
        404 => "Not Found", 405 => "Method Not Allowed", 413 => "Payload Too Large", 415 => "Unsupported Media Type",
        _ => "Error",
    };

    public void Dispose()
    {
        cts.Cancel();
        listener?.Stop();
        listener = null;
    }
}
