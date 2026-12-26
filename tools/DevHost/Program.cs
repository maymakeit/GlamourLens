// Runs the real GlamourLens endpoint (guard + protocol) outside the game with fake tools.
// Used for the cross-origin browser test and to check client registration. Usage:
//   dotnet run --project tools/DevHost -- <port> <token>
using GlamourLens.Core.Endpoint;
using GlamourLens.Core.Mcp;

var port = int.Parse(args[0]);
var token = args[1];
var host = new ConsoleHost();
var protocol = new McpProtocol(
[
    new ToolDefinition("get_position", ToolKind.Read, "Fake position for testing.", Schema.Object(),
        (_, _) => Task.FromResult(ToolResult.Json(new { zone = "Limsa Lominsa Lower Decks", x = 9.6, y = 11.4, fake = true }))),
    new ToolDefinition("try_on", ToolKind.Display, "Fake Try On for testing.", Schema.Object(),
        (_, _) => Task.FromResult(ToolResult.Json(new { shown = "nothing (DevHost)", fake = true }))),
], host, "devhost");

using var server = new LoopbackServer(new EndpointGuard(token, port), protocol.Handle, host.Audit);
server.Start(port);
Console.WriteLine($"DevHost listening on http://127.0.0.1:{port}/mcp");
await Task.Delay(Timeout.Infinite);

sealed class ConsoleHost : IToolHost
{
    public string? DisplayBlockedReason() => null;
    public void Audit(string line) => Console.WriteLine($"[audit] {line}");
    public void Notify(string message) => Console.WriteLine($"[toast] {message}");
}
