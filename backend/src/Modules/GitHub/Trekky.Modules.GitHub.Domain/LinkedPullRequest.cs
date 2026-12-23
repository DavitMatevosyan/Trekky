namespace Trekky.Modules.GitHub.Domain;

/// <summary>
/// A pull request whose branch or title names a work item (TREK-79), as the last webhook described it: a copy of
/// GitHub's state for the item page, like the docs cache, so changing it writes no activity event.
/// </summary>
internal sealed class LinkedPullRequest
{
    public const int TitleMaxLength = 300;

    public const int UrlMaxLength = 500;

    public Guid Id { get; init; }

    public Guid OrgId { get; init; }

    /// <summary>The project's link to the repository; unlinking or disconnecting drops its pull requests.</summary>
    public Guid LinkId { get; set; }

    public Guid ProjectId { get; set; }

    /// <summary>The work item, from the work items module (no foreign key across modules).</summary>
    public Guid WorkItemId { get; set; }

    public long RepositoryId { get; init; }

    public string Repository { get; set; } = string.Empty;

    public int Number { get; init; }

    public string Title { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    /// <summary>One of <see cref="LinkedPullRequestStates"/>.</summary>
    public string State { get; set; } = LinkedPullRequestStates.Open;

    public string HeadBranch { get; set; } = string.Empty;

    public string BaseBranch { get; set; } = string.Empty;

    /// <summary>GitHub's <c>updated_at</c> of the pull request; an older event never overwrites a newer one.</summary>
    public DateTimeOffset GitHubUpdatedAt { get; set; }
}
