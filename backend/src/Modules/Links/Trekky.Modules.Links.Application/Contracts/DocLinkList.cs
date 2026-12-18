namespace Trekky.Modules.Links.Application.Contracts;

/// <summary>A work item's linked docs, by path (TREK-78).</summary>
/// <param name="Docs">
/// Whether the project's docs could be checked: <c>ok</c>, <c>not_linked</c> (no docs repository) or
/// <c>unavailable</c> (GitHub unreachable and nothing cached).
/// </param>
public sealed record DocLinkList(string Docs, IReadOnlyList<DocLink> Items);
