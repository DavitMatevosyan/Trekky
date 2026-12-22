namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>A doc edit or move submitted as a pull request, with its state as last read from GitHub (TREK-76, TREK-131).</summary>
/// <param name="Path">The doc's path; for a move, the path it moves to.</param>
/// <param name="PreviousPath">For a move, the path it moves from; <c>null</c> for an edit.</param>
/// <param name="Status">
/// <c>open</c>, <c>checksRunning</c>, <c>checksFailed</c>, <c>changesRequested</c>, <c>approved</c>, <c>merged</c> or
/// <c>closed</c>.
/// </param>
/// <param name="ChecksReadable">
/// Whether the Trekky app could read the pull request's checks; without the Checks permission it can't, and an open
/// pull request shows as <c>open</c> while checks run.
/// </param>
public sealed record DocPullRequest(
    Guid Id,
    string Path,
    string? PreviousPath,
    int Number,
    string HtmlUrl,
    string Branch,
    string Summary,
    DateTimeOffset SubmittedAt,
    string Status,
    bool ChecksReadable,
    DateTimeOffset StatusCheckedAt);
