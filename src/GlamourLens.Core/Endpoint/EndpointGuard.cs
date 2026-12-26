using System.Security.Cryptography;
using System.Text;

namespace GlamourLens.Core.Endpoint;

/// <summary>A parsed HTTP request head, before any body is trusted.</summary>
public sealed record RequestHead(string Method, string Target, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
    public string Path => Target.Split('?', 2)[0];
    public string? Query => Target.Contains('?') ? Target.Split('?', 2)[1] : null;
}

public sealed record GuardVerdict(bool Allowed, int Status, string Reason)
{
    public static readonly GuardVerdict Allow = new(true, 200, "ok");
    public static GuardVerdict Deny(int status, string reason) => new(false, status, reason);
}

/// <summary>
/// Decides whether a request may reach the MCP handler. Every rule here exists because of
/// docs/adr/0001-local-only-display-only.md: no browser (any Origin), exact Host (no DNS
/// rebinding), token only in the Authorization header, JSON POSTs to /mcp only.
/// </summary>
public sealed class EndpointGuard
{
    public const string McpPath = "/mcp";
    private readonly byte[] token;
    private readonly string expectedHost;

    public EndpointGuard(string token, int port)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 32)
            throw new ArgumentException("A generated token of at least 32 characters is required; there is no token-less mode.", nameof(token));
        this.token = Encoding.UTF8.GetBytes(token);
        expectedHost = $"127.0.0.1:{port}";
    }

    public GuardVerdict Check(RequestHead head)
    {
        // A browser always sends Origin on cross-origin requests and preflights. No legitimate client here does.
        if (head.Headers.ContainsKey("origin"))
            return GuardVerdict.Deny(403, "Origin header present: browser requests are refused");

        // Anything browser-shaped without Origin still fails these.
        if (head.Header("host") != expectedHost)
            return GuardVerdict.Deny(403, $"Host must be exactly {expectedHost}");

        if (head.Path != McpPath)
            return GuardVerdict.Deny(404, "not found");

        if (head.Query is { Length: > 0 } q &&
            q.Split('&').Any(p => p.Split('=', 2)[0].Equals("token", StringComparison.OrdinalIgnoreCase)))
            return GuardVerdict.Deny(400, "token in the URL is refused; use the Authorization header");

        if (!TokenMatches(head.Header("authorization")))
            return GuardVerdict.Deny(401, "missing or wrong bearer token");

        if (head.Method != "POST")
            return GuardVerdict.Deny(405, "only POST is supported (no SSE stream)");

        var contentType = head.Header("content-type") ?? "";
        if (!contentType.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase))
            return GuardVerdict.Deny(415, "Content-Type must be application/json");

        return GuardVerdict.Allow;
    }

    private bool TokenMatches(string? authorization)
    {
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.Ordinal))
            return false;
        var given = Encoding.UTF8.GetBytes(authorization["Bearer ".Length..].Trim());
        return CryptographicOperations.FixedTimeEquals(given, token);
    }

    /// <summary>A new random token: 32 bytes, URL-safe base64 (43 characters).</summary>
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
