namespace Trekky.Modules.WorkItems.Application.Contracts;

/// <summary>
/// Lets another module move a work item's status to follow its code on GitHub (TREK-79, ADR-0046), through the normal
/// workflow: one step at a time, each with its own <c>WorkItemStatusChanged</c> event whose actor is GitHub. It never
/// moves an item out of Done, and leaves an item that is already at or past the stage alone, so running it twice changes
/// nothing more.
/// </summary>
public interface IWorkItemStatusSync
{
    /// <summary>
    /// Moves the item of the current organization towards <paramref name="stage"/>; <c>null</c> when there is no such item.
    /// </summary>
    Task<StatusSyncResult?> FollowAsync(
        Guid workItemId, DevelopmentStage stage, StatusSyncSource source, CancellationToken cancellationToken);
}
