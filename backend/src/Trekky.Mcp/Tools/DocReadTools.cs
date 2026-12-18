using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp.Tools;

/// <summary>Finding and reading a project's docs from its GitHub repository, with the work items linked to them (TREK-78).</summary>
[McpServerToolType]
internal sealed class DocReadTools(TrekkyApiClient api)
{
    // ADR-0042: lists come in pages and long text in slices, so one call stays small.
    private const int DefaultListLimit = 50;
    private const int MaxListLimit = 100;
    private const int DefaultMaxChars = 20_000;
    private const int MaxMaxChars = 100_000;
    private const int MaxLinkedItems = 20;

    [McpServerTool(Name = "find_docs", Title = "Find docs", ReadOnly = true, OpenWorld = false)]
    [Description("Finds a project's docs (Markdown files in its linked GitHub repository's docs folder). With a query: a full-text search, best match first, each with a snippet (at most 20). Without one: the docs folder's files by path, with titles, 50 a page. Read one with read_doc.")]
    public async Task<string> FindDocsAsync(
        [Description("The project's key, e.g. TREK.")] string projectKey,
        [Description("Words to search for; every word must match, by prefix. Leave out to list the docs.")] string? query = null,
        [Description("Listing only: just the docs under this folder, e.g. adr/.")] string? folder = null,
        [Description("Listing only: at most this many docs, 1 to 100 (default 50).")] int? limit = null,
        [Description("Listing only: nextCursor from the previous page, to read the next one.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var projectId = await api.ProjectIdAsync(projectKey, cancellationToken);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var search = await api.GetAsync($"api/v1/projects/{projectId}/docs/search{new Query().Add("q", query)}", cancellationToken);
            return search.RequiredBody.ToJsonString();
        }

        var size = Math.Clamp(limit ?? DefaultListLimit, 1, MaxListLimit);
        var start = Start(cursor);
        var tree = (await api.GetAsync($"api/v1/projects/{projectId}/docs", cancellationToken)).RequiredBody;
        var prefix = folder?.Trim().TrimStart('/') ?? string.Empty;
        var files = (tree["files"]?.AsArray() ?? [])
            .OfType<JsonNode>()
            .Where(f => f["path"]?.GetValue<string>().StartsWith(prefix, StringComparison.Ordinal) == true)
            .ToList();
        var page = files.Skip(start).Take(size)
            .Select(f => (JsonNode)new JsonObject { ["path"] = f["path"]!.GetValue<string>(), ["title"] = f["title"]?.GetValue<string>() })
            .ToArray();

        return new JsonObject
        {
            ["repository"] = tree["repository"]?.DeepClone(),
            ["branch"] = tree["branch"]?.DeepClone(),
            ["docsPath"] = tree["docsPath"]?.DeepClone(),
            ["stale"] = tree["stale"]?.DeepClone(),
            // The folder is gone, or holds more docs than Trekky keeps: then a doc left out of the list may still exist.
            ["folderMissing"] = tree["folderMissing"]?.DeepClone(),
            ["truncated"] = tree["truncated"]?.DeepClone(),
            ["totalCount"] = files.Count,
            ["items"] = new JsonArray(page),
            ["nextCursor"] = start + size < files.Count ? (start + size).ToString(CultureInfo.InvariantCulture) : null,
        }.ToJsonString();
    }

    [McpServerTool(Name = "read_doc", Title = "Read a doc", ReadOnly = true, OpenWorld = false)]
    [Description("Reads one doc of a project's docs folder: its Markdown text (20,000 characters a slice by default), title, last commit and link on GitHub, and the first 20 work items linked to it (key, type, status, title; moreLinkedWorkItems says when there are more).")]
    public async Task<string> ReadDocAsync(
        [Description("The project's key, e.g. TREK.")] string projectKey,
        [Description("The doc's path inside the docs folder, e.g. guide/setup.md (find_docs lists them).")] string path,
        [Description("Where the slice of text starts, in characters (default 0): nextOffset from the previous call.")] int? offset = null,
        [Description("At most this many characters of text, 1 to 100000 (default 20000).")] int? maxChars = null,
        [Description("Include the work items linked to the doc (default true).")] bool includeLinkedItems = true,
        CancellationToken cancellationToken = default)
    {
        var projectId = await api.ProjectIdAsync(projectKey, cancellationToken);
        var docPath = TrekkyLookups.Required(path, "path").Trim();
        var at = new Query().Add("path", docPath);
        var doc = (await api.GetAsync($"api/v1/projects/{projectId}/docs/file{at}", cancellationToken)).RequiredBody.DeepClone().AsObject();

        var text = doc["content"]?.GetValue<string>();
        if (text is not null)
        {
            var start = Math.Clamp(offset ?? 0, 0, text.Length);
            // Never split a surrogate pair (JSON cannot carry half of one): start on its high half, and end after its low half.
            if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]))
            {
                start--;
            }

            var length = Math.Min(Math.Clamp(maxChars ?? DefaultMaxChars, 1, MaxMaxChars), text.Length - start);
            if (start + length < text.Length && char.IsHighSurrogate(text[start + length - 1]))
            {
                length += length > 1 ? -1 : 1;
            }

            doc["content"] = text.Substring(start, length);
            doc["offset"] = start;
            doc["totalChars"] = text.Length;
            doc["nextOffset"] = start + length < text.Length ? start + length : null;
        }

        var result = new JsonObject { ["doc"] = doc };
        if (includeLinkedItems)
        {
            var linked = (await api.GetAsync(
                $"api/v1/projects/{projectId}/doc-links{new Query().Add("path", docPath).Add("limit", MaxLinkedItems)}", cancellationToken)).RequiredBody;
            result["linkedWorkItems"] = linked["items"]?.DeepClone();
            // A widely linked doc (a README) can have many; say so instead of paging them here (ADR-0042).
            result["moreLinkedWorkItems"] = linked["nextCursor"] is not null;
        }

        return result.ToJsonString();
    }

    /// <summary>A page cursor is the index of the page's first doc; anything else is a tool error.</summary>
    private static int Start(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return 0;
        }

        return int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var start)
            ? start
            : throw new McpException($"\"{cursor}\" is not a cursor from find_docs. Leave it out to start from the first page.");
    }
}
