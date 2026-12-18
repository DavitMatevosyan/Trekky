namespace Trekky.Modules.WorkItems.Application.Contracts;

/// <summary>A work item as other modules show it: its key, type, status and title (values as in <see cref="WorkItemSummary"/>).</summary>
public sealed record WorkItemRef(Guid Id, Guid ProjectId, string Key, string Type, string Status, string Title);
