namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>A pull request whose branch or title names a work item (TREK-79), as GitHub last described it.</summary>
/// <param name="Repository"><c>owner/name</c>.</param>
/// <param name="Number">Its number in the repository.</param>
/// <param name="Title">Its title.</param>
/// <param name="Url">Its page on GitHub.</param>
/// <param name="State"><c>open</c>, <c>draft</c>, <c>merged</c> or <c>closed</c> (without merging).</param>
/// <param name="HeadBranch">Its branch.</param>
/// <param name="BaseBranch">The branch it merges into.</param>
/// <param name="UpdatedAt">When GitHub last changed it.</param>
public sealed record WorkItemPullRequest(
    string Repository,
    int Number,
    string Title,
    string Url,
    string State,
    string HeadBranch,
    string BaseBranch,
    DateTimeOffset UpdatedAt);
