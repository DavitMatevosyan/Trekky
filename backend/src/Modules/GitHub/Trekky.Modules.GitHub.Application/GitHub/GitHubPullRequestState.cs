namespace Trekky.Modules.GitHub.Application.GitHub;

/// <summary>A pull request as GitHub describes it now: open or closed, merged, and its head commit.</summary>
internal sealed record GitHubPullRequestState(bool Open, bool Merged, string HeadSha);
