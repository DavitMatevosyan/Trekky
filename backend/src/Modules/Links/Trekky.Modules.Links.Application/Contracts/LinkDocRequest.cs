namespace Trekky.Modules.Links.Application.Contracts;

/// <summary>Body of <c>POST /api/v1/work-items/{workItemId}/doc-links</c> (TREK-78).</summary>
/// <param name="Path">A Markdown file inside the item's project docs folder, e.g. <c>guide/setup.md</c>.</param>
public sealed record LinkDocRequest(string? Path);
