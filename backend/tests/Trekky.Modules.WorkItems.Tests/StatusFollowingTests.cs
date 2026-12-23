using Trekky.Modules.WorkItems.Domain;

namespace Trekky.Modules.WorkItems.Tests;

/// <summary>TREK-79: where an item's status goes when it follows its pull request.</summary>
public sealed class StatusFollowingTests
{
    [Fact]
    public void A_forward_move_passes_through_every_status_on_the_way()
    {
        Assert.Equal(
            [WorkItemStatuses.InProgress, WorkItemStatuses.InReview, WorkItemStatuses.Done],
            StatusFollowing.Forward(WorkItemStatuses.ToDo, WorkItemStatuses.Done));
        Assert.Equal([WorkItemStatuses.InReview], StatusFollowing.Forward(WorkItemStatuses.InProgress, WorkItemStatuses.InReview));
    }

    [Theory]
    [InlineData(WorkItemStatuses.InProgress, WorkItemStatuses.InProgress)]
    [InlineData(WorkItemStatuses.InReview, WorkItemStatuses.InProgress)]
    [InlineData(WorkItemStatuses.Done, WorkItemStatuses.InReview)]
    [InlineData(WorkItemStatuses.Done, WorkItemStatuses.Done)]
    public void An_item_at_or_past_the_target_is_left_alone(string current, string target)
        => Assert.Empty(StatusFollowing.Forward(current, target));

    [Fact]
    public void Every_forward_step_is_a_move_the_workflow_allows()
    {
        foreach (var current in WorkItemStatuses.All)
        {
            foreach (var target in WorkItemStatuses.All)
            {
                var status = current;
                foreach (var step in StatusFollowing.Forward(current, target))
                {
                    Assert.True(StatusWorkflow.Allows(status, step), $"{status} to {step}");
                    status = step;
                }
            }
        }
    }

    [Fact]
    public void A_closed_pull_request_takes_only_an_item_in_review_back_to_in_progress()
    {
        Assert.Equal([WorkItemStatuses.InProgress], StatusFollowing.Closed(WorkItemStatuses.InReview));
        Assert.Empty(StatusFollowing.Closed(WorkItemStatuses.ToDo));
        Assert.Empty(StatusFollowing.Closed(WorkItemStatuses.InProgress));
        Assert.Empty(StatusFollowing.Closed(WorkItemStatuses.Done));
    }

    [Fact]
    public void An_unknown_status_moves_nowhere()
        => Assert.Empty(StatusFollowing.Forward("archived", WorkItemStatuses.Done));
}
