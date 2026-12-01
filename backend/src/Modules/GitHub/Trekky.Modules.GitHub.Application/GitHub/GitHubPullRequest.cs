namespace Trekky.Modules.GitHub.Application.GitHub;

/// <summary>A pull request Trekky opened.</summary>
internal sealed record GitHubPullRequest(int Number, string HtmlUrl);
