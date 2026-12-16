namespace Trekky.Mcp;

/// <summary>Settings under <c>Mcp</c>.</summary>
public sealed class McpServerOptions
{
    public const string Section = "Mcp";

    /// <summary>
    /// The API as this host reaches it: <c>http://api:8080</c> in Compose, <c>http://localhost:5080</c> in local dev.
    /// Requests keep the Host and scheme the MCP client used, so the API sees the same public origin either way.
    /// </summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>
    /// The Host clients reach this server by, with its port if it has one (<c>TREKKY_HOST</c> in production). When set,
    /// <c>/mcp</c> refuses any other Host with 421: the Host goes on to the API and into the token cache's key. Required
    /// outside Development.
    /// </summary>
    public string? PublicHost { get; set; }

    /// <summary>
    /// Browser origins allowed to call <c>/mcp</c>. Claude's connectors and the CLI send no Origin; a request from a
    /// web page does, and is refused unless its origin is listed here (the MCP spec's DNS-rebinding guard).
    /// </summary>
    public IList<string> AllowedOrigins { get; } = [];
}
