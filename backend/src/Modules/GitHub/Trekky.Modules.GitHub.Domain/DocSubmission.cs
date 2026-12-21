namespace Trekky.Modules.GitHub.Domain;

/// <summary>
/// A doc edit or move submitted as a pull request (TREK-76, TREK-131, ADR-0035): where it went on GitHub and its last
/// known state, which is read again from GitHub when the doc is opened and the state is older than <see cref="StatusFreshFor"/>.
/// </summary>
internal sealed class DocSubmission
{
    public const int SummaryMaxLength = 2000;

    public static readonly TimeSpan StatusFreshFor = TimeSpan.FromMinutes(1);

    public Guid Id { get; init; }

    public Guid OrgId { get; init; }

    public Guid LinkId { get; init; }

    public Guid ProjectId { get; init; }

    /// <summary>The repository the pull request is in; when the project is linked to another one, its submissions are dropped.</summary>
    public long RepositoryId { get; init; }

    /// <summary>Who submitted it.</summary>
    public Guid UserId { get; init; }

    /// <summary>The doc's path inside the docs folder; for a move, the path it moves to.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>
    /// For a move (TREK-131), the path the doc moves from; <c>null</c> for an edit. When the move's pull request is seen
    /// merged, links to this path follow the doc to <see cref="Path"/> (ADR-0043).
    /// </summary>
    public string? PreviousPath { get; init; }

    /// <summary>The branch the edit was committed to: <c>docs/&lt;slug&gt;-&lt;short id&gt;</c>.</summary>
    public string Branch { get; init; } = string.Empty;

    public int PullRequestNumber { get; init; }

    public string PullRequestUrl { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;

    public DateTimeOffset SubmittedAt { get; init; }

    public PullRequestStatus Status { get; set; } = PullRequestStatus.Open;

    /// <summary>Whether the app could read the pull request's checks (it needs the Checks permission, ADR-0035).</summary>
    public bool ChecksReadable { get; set; }

    public DateTimeOffset StatusCheckedAt { get; set; }
}
