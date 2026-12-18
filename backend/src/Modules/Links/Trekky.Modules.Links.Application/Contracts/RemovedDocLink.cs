namespace Trekky.Modules.Links.Application.Contracts;

/// <summary>
/// Answer to <c>DELETE /api/v1/work-items/{workItemId}/doc-links/{linkId}</c>: when the link was removed (server time,
/// the time of its <c>WorkItemDocUnlinked</c> event).
/// </summary>
public sealed record RemovedDocLink(Guid Id, string Path, DateTimeOffset RemovedAt);
