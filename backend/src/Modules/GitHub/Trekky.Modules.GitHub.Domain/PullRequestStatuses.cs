namespace Trekky.Modules.GitHub.Domain;

/// <summary>Reads one <see cref="PullRequestStatus"/> from what GitHub says about a pull request (TREK-76, ADR-0035).</summary>
internal static class PullRequestStatuses
{
    /// <summary>
    /// Merged or closed first; for an open pull request, a review asking for changes outweighs checks, a failed check
    /// outweighs a running one, and an approval shows only when nothing else does. Each reviewer counts with their
    /// latest review that approved, asked for changes or was dismissed (comments don't change their verdict, as on GitHub).
    /// </summary>
    /// <param name="checks">The head commit's check runs, or <c>null</c> when they could not be read.</param>
    public static PullRequestStatus Of(
        bool open, bool merged, IEnumerable<ReviewVerdict> reviews, IReadOnlyCollection<CheckRunState>? checks)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        if (merged)
        {
            return PullRequestStatus.Merged;
        }

        if (!open)
        {
            return PullRequestStatus.Closed;
        }

        // A dismissed review clears its reviewer's verdict until they review again.
        var verdicts = reviews
            .Where(r => r.State is ReviewState.Approved or ReviewState.ChangesRequested or ReviewState.Dismissed)
            .GroupBy(r => r.Reviewer, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(r => r.SubmittedAt)!.State)
            .ToList();
        if (verdicts.Contains(ReviewState.ChangesRequested))
        {
            return PullRequestStatus.ChangesRequested;
        }

        if (checks is not null)
        {
            if (checks.Contains(CheckRunState.Failed))
            {
                return PullRequestStatus.ChecksFailed;
            }

            if (checks.Contains(CheckRunState.Running))
            {
                return PullRequestStatus.ChecksRunning;
            }
        }

        return verdicts.Contains(ReviewState.Approved) ? PullRequestStatus.Approved : PullRequestStatus.Open;
    }

    /// <summary>A check run's state from GitHub's <c>status</c> and <c>conclusion</c>.</summary>
    public static CheckRunState CheckRun(string? status, string? conclusion)
        => status != "completed"
            ? CheckRunState.Running
            : conclusion is "failure" or "timed_out" or "cancelled" or "action_required" or "startup_failure"
                ? CheckRunState.Failed
                : CheckRunState.Passed;

    /// <summary>A review's state from GitHub's <c>state</c> (<c>APPROVED</c>, <c>CHANGES_REQUESTED</c>, <c>COMMENTED</c>…).</summary>
    public static ReviewState Review(string? state) => state switch
    {
        "APPROVED" => ReviewState.Approved,
        "CHANGES_REQUESTED" => ReviewState.ChangesRequested,
        "DISMISSED" => ReviewState.Dismissed,
        _ => ReviewState.Other,
    };
}
