namespace Trekky.Mcp;

/// <summary>
/// The Trekky MCP server (TREK-50, ADR-0039): a separate host that offers Trekky's work items as MCP tools over
/// Streamable HTTP at <c>/mcp</c> and does every read and write through the REST API with the caller's own credentials.
/// Not top-level statements: the API's tests reference both hosts, and two global <c>Program</c> types would clash.
/// </summary>
public sealed class Program
{
    private Program()
    {
    }

    public static void Main(string[] args) => McpServerApp.Build(args).Run();
}
