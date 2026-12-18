namespace Trekky.Modules.Links.Application.Contracts;

/// <summary>A work item linked to a doc (TREK-78), as it is now.</summary>
/// <param name="LinkId">The link's id.</param>
/// <param name="Id">The work item's id.</param>
public sealed record LinkedWorkItem(Guid LinkId, Guid Id, string Key, string Type, string Status, string Title);
