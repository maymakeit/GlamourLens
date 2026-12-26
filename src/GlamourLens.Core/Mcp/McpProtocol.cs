using System.Text.Json;
using System.Text.Json.Nodes;

namespace GlamourLens.Core.Mcp;

/// <summary>What a tool may do. There is deliberately no third kind: see ADR 0001.</summary>
public enum ToolKind
{
    /// <summary>Reads state; works in combat, cutscenes and while logged out (it may report "not available").</summary>
    Read,

    /// <summary>Shows something on the Owner's own screen only; refused in combat, cutscenes, loading and when logged out.</summary>
    Display,
    ModReload,
}

public sealed record LabeledPng(string Label, byte[] Bytes);

public sealed record ToolResult(string Text, bool IsError = false, byte[]? Png = null, IReadOnlyList<LabeledPng>? Images = null)
{
    public static ToolResult Json(object value) => new(JsonSerializer.Serialize(value, JsonOptions));
    public static ToolResult Error(string message) => new(message, true);

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
}

/// <summary>Thrown by a tool for an expected refusal, such as an ambiguous name or "in combat".</summary>
public sealed class ToolRefusal(string message) : Exception(message);

public sealed record ToolDefinition(
    string Name,
    ToolKind Kind,
    string Description,
    JsonObject InputSchema,
    Func<JsonObject, CancellationToken, Task<ToolResult>> Run);

/// <summary>Hooks the host supplies; the protocol layer stays free of game code.</summary>
public interface IToolHost
{
    /// <summary>Null when Display Actions are currently allowed, otherwise why not.</summary>
    string? DisplayBlockedReason();

    void Audit(string line);

    /// <summary>Called after a Display Action succeeds, for the in-game toast.</summary>
    void Notify(string message);
}

/// <summary>JSON-RPC 2.0 / MCP (Streamable HTTP, plain JSON responses) over a fixed tool list.</summary>
public sealed class McpProtocol
{
    private static readonly string[] SupportedVersions = ["2025-11-25", "2025-06-18", "2025-03-26"];
    private readonly IReadOnlyDictionary<string, ToolDefinition> tools;
    private readonly IToolHost host;
    private readonly string serverVersion;
    private int displayBusy;

    public McpProtocol(IEnumerable<ToolDefinition> tools, IToolHost host, string serverVersion)
    {
        this.tools = tools.ToDictionary(t => t.Name);
        this.host = host;
        this.serverVersion = serverVersion;
    }

    public IEnumerable<ToolDefinition> Tools => tools.Values;

    public async Task<string?> Handle(string body, CancellationToken ct)
    {
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(body); }
        catch (JsonException) { return Error(null, -32700, "parse error"); }

        if (parsed is not JsonObject msg) return Error(null, -32600, "batches and non-object messages are not supported");
        var id = msg["id"]?.DeepClone();
        var method = Text(msg["method"]);
        if (method is null) return id is null ? null : Error(id, -32600, "method must be a string");
        if (id is null) return null; // notification, e.g. notifications/initialized

        try
        {
            return method switch
            {
                "initialize" => Result(id, Initialize(msg["params"] as JsonObject)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(id, ListTools()),
                "tools/call" => Result(id, await CallTool(msg["params"] as JsonObject, ct).ConfigureAwait(false)),
                _ => Error(id, -32601, $"method not found: {method}"),
            };
        }
        catch (Exception ex)
        {
            host.Audit($"internal error in {method}: {ex}");
            return Error(id, -32603, "internal error");
        }
    }

