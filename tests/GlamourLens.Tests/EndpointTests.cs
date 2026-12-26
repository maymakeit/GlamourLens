using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GlamourLens.Core.Endpoint;
using GlamourLens.Core.Mcp;

namespace GlamourLens.Tests;

/// <summary>Drives the real loopback server over raw sockets, so every header is exactly what we send.</summary>
public sealed class EndpointTests : IDisposable
{
    private readonly string token = EndpointGuard.NewToken();
    private readonly LoopbackServer server;
    private readonly FakeHost host = new();
    private readonly int port;
    private int handlerCalls;

    public EndpointTests()
    {
        port = FreePort();
        var protocol = new McpProtocol(
        [
            new ToolDefinition("get_position", ToolKind.Read, "test read", Schema.Object(), (_, _) => Task.FromResult(ToolResult.Json(new { zone = "Limsa" }))),
            new ToolDefinition("try_on", ToolKind.Display, "test display", Schema.Object(), (_, _) => Task.FromResult(ToolResult.Json(new { shown = true }))),
            new ToolDefinition("snapshot_try_on_angles", ToolKind.Display, "test angles", Schema.Object(),
                (_, _) => Task.FromResult(new ToolResult("Angles", Images:
                    [new("Front", [1]), new("Side", [2]), new("Back", [3])]))),
            new ToolDefinition("reload_penumbra_mod", ToolKind.ModReload, "reload", Schema.Object(), (_, _) => Task.FromResult(ToolResult.Json(new { ok = true }))),
        ], host, "test");
        server = new LoopbackServer(new EndpointGuard(token, port), (body, ct) =>
        {
            Interlocked.Increment(ref handlerCalls);
            return protocol.Handle(body, ct);
        }, host.Audit);
        server.Start(port);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private const string Init = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""";

    private async Task<(int Status, string Head, string Body)> Send(
        string method = "POST", string target = "/mcp", string? host = null, string? auth = "default",
        string body = Init, string contentType = "application/json", params string[] extra)
    {
        var sb = new StringBuilder($"{method} {target} HTTP/1.1\r\n");
        sb.Append($"Host: {host ?? $"127.0.0.1:{port}"}\r\n");
        if (auth == "default") sb.Append($"Authorization: Bearer {token}\r\n");
        else if (auth is not null) sb.Append($"Authorization: {auth}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        foreach (var e in extra) sb.Append(e).Append("\r\n");
        var bytes = Encoding.UTF8.GetBytes(body);
        sb.Append($"Content-Length: {bytes.Length}\r\n\r\n");

        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        var s = c.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
        await s.WriteAsync(bytes);
        using var r = new StreamReader(s);
        var all = await r.ReadToEndAsync();
        var split = all.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var head = all[..split];
        return (int.Parse(head.Split(' ')[1]), head, all[(split + 4)..]);
    }

    [Fact]
    public async Task Valid_request_initializes()
    {
        var (status, head, body) = await Send();
        Assert.Equal(200, status);
        Assert.Equal("glamourlens", JsonNode.Parse(body)!["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.DoesNotContain("Access-Control", head, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public async Task No_token_is_refused() => await AssertRefused(401, auth: null);
    [Fact] public async Task Wrong_token_is_refused() => await AssertRefused(401, auth: "Bearer " + EndpointGuard.NewToken());
    [Fact] public async Task Basic_auth_is_refused() => await AssertRefused(401, auth: "Basic " + Convert.ToBase64String("a:b"u8.ToArray()));

    [Fact] public async Task Origin_is_refused_even_with_valid_token() =>
        await AssertRefused(403, extra: "Origin: https://evil.example");

    [Fact] public async Task Null_origin_is_refused() => await AssertRefused(403, extra: "Origin: null");

    [Fact] public async Task Browser_preflight_is_refused() =>
        await AssertRefused(403, method: "OPTIONS", auth: null, body: "", extra: ["Origin: https://evil.example", "Access-Control-Request-Method: POST"]);

    [Fact] public async Task Localhost_host_is_refused() => await AssertRefused(403, host: $"localhost:{port}");
    [Fact] public async Task Rebinding_host_is_refused() => await AssertRefused(403, host: $"attacker.example:{port}");
    [Fact] public async Task Missing_port_in_host_is_refused() => await AssertRefused(403, host: "127.0.0.1");

    [Fact] public async Task Token_in_url_is_refused_even_with_valid_header() =>
        await AssertRefused(400, target: $"/mcp?token={token}");

    [Fact] public async Task Get_is_refused() => await AssertRefused(405, method: "GET", body: "");
    [Fact] public async Task Text_plain_is_refused() => await AssertRefused(415, contentType: "text/plain");
    [Fact] public async Task Form_post_is_refused() => await AssertRefused(415, contentType: "application/x-www-form-urlencoded");
    [Fact] public async Task Other_paths_are_refused() => await AssertRefused(404, target: "/tools");

    [Fact] public async Task Duplicate_host_header_is_refused() =>
        await AssertRefused(400, extra: "Host: evil.example");

    private async Task AssertRefused(int expected, string method = "POST", string target = "/mcp", string? host = null,
        string? auth = "default", string body = Init, string contentType = "application/json", params string[] extra)
    {
        var (status, head, _) = await Send(method, target, host, auth, body, contentType, extra);
        Assert.Equal(expected, status);
        Assert.DoesNotContain("Access-Control", head, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, handlerCalls);
        Assert.Contains(this.host.Lines, l => l.StartsWith("refused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Game_action_names_do_not_exist()
    {
        foreach (var name in new[] { "send_chat", "slash_command", "execute_action", "equip_gearset", "call_plugin_ipc", "mem_write", "install_plugin", "apply_design" })
        {
            var (_, _, body) = await Send(body: "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + name + "\",\"arguments\":{}}}");
            Assert.True(JsonNode.Parse(body)!["result"]!["isError"]!.GetValue<bool>(), name);
        }
    }

    [Fact]
    public async Task Display_actions_are_refused_when_blocked_but_reads_work()
    {
        host.Blocked = "in combat";
        var (_, _, display) = await Send(body: """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"try_on","arguments":{}}}""");
        Assert.True(JsonNode.Parse(display)!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("in combat", display);
        var (_, _, reload) = await Send(body: """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"reload_penumbra_mod"}}""");
        Assert.Contains("in combat", reload);

        var (_, _, read) = await Send(body: """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_position","arguments":{}}}""");
        Assert.False(JsonNode.Parse(read)!["result"]!["isError"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":5}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":{"x":1}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"initialize","params":{"protocolVersion":42}}""")]
    public async Task Malformed_fields_get_a_json_rpc_reply(string body)
    {
        var (status, _, reply) = await Send(body: body);
        Assert.Equal(200, status);
        Assert.Equal(7, JsonNode.Parse(reply)!["id"]!.GetValue<int>());
    }

    [Fact]
    public async Task Notifications_get_202()
    {
        var (status, _, body) = await Send(body: """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        Assert.Equal(202, status);
        Assert.Equal("", body);
    }

    [Fact]
    public async Task Angle_labels_precede_their_corresponding_images()
    {
        var (_, _, body) = await Send(body: """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"snapshot_try_on_angles"}}""");
        var content = JsonNode.Parse(body)!["result"]!["content"]!.AsArray();
        Assert.Equal(7, content.Count);
        string[] labels = ["Front", "Side", "Back"];
        for (int i = 0; i < labels.Length; i++)
        {
            Assert.Equal(labels[i], content[1 + 2 * i]!["text"]!.GetValue<string>());
            var image = content[2 + 2 * i]!;
            Assert.Equal("image/png", image["mimeType"]!.GetValue<string>());
            Assert.Equal(new byte[] { (byte)(i + 1) }, Convert.FromBase64String(image["data"]!.GetValue<string>()));
        }
    }

    [Fact]
    public async Task Tools_list_marks_kinds()
    {
        var (_, _, body) = await Send(body: """{"jsonrpc":"2.0","id":5,"method":"tools/list"}""");
        var tools = JsonNode.Parse(body)!["result"]!["tools"]!.AsArray();
        Assert.True(tools.First(t => t!["name"]!.GetValue<string>() == "get_position")!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        var reload = tools.First(t => t!["name"]!.GetValue<string>() == "reload_penumbra_mod")!;
        Assert.Contains("Global mod reload", reload["description"]!.GetValue<string>());
        Assert.False(reload["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.False(tools.First(t => t!["name"]!.GetValue<string>() == "try_on")!["annotations"]!["destructiveHint"]!.GetValue<bool>());
    }

    [Fact]
    public void Short_tokens_are_rejected_at_construction() =>
        Assert.Throws<ArgumentException>(() => new EndpointGuard("short", 1234));

    [Fact]
    public void Generated_tokens_are_long_and_distinct()
    {
        var a = EndpointGuard.NewToken();
        Assert.True(a.Length >= 43);
        Assert.NotEqual(a, EndpointGuard.NewToken());
    }

    public void Dispose() => server.Dispose();

    private sealed class FakeHost : IToolHost
    {
        public string? Blocked { get; set; }
        public List<string> Lines { get; } = [];
        public string? DisplayBlockedReason() => Blocked;
        public void Audit(string line) { lock (Lines) Lines.Add(line); }
        public void Notify(string message) { }
    }
}
