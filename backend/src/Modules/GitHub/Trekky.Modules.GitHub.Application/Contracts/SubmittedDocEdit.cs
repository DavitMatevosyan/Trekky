namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>The answer to a submit (TREK-76): the pull request opened for it.</summary>
/// <param name="DraftKept">
/// The draft was saved again while it was being submitted, so it was kept with those later changes; otherwise it is gone.
/// </param>
public sealed record SubmittedDocEdit(DocPullRequest PullRequest, bool DraftKept);
