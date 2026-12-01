namespace Trekky.Modules.GitHub.Domain;

/// <summary>
/// A user's unsubmitted edit of one doc (TREK-76, ADR-0035): the whole new text and the blob SHA of the version it
/// started from, kept until it is submitted as a pull request or discarded. One per user and doc; only its author sees it.
/// </summary>
internal sealed class DocDraft
{
    /// <summary>Drafts may hold up to the size the viewer caches (<see cref="DocFile.MaxBytes"/>), in characters.</summary>
    public const int MaxContentLength = DocFile.MaxBytes;

    public Guid Id { get; init; }

    public Guid OrgId { get; init; }

    /// <summary>The <see cref="ProjectRepository"/> link the draft was started under; unlinking deletes it.</summary>
    public Guid LinkId { get; init; }

    public Guid ProjectId { get; init; }

    public Guid UserId { get; init; }

    /// <summary>
    /// The repository and docs folder the draft was started in. When the project is linked to another repository or
    /// folder, drafts of the old one are dropped; until then, queries only see drafts of the current one.
    /// </summary>
    public long RepositoryId { get; init; }

    public string DocsPath { get; init; } = string.Empty;

    /// <summary>The doc's path inside the docs folder (<see cref="DocPath"/>).</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>
    /// The blob SHA of the version the draft started from, or <c>null</c> for a new doc. Submitting checks it against
    /// GitHub, like an If-Match: a different SHA there means someone changed the doc meanwhile.
    /// </summary>
    public string? BaseBlobSha { get; set; }

    public string Content { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// When a submit claimed the draft; another submit is refused until this one ends or <see cref="SubmitClaimLasts"/>
    /// passes (a submit cut off midway).
    /// </summary>
    public DateTimeOffset? SubmittingAt { get; set; }

    public static readonly TimeSpan SubmitClaimLasts = TimeSpan.FromMinutes(2);

    /// <summary>Postgres <c>xmin</c>; the ETag for saves.</summary>
    public uint Version { get; init; }
}
