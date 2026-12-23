using System.Text;
using System.Text.Json.Nodes;
using Trekky.Modules.GitHub.Application.Webhooks;
using Trekky.Modules.GitHub.Domain;
using Trekky.Modules.GitHub.Infrastructure;
using Trekky.Modules.WorkItems.Application.Contracts;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Tests;

/// <summary>TREK-79: what Trekky reads from GitHub's webhook bodies, and what each one means for the item.</summary>
public sealed class WebhookPayloadTests
{
    [Fact]
    public void A_pull_request_event_reads_its_fields()
    {
        var (outcome, read) = Read("pull_request", PullRequestBody("opened", draft: true));

        Assert.Equal(WebhookParseOutcome.Event, outcome);
        Assert.Equal("pull_request", read!.Event);
        Assert.Equal("opened", read.Action);
        Assert.Equal(7, read.InstallationId);
        Assert.Equal(11, read.RepositoryId);
        Assert.Equal("acme/app", read.Repository);
        Assert.Equal("TREK-79-webhooks", read.Branch);
        Assert.Equal(
            new WebhookPullRequest(52, "TREK-79: Webhooks", "https://github.com/acme/app/pull/52", true, true, false, "dev",
                new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero), FromFork: false),
            read.PullRequest);
    }

    [Fact]
    public void A_pull_request_from_a_fork_or_a_deleted_fork_says_so()
    {
        Assert.False(Read("pull_request", PullRequestBody("opened")).Event!.PullRequest!.FromFork);
        Assert.True(Read("pull_request", PullRequestBody("opened", headRepository: new JsonObject { ["id"] = 99 })).Event!.PullRequest!.FromFork);
        Assert.True(Read("pull_request", PullRequestBody("opened", noHeadRepository: true)).Event!.PullRequest!.FromFork);
    }

    [Fact]
    public void A_push_that_created_a_branch_is_read_and_other_pushes_are_not()
    {
        var (outcome, read) = Read("push", PushBody("refs/heads/TREK-79-webhooks", created: true));
        Assert.Equal(WebhookParseOutcome.Event, outcome);
        Assert.Equal(new WebhookEvent("push", "created", 7, 11, "acme/app", "TREK-79-webhooks", null), read);

        Assert.Equal(WebhookParseOutcome.NotRelevant, Read("push", PushBody("refs/heads/TREK-79-webhooks", created: false)).Outcome);
        Assert.Equal(WebhookParseOutcome.NotRelevant, Read("push", PushBody("refs/tags/v1", created: true)).Outcome);
        Assert.Equal(WebhookParseOutcome.NotRelevant, Read("push", PushBody("refs/heads/x", created: true, deleted: true)).Outcome);
    }

    [Theory]
    [InlineData("synchronize")]
    [InlineData("labeled")]
    [InlineData("review_requested")]
    public void Pull_request_actions_that_change_nothing_Trekky_shows_are_not_relevant(string action)
        => Assert.Equal(WebhookParseOutcome.NotRelevant, Read("pull_request", PullRequestBody(action)).Outcome);

    [Fact]
    public void Ping_and_other_events_are_told_apart()
    {
        Assert.Equal(WebhookParseOutcome.Ping, Read("ping", "{}").Outcome);
        Assert.Equal(WebhookParseOutcome.NotRelevant, Read("issues", "{}").Outcome);
        Assert.Equal(WebhookParseOutcome.NotRelevant, Read("", "{}").Outcome);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"action":"opened"}""")]
    [InlineData("""{"action":"opened","installation":{"id":7},"repository":{"id":11,"full_name":"acme/app"}}""")]
    [InlineData("""{"action":"opened","installation":{"id":"7"},"repository":{"id":11,"full_name":"acme/app"},"pull_request":{}}""")]
    [InlineData("""{"action":"opened","installation":{"id":7},"repository":{"id":11,"full_name":"acme/app"},"pull_request":{"number":"52"}}""")]
    public void A_body_of_another_shape_is_malformed(string body)
        => Assert.Equal(WebhookParseOutcome.Malformed, Read("pull_request", body).Outcome);

    [Fact]
    public void The_event_reads_back_from_its_outbox_payload_without_the_installation()
    {
        var (_, read) = Read("pull_request", PullRequestBody("closed", merged: true, open: false));
        var rowId = Guid.CreateVersion7();
        var envelope = new ActivityEnvelope(
            Guid.CreateVersion7(), GitHubEventTypes.GitHubWebhookReceived, 1, DateTimeOffset.UtcNow, Guid.CreateVersion7(),
            EventActor.GitHub, new EventEntity(WebhookDelivery.EntityType, rowId, null), null, read!.ToPayload());

        var back = WebhookEvent.TryRead(envelope);

        Assert.Equal((rowId, read with { InstallationId = 0 }), back);
        Assert.Null(WebhookEvent.TryRead(envelope with { EventType = "DocMoved" }));
        Assert.Null(WebhookEvent.TryRead(envelope with { Payload = new JsonObject { ["event"] = 1 } }));
    }

    [Theory]
    [InlineData("opened", false, false, DevelopmentStage.InReview)]
    [InlineData("opened", true, false, DevelopmentStage.Started)]
    [InlineData("reopened", false, false, DevelopmentStage.InReview)]
    [InlineData("ready_for_review", false, false, DevelopmentStage.InReview)]
    [InlineData("closed", false, false, DevelopmentStage.Closed)]
    [InlineData("closed", false, true, DevelopmentStage.Merged)]
    public void Each_pull_request_action_means_a_stage(string action, bool draft, bool merged, DevelopmentStage stage)
    {
        var (_, read) = Read("pull_request", PullRequestBody(action, draft, merged, open: action != "closed"));
        Assert.Equal(stage, PullRequestStatusSink.Stage(read!, "dev"));
    }

    [Fact]
    public void A_merge_into_another_branch_than_the_done_branch_an_edit_or_a_draft_conversion_moves_nothing()
    {
        var (_, merged) = Read("pull_request", PullRequestBody("closed", merged: true, open: false));
        Assert.Null(PullRequestStatusSink.Stage(merged!, "staging"));
        Assert.Null(PullRequestStatusSink.Stage(Read("pull_request", PullRequestBody("edited")).Event!, "dev"));
        Assert.Null(PullRequestStatusSink.Stage(Read("pull_request", PullRequestBody("converted_to_draft", draft: true)).Event!, "dev"));
    }

    [Fact]
    public void A_new_branch_means_work_started()
        => Assert.Equal(
            DevelopmentStage.Started,
            PullRequestStatusSink.Stage(Read("push", PushBody("refs/heads/TREK-1-x", created: true)).Event!, "dev"));

    [Theory]
    [InlineData(true, false, false, LinkedPullRequestStates.Open)]
    [InlineData(true, true, false, LinkedPullRequestStates.Draft)]
    [InlineData(false, false, true, LinkedPullRequestStates.Merged)]
    [InlineData(false, true, false, LinkedPullRequestStates.Closed)]
    public void A_pull_request_shows_one_state(bool open, bool draft, bool merged, string state)
        => Assert.Equal(state, LinkedPullRequestStates.Of(open, draft, merged));

    internal static string PullRequestBody(
        string action, bool draft = false, bool merged = false, bool open = true, JsonNode? headRepository = null, bool noHeadRepository = false)
        => new JsonObject
        {
            ["action"] = action,
            ["installation"] = new JsonObject { ["id"] = 7 },
            ["repository"] = new JsonObject { ["id"] = 11, ["full_name"] = "acme/app" },
            ["pull_request"] = new JsonObject
            {
                ["number"] = 52,
                ["title"] = "TREK-79: Webhooks",
                ["html_url"] = "https://github.com/acme/app/pull/52",
                ["state"] = open ? "open" : "closed",
                ["draft"] = draft,
                ["merged"] = merged,
                ["updated_at"] = "2026-12-22T10:00:00Z",
                ["head"] = new JsonObject
                {
                    ["ref"] = "TREK-79-webhooks",
                    ["repo"] = noHeadRepository ? null : headRepository ?? new JsonObject { ["id"] = 11 },
                },
                ["base"] = new JsonObject { ["ref"] = "dev" },
            },
        }.ToJsonString();

    private static string PushBody(string reference, bool created, bool deleted = false)
        => new JsonObject
        {
            ["ref"] = reference,
            ["created"] = created,
            ["deleted"] = deleted,
            ["installation"] = new JsonObject { ["id"] = 7 },
            ["repository"] = new JsonObject { ["id"] = 11, ["full_name"] = "acme/app" },
        }.ToJsonString();

    private static (WebhookParseOutcome Outcome, WebhookEvent? Event) Read(string eventName, string body)
        => WebhookPayload.Read(eventName, Encoding.UTF8.GetBytes(body));
}
