namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>The pull requests submitted for a doc, newest first.</summary>
public sealed record DocPullRequestList(IReadOnlyList<DocPullRequest> Items);
