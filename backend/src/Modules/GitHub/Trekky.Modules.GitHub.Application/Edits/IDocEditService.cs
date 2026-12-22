using Trekky.Modules.GitHub.Application.Contracts;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>
/// Drafts of docs and their submission as pull requests (TREK-76, ADR-0035). Drafts belong to the signed-in user; a
/// submit commits the draft to a new branch as the Trekky app and opens a pull request against the configured branch.
/// </summary>
internal interface IDocEditService
{
    Task<DocDraftList> ListDraftsAsync(Guid projectId, Guid userId, CancellationToken cancellationToken);

    Task<VersionedDocDraft?> GetDraftAsync(Guid projectId, Guid draftId, Guid userId, CancellationToken cancellationToken);

    Task<DraftResult> CreateDraftAsync(Guid projectId, CreateDocDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task<DraftResult> SaveDraftAsync(
        Guid projectId, Guid draftId, SaveDocDraftRequest request, string? ifMatch, Guid userId, CancellationToken cancellationToken);

    Task<DocEditOutcome> DiscardDraftAsync(Guid projectId, Guid draftId, Guid userId, CancellationToken cancellationToken);

    Task<SubmitResult> SubmitAsync(
        Guid projectId, Guid draftId, SubmitDocDraftRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a doc to another path in the docs folder through a pull request with that one change (TREK-131). The
    /// result's pull request, or on <see cref="DocEditOutcome.Conflict"/> the doc's current blob SHA (<c>null</c> when gone).
    /// </summary>
    Task<SubmitResult> MoveAsync(Guid projectId, MoveDocRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>The pull requests submitted for <paramref name="path"/> (edits of it, and moves from or to it), their state read again from GitHub when stale.</summary>
    Task<(DocEditOutcome Outcome, DocPullRequestList? List)> ListPullRequestsAsync(
        Guid projectId, string path, CancellationToken cancellationToken);
}
