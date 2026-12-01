using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Tests;

public sealed class PullRequestStatusesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Merged_and_closed_come_first()
    {
        ReviewVerdict[] changes = [new("ada", ReviewState.ChangesRequested, T0)];
        Assert.Equal(PullRequestStatus.Merged, PullRequestStatuses.Of(open: false, merged: true, changes, [CheckRunState.Failed]));
        Assert.Equal(PullRequestStatus.Closed, PullRequestStatuses.Of(open: false, merged: false, changes, null));
    }

    [Fact]
    public void Requested_changes_outweigh_checks_and_a_failed_check_outweighs_a_running_one()
    {
        Assert.Equal(
            PullRequestStatus.ChangesRequested,
            PullRequestStatuses.Of(true, false, [new("ada", ReviewState.ChangesRequested, T0)], [CheckRunState.Failed]));
        Assert.Equal(
            PullRequestStatus.ChecksFailed,
            PullRequestStatuses.Of(true, false, [new("ada", ReviewState.Approved, T0)], [CheckRunState.Running, CheckRunState.Failed]));
        Assert.Equal(
            PullRequestStatus.ChecksRunning,
            PullRequestStatuses.Of(true, false, [], [CheckRunState.Passed, CheckRunState.Running]));
    }

    [Fact]
    public void Each_reviewer_counts_with_their_latest_verdict_and_comments_change_nothing()
    {
        ReviewVerdict[] reviews =
        [
            new("ada", ReviewState.ChangesRequested, T0),
            new("ada", ReviewState.Approved, T0.AddMinutes(5)),
            new("ADA", ReviewState.Other, T0.AddMinutes(10)),
            new("grace", ReviewState.Other, T0),
        ];

        Assert.Equal(PullRequestStatus.Approved, PullRequestStatuses.Of(true, false, reviews, [CheckRunState.Passed]));
        Assert.Equal(
            PullRequestStatus.ChangesRequested,
            PullRequestStatuses.Of(true, false, [.. reviews, new("grace", ReviewState.ChangesRequested, T0.AddMinutes(1))], []));
    }

    [Fact]
    public void A_dismissed_review_clears_its_reviewers_verdict_without_bringing_back_an_older_one()
    {
        ReviewVerdict[] reviews =
        [
            new("ada", ReviewState.Approved, T0),
            new("ada", ReviewState.ChangesRequested, T0.AddMinutes(1)),
            new("ada", ReviewState.Dismissed, T0.AddMinutes(2)),
        ];

        Assert.Equal(PullRequestStatus.Open, PullRequestStatuses.Of(true, false, reviews, []));
        Assert.Equal(ReviewState.Dismissed, PullRequestStatuses.Review("DISMISSED"));
    }

    [Fact]
    public void Without_readable_checks_an_open_pull_request_is_open()
        => Assert.Equal(PullRequestStatus.Open, PullRequestStatuses.Of(true, false, [], null));

    [Theory]
    [InlineData("queued", null, "Running")]
    [InlineData("in_progress", null, "Running")]
    [InlineData("completed", "success", "Passed")]
    [InlineData("completed", "neutral", "Passed")]
    [InlineData("completed", "skipped", "Passed")]
    [InlineData("completed", "failure", "Failed")]
    [InlineData("completed", "timed_out", "Failed")]
    [InlineData("completed", "cancelled", "Failed")]
    [InlineData("completed", "action_required", "Failed")]
    public void A_check_run_is_running_until_completed_and_then_passed_or_failed(string status, string? conclusion, string state)
        => Assert.Equal(Enum.Parse<CheckRunState>(state), PullRequestStatuses.CheckRun(status, conclusion));
}