    private JsonObject Initialize(JsonObject? p)
    {
        var requested = Text(p?["protocolVersion"]);
        return new JsonObject
        {
            ["protocolVersion"] = SupportedVersions.Contains(requested) ? requested : SupportedVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "glamourlens", ["version"] = serverVersion },
            ["instructions"] =
                "GlamourLens reads the player's FFXIV glamour state and position and can show things on their own screen " +
                "(Try On window, map Flag, a Snapshot of Try On). It cannot chat, act, move, equip or buy, and nothing it does " +
                "reaches the game server. Names are matched in English and the client language; when a name is ambiguous the " +
                "tool returns candidates and does nothing, so ask the player or retry with an id. Job and level never limit " +
                "glamour; race and gender locks do. Display tools are refused in combat, cutscenes and loading screens.",
        };
    }

    private JsonObject ListTools()
    {
        var list = new JsonArray();
        foreach (var t in tools.Values.OrderBy(t => t.Name))
        {
            list.Add(new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = (t.Kind == ToolKind.ModReload ? "[Global mod reload] " : t.Kind == ToolKind.Display ? "[Display Action: shows on the player's screen only] " : "[Read] ") + t.Description,
                ["inputSchema"] = t.InputSchema.DeepClone(),
                ["annotations"] = new JsonObject
                {
                    ["readOnlyHint"] = t.Kind == ToolKind.Read,
                    ["destructiveHint"] = false,
                    ["openWorldHint"] = false,
                },
            });
        }

        return new JsonObject { ["tools"] = list };
    }

    private async Task<JsonObject> CallTool(JsonObject? p, CancellationToken ct)
    {
        var name = Text(p?["name"]) ?? "";
        var args = p?["arguments"] as JsonObject ?? new JsonObject();
        var argText = args.ToJsonString();
        if (argText.Length > 400) argText = argText[..400] + "…";

        if (!tools.TryGetValue(name, out var tool))
        {
            host.Audit($"refused unknown tool {name} {argText}");
            return ToContent(ToolResult.Error($"Unknown tool '{name}'. GlamourLens has no chat, action, movement, equip or purchase tools."));
        }

        if (tool.Kind != ToolKind.Read && host.DisplayBlockedReason() is { } blocked)
        {
            host.Audit($"refused {name} {argText}: {blocked}");
            return ToContent(ToolResult.Error($"Refused: {blocked}. Reads still work."));
        }

        ToolResult result;
        // Keep a multi-frame preview operation exclusive without blocking reads.
        var exclusive = tool.Kind != ToolKind.Read;
        if (exclusive && Interlocked.Exchange(ref displayBusy, 1) != 0)
        {
            host.Audit($"refused {name}: display busy");
            return ToContent(ToolResult.Error("Another display action is in progress. Retry when it finishes."));
        }
        try { result = await tool.Run(args, ct).ConfigureAwait(false); }
        catch (ToolRefusal r) { result = ToolResult.Error(r.Message); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or KeyNotFoundException)
        {
            result = ToolResult.Error(ex.Message);
        }

        finally { if (exclusive) Volatile.Write(ref displayBusy, 0); }

        var shortResult = result.Text.Length > 300 ? result.Text[..300] + "…" : result.Text;
        host.Audit($"{name} {argText} -> {(result.IsError ? "error" : "ok")}{(result.Png is null ? "" : $" +png {result.Png.Length}B")}: {shortResult}");
        return ToContent(result);
    }

    private static JsonObject ToContent(ToolResult r)
    {
        var content = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = r.Text } };
        if (r.Png is not null)
            content.Add(new JsonObject { ["type"] = "image", ["mimeType"] = "image/png", ["data"] = Convert.ToBase64String(r.Png) });
        if (r.Images != null)
            foreach (var image in r.Images)
            {
                content.Add(new JsonObject { ["type"] = "text", ["text"] = image.Label });
                content.Add(new JsonObject { ["type"] = "image", ["mimeType"] = "image/png", ["data"] = Convert.ToBase64String(image.Bytes) });
            }
        return new JsonObject { ["content"] = content, ["isError"] = r.IsError };
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string Result(JsonNode id, JsonNode result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString();

    private static string Error(JsonNode? id, int code, string message) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();
}

/// <summary>Small helpers for building input schemas and reading arguments.</summary>
public static class Schema
{
    public static JsonObject Object(params (string Name, JsonObject Schema, bool Required)[] props)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (n, s, r) in props)
        {
            properties[n] = s;
            if (r) required.Add(n);
        }

        return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false };
    }

    public static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };
    public static JsonObject Num(string description) => new() { ["type"] = "number", ["description"] = description };
    public static JsonObject Bool(string description) => new() { ["type"] = "boolean", ["description"] = description };
    public static JsonObject NameOrId(string description) => new() { ["type"] = new JsonArray("string", "integer"), ["description"] = description };

    public static JsonObject Array(JsonObject items, string description, int maxItems) =>
        new() { ["type"] = "array", ["items"] = items, ["description"] = description, ["minItems"] = 1, ["maxItems"] = maxItems };

    public static string? GetString(this JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static double? GetNumber(this JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    public static bool GetBool(this JsonObject args, string name, bool fallback) =>
        args[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    /// <summary>An argument that may be a name or a numeric id, as text.</summary>
    public static string? GetNameOrId(this JsonObject args, string name) => args[name] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<long>(out var l) => l.ToString(),
        _ => null,
    };
}
