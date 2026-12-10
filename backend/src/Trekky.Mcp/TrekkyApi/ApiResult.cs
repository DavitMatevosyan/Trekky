using System.Text.Json.Nodes;

namespace Trekky.Mcp.TrekkyApi;

/// <summary>A successful API answer: its JSON body, if any, and its ETag for the next edit.</summary>
internal sealed record ApiResult(JsonNode? Body, string? ETag)
{
    public JsonNode RequiredBody => Body ?? throw new InvalidOperationException("The Trekky API answered without a body.");
}
