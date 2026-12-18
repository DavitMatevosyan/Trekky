using Trekky.Modules.Links.Application.Contracts;

namespace Trekky.Modules.Links.Application.DocLinks;

/// <summary>Links between work items and docs (TREK-78, ADR-0043). A doc can be linked only to items of its own project.</summary>
internal interface IDocLinkService
{
    /// <summary>The item's linked docs and whether each still exists; <c>null</c> when the item is not found.</summary>
    Task<DocLinkList?> ListForWorkItemAsync(Guid workItemId, CancellationToken cancellationToken);

    /// <summary>Links the doc at <paramref name="path"/> (a valid doc path) to the item, with its activity event.</summary>
    Task<DocLinkResult> LinkAsync(Guid workItemId, string path, Guid actorId, CancellationToken cancellationToken);

    /// <summary>Removes one of the item's doc links, with its activity event; <c>null</c> when there is no such link.</summary>
    Task<RemovedDocLink?> UnlinkAsync(Guid workItemId, Guid linkId, Guid actorId, CancellationToken cancellationToken);

    /// <summary>The work items of <paramref name="projectId"/> linked to the doc at <paramref name="path"/>, oldest link first.</summary>
    Task<LinkedWorkItemPage> ListForDocAsync(
        Guid projectId, string path, int limit, LinkCursor? after, CancellationToken cancellationToken);
}
