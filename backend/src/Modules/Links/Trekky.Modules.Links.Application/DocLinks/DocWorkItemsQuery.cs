namespace Trekky.Modules.Links.Application.DocLinks;

/// <summary>The query of <c>GET /api/v1/projects/{projectId}/doc-links?path=…&amp;limit=…&amp;cursor=…</c>.</summary>
internal sealed record DocWorkItemsQuery(string? Path, int? Limit = null, string? Cursor = null);
