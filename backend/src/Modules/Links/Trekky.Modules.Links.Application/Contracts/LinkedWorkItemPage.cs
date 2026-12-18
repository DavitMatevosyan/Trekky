namespace Trekky.Modules.Links.Application.Contracts;

/// <summary>
/// A page of the work items linked to one doc (TREK-78), oldest link first; <see cref="NextCursor"/> is <c>null</c> on
/// the last page. A page may hold fewer items than asked for when linked items no longer exist.
/// </summary>
public sealed record LinkedWorkItemPage(IReadOnlyList<LinkedWorkItem> Items, string? NextCursor);
