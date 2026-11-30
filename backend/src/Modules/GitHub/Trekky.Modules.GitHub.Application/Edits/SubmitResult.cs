using Trekky.Modules.GitHub.Application.Contracts;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>
/// A submit's outcome: the pull request when opened, and whether the draft was kept because it was saved again during
/// the submit; on a <see cref="DocEditOutcome.Conflict"/>, the doc's current version on GitHub (<c>null</c> SHA and text
/// when it was deleted) to merge the draft with.
/// </summary>
internal sealed record SubmitResult(
    DocEditOutcome Outcome,
    DocPullRequest? PullRequest = null,
    string? CurrentBlobSha = null,
    string? CurrentContent = null,
    bool DraftKept = false);
