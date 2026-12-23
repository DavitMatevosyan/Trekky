using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-79: GitHub's signed webhooks move the work item a pull request or branch names, step by step through the
/// workflow, as GitHub (ADR-0045); the item page lists its pull requests and Admins see every delivery.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class GitHubWebhookEndpointsTests(TrekkyApiFactory factory)
{
    private const string WebhooksPath = "/api/v1/github/webhooks";

    private FakeGitHub GitHub => factory.GitHub;

    [Fact]
    public async Task An_unsigned_or_wrongly_signed_webhook_is_refused_and_stores_nothing()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var body = PullRequestBody(linked, "opened", "HOOK-1-x");

        var unsigned = await PostAsync("pull_request", Guid.NewGuid(), body, signature: null);
        var wrong = await PostAsync("pull_request", Guid.NewGuid(), body, signature: Sign("another-secret-0123456789", body));
        var otherBody = await PostAsync("pull_request", Guid.NewGuid(), body, signature: Sign(TrekkyApiFactory.WebhookSecret, body + " "));

        foreach (var response in new[] { unsigned, wrong, otherBody })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        Assert.Empty((await DeliveriesAsync(owner)).Items);
    }

    [Fact]
    public async Task GitHubs_ping_and_events_Trekky_does_not_follow_are_answered_without_storing_them()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);

        Assert.Equal(HttpStatusCode.OK, (await PostSignedAsync("ping", Guid.NewGuid(), "{\"zen\":\"Keep it simple.\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostSignedAsync("issues", Guid.NewGuid(), "{}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostSignedAsync("pull_request", Guid.NewGuid(), PullRequestBody(linked, "labeled", "HOOK-1-x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostSignedAsync("push", Guid.NewGuid(), PushBody(linked, "HOOK-1-x", created: false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostSignedAsync("pull_request", Guid.NewGuid(), "{\"action\":\"opened\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync("ping", null, "{}", Sign(TrekkyApiFactory.WebhookSecret, "{}"))).StatusCode);

        Assert.Empty((await DeliveriesAsync(owner)).Items);
    }

    [Fact]
    public async Task A_branch_then_its_pull_request_then_the_merge_move_the_item_to_Done_as_GitHub()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Follow pull requests");
        var branch = $"{item.Key}-follow-prs";

        await DeliverAsync(owner, "push", PushBody(linked, branch, created: true));
        Assert.Equal("in_progress", await StatusAsync(owner, item.Id));

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", branch, updatedAt: 1));
        Assert.Equal("in_review", await StatusAsync(owner, item.Id));

        var merged = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", branch, merged: true, updatedAt: 2));
        Assert.Equal("done", await StatusAsync(owner, item.Id));
        Assert.Equal("processed", merged.Status);
        Assert.Equal(item.Key, merged.WorkItemKey);

        var history = await StatusEventsAsync(owner, item.Id, 3);
        Assert.All(history, e =>
        {
            Assert.Equal("github", e.GetProperty("actor").GetProperty("type").GetString());
            Assert.Equal("GitHub", e.GetProperty("actor").GetProperty("displayName").GetString());
        });
        var mergedVia = history[0].GetProperty("payload").GetProperty("via");
        Assert.Equal(linked.PullRequest, mergedVia.GetProperty("pullRequest").GetInt32());
        Assert.Equal($"https://github.com/{linked.Repository}/pull/{linked.PullRequest}", mergedVia.GetProperty("url").GetString());
        Assert.Equal(branch, history[2].GetProperty("payload").GetProperty("via").GetProperty("branch").GetString());

        var pullRequest = Assert.Single((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items);
        Assert.Equal(new PullRequestView(
            linked.Repository, linked.PullRequest, $"{item.Key}: Follow pull requests",
            $"https://github.com/{linked.Repository}/pull/{linked.PullRequest}", "merged", branch, "dev"),
            pullRequest with { UpdatedAt = default });
    }

    [Fact]
    public async Task A_merge_into_the_done_branch_moves_an_item_from_To_Do_through_every_status()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Straight to Done");

        // A key in the title is enough when the branch has none.
        var body = PullRequestBody(linked, "closed", "fix-typo", merged: true, title: $"{item.Key}: Straight to Done");
        await DeliverAsync(owner, "pull_request", body);

        Assert.Equal("done", await StatusAsync(owner, item.Id));
        var steps = (await StatusEventsAsync(owner, item.Id, 3))
            .Select(e => e.GetProperty("payload").GetProperty("to").GetString())
            .Reverse();
        Assert.Equal(["in_progress", "in_review", "done"], steps);
    }

    [Fact]
    public async Task A_draft_waits_in_progress_goes_to_review_when_ready_and_back_when_closed_unmerged()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Draft first");
        var branch = $"{item.Key}-draft";

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", branch, draft: true, updatedAt: 1));
        Assert.Equal("in_progress", await StatusAsync(owner, item.Id));
        Assert.Equal("draft", Assert.Single((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items).State);

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "ready_for_review", branch, updatedAt: 2));
        Assert.Equal("in_review", await StatusAsync(owner, item.Id));

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", branch, updatedAt: 3));
        Assert.Equal("in_progress", await StatusAsync(owner, item.Id));
        Assert.Equal("closed", Assert.Single((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items).State);
    }

    [Fact]
    public async Task A_redelivered_event_changes_nothing()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Once");
        var deliveryId = Guid.NewGuid();
        var body = PullRequestBody(linked, "opened", $"{item.Key}-once");

        Assert.Equal(HttpStatusCode.Accepted, (await PostSignedAsync("pull_request", deliveryId, body)).StatusCode);
        await WaitProcessedAsync(owner, deliveryId);
        await StatusEventsAsync(owner, item.Id, 2);

        // Moved back by hand; GitHub then redelivers the same event.
        await ChangeStatusAsync(owner, item.Id, "todo");
        Assert.Equal(HttpStatusCode.OK, (await PostSignedAsync("pull_request", deliveryId, body)).StatusCode);
        await Task.Delay(1500);

        Assert.Equal("todo", await StatusAsync(owner, item.Id));
        Assert.Single((await DeliveriesAsync(owner)).Items);
    }

    [Fact]
    public async Task An_item_already_Done_is_never_moved_back()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Finished");
        foreach (var to in new[] { "in_progress", "in_review", "done" })
        {
            await ChangeStatusAsync(owner, item.Id, to);
        }

        var reopened = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "reopened", $"{item.Key}-again", updatedAt: 1));
        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", $"{item.Key}-again", updatedAt: 2));
        await DeliverAsync(owner, "push", PushBody(linked, $"{item.Key}-another", created: true));

        Assert.Equal("done", await StatusAsync(owner, item.Id));
        Assert.Equal("processed", reopened.Status);
        Assert.Contains("left in done", reopened.Detail);
    }

    [Fact]
    public async Task A_merge_moves_to_Done_only_into_the_projects_done_branch()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Done on staging");
        var branch = $"{item.Key}-staging";
        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", branch, updatedAt: 1));

        var link = await SendAsync(owner, HttpMethod.Get, $"/api/v1/projects/{linked.ProjectId}/github");
        var etag = link.Headers.ETag!.ToString();
        var settings = await link.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("dev", settings.GetProperty("doneBranch").GetString());
        var changed = await SendAsync(owner, HttpMethod.Put, $"/api/v1/projects/{linked.ProjectId}/github", JsonContent.Create(new
        {
            installationId = settings.GetProperty("installationId").GetGuid(),
            repository = linked.Repository,
            doneBranch = "staging",
        }), etag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("staging", (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("doneBranch").GetString());

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", branch, merged: true, baseBranch: "dev", updatedAt: 2));
        Assert.Equal("in_review", await StatusAsync(owner, item.Id));

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", branch, merged: true, baseBranch: "staging", updatedAt: 3));
        Assert.Equal("done", await StatusAsync(owner, item.Id));
    }

    [Fact]
    public async Task Events_without_a_key_of_a_linked_project_or_from_an_unknown_installation_or_repository_move_nothing()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Untouched");
        var other = await CreateProjectAsync(owner, "OTHER");
        var otherItem = await CreateItemAsync(owner, other, "Not in this repository");

        var noKey = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", "fix-typo", title: "Fix a typo"));
        var notrekky = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", "TRK-24-history"));
        var otherProject = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", $"{otherItem.Key}-x"));
        var missing = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", "HOOK-999-x"));

        Assert.All(new[] { noKey, notrekky, otherProject, missing }, d => Assert.Equal("ignored", d.Status));
        Assert.Equal("No work item key in the branch or title.", noKey.Detail);

        // A repository the organization did not link is stored as ignored; an installation nobody connected, not at all.
        var unlinkedId = Guid.NewGuid();
        var unlinked = linked with { RepositoryId = GitHub.NextId(), Repository = "acme/elsewhere" };
        Assert.Equal(HttpStatusCode.Accepted, (await PostSignedAsync("pull_request", unlinkedId, PullRequestBody(unlinked, "opened", $"{item.Key}-x"))).StatusCode);
        var unknown = linked with { InstallationId = GitHub.NextId() };
        Assert.Equal(HttpStatusCode.Accepted, (await PostSignedAsync("pull_request", Guid.NewGuid(), PullRequestBody(unknown, "opened", $"{item.Key}-x"))).StatusCode);

        var deliveries = (await DeliveriesAsync(owner)).Items;
        Assert.Equal("ignored", deliveries.Single(d => d.DeliveryId == unlinkedId).Status);
        Assert.Equal(5, deliveries.Count);
        Assert.Equal("todo", await StatusAsync(owner, item.Id));
        Assert.Equal("todo", await StatusAsync(owner, otherItem.Id));
    }

    [Fact]
    public async Task Closing_a_superseded_pull_request_keeps_the_item_in_review_while_another_is_open()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Second try");
        var replacement = linked with { PullRequest = linked.PullRequest + 1 };
        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", $"{item.Key}-first", updatedAt: 1));
        await DeliverAsync(owner, "pull_request", PullRequestBody(replacement, "opened", $"{item.Key}-second", updatedAt: 2));

        var closed = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", $"{item.Key}-first", updatedAt: 3));

        Assert.Equal("processed", closed.Status);
        Assert.Contains("another pull request is still open", closed.Detail);
        Assert.Equal("in_review", await StatusAsync(owner, item.Id));
    }

    [Fact]
    public async Task A_pull_request_from_a_fork_moves_nothing_and_is_not_shown_on_the_item()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Public repository");

        // Anyone can fork a public repository and open a pull request whose branch or title names an item.
        var fork = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", $"{item.Key}-spam", fromFork: true));

        Assert.Equal("ignored", fork.Status);
        Assert.Contains("fork", fork.Detail);
        Assert.Equal("todo", await StatusAsync(owner, item.Id));
        Assert.Empty((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items);
    }

    [Fact]
    public async Task GitHubs_redelivery_of_a_failed_delivery_processes_it_again()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Retry me");
        var deliveryId = Guid.NewGuid();
        var body = PullRequestBody(linked, "opened", $"{item.Key}-retry");
        Assert.Equal(HttpStatusCode.Accepted, (await PostSignedAsync("pull_request", deliveryId, body)).StatusCode);
        await WaitProcessedAsync(owner, deliveryId);

        // As if processing had failed five times: given up, and the item moved back by hand.
        await ChangeStatusAsync(owner, item.Id, "todo");
        await using (var connection = new NpgsqlConnection(factory.SuperuserConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "UPDATE github.webhook_deliveries SET status = 'failed', attempts = 5 WHERE delivery_id = @id", connection);
            command.Parameters.AddWithValue("id", deliveryId);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        Assert.Equal(HttpStatusCode.Accepted, (await PostSignedAsync("pull_request", deliveryId, body)).StatusCode);
        var again = await WaitProcessedAsync(owner, deliveryId);

        Assert.Equal("processed", again.Status);
        Assert.Equal(0, again.Attempts);
        Assert.Equal("in_review", await StatusAsync(owner, item.Id));
    }

    [Fact]
    public async Task A_pull_request_that_stops_naming_the_item_leaves_its_page_and_unlinking_drops_the_rest()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Renamed");
        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", "fix-typo", title: $"{item.Key}: Renamed", updatedAt: 1));
        Assert.Single((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items);

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "edited", "fix-typo", title: "Just a typo", updatedAt: 2));
        Assert.Empty((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items);

        var other = linked with { PullRequest = linked.PullRequest + 1 };
        await DeliverAsync(owner, "pull_request", PullRequestBody(other, "opened", $"{item.Key}-second", updatedAt: 3));
        Assert.Single((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/projects/{linked.ProjectId}/github")).StatusCode);
        Assert.Empty((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items);
    }

    [Fact]
    public async Task An_older_event_arriving_late_changes_neither_the_pull_request_nor_the_item()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Out of order");
        var branch = $"{item.Key}-late";

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "closed", branch, updatedAt: 5));
        var late = await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", branch, updatedAt: 1));

        Assert.Contains("Older than the last event", late.Detail);
        Assert.Equal("todo", await StatusAsync(owner, item.Id));
        Assert.Equal("closed", Assert.Single((await GetAsync<PullRequestListBody>(owner, $"/api/v1/work-items/{item.Id}/pull-requests")).Items).State);
    }

    [Fact]
    public async Task A_webhook_moves_only_items_of_the_organization_that_connected_its_installation()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        using var stranger = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var strangers = await LinkedRepositoryAsync(stranger);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Mine");
        var theirs = await CreateItemAsync(stranger, strangers.ProjectId, "Theirs");
        Assert.Equal(item.Key, theirs.Key);

        await DeliverAsync(owner, "pull_request", PullRequestBody(linked, "opened", $"{item.Key}-x"));

        Assert.Equal("in_review", await StatusAsync(owner, item.Id));
        Assert.Equal("todo", await StatusAsync(stranger, theirs.Id));
        Assert.Empty((await DeliveriesAsync(stranger)).Items);
        Assert.Empty((await GetAsync<PullRequestListBody>(stranger, $"/api/v1/work-items/{theirs.Id}/pull-requests")).Items);
        var hidden = await SendAsync(stranger, HttpMethod.Get, $"/api/v1/work-items/{item.Id}/pull-requests");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task The_webhook_read_policy_shows_only_the_named_installation_and_nothing_without_it()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        using var stranger = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        await LinkedRepositoryAsync(stranger);

        await using var connection = new NpgsqlConnection(factory.AppConnectionString);
        await connection.OpenAsync();

        Assert.Equal(0L, await CountInstallationsAsync(connection, setting: null));
        Assert.Equal(1L, await CountInstallationsAsync(connection, linked.InstallationId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(0L, await CountInstallationsAsync(connection, "0"));

        // Read-only: the policy lets nothing be changed.
        await using var transaction = await connection.BeginTransactionAsync();
        await using var set = new NpgsqlCommand($"SELECT set_config('app.github_installation_id', '{linked.InstallationId}', true)", connection, transaction);
        await set.ExecuteNonQueryAsync();
        await using var update = new NpgsqlCommand("UPDATE github.installations SET account_login = 'taken'", connection, transaction);
        Assert.Equal(0, await update.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Members_read_an_items_pull_requests_but_only_Admins_see_the_delivery_log()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var linked = await LinkedRepositoryAsync(owner);
        var item = await CreateItemAsync(owner, linked.ProjectId, "Roles");
        using var member = await JoinAsync(owner, "member");

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(member, HttpMethod.Get, $"/api/v1/work-items/{item.Id}/pull-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(member, HttpMethod.Get, "/api/v1/github/webhook-deliveries")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(owner, HttpMethod.Get, "/api/v1/github/webhook-deliveries?cursor=nope")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(owner, HttpMethod.Get, "/api/v1/github/webhook-deliveries?limit=0")).StatusCode);
    }

    private static async Task<long> CountInstallationsAsync(NpgsqlConnection connection, string? setting)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        if (setting is not null)
        {
            await using var set = new NpgsqlCommand("SELECT set_config('app.github_installation_id', @value, true)", connection, transaction);
            set.Parameters.AddWithValue("value", setting);
            await set.ExecuteNonQueryAsync();
        }

        await using var count = new NpgsqlCommand("SELECT count(*) FROM github.installations", connection, transaction);
        var result = (long)(await count.ExecuteScalarAsync())!;
        await transaction.RollbackAsync();
        return result;
    }

    /// <summary>A project <c>HOOK</c> linked to a new repository of a new installation, connected by <paramref name="owner"/>.</summary>
    private async Task<Linked> LinkedRepositoryAsync(SignedUpUser owner)
    {
        var repository = $"acme/app-{GitHub.NextId()}";
        GitHub.CommitFiles(repository, "dev", "Initial docs", new Dictionary<string, string?> { ["docs/README.md"] = "# Docs" });
        var repositoryId = GitHub.NextId();
        var installationId = GitHub.AddInstallation(
            $"acct-{GitHub.NextId()}", "Organization", new FakeRepository(repositoryId, repository, false, ["dev"], [], []));
        var connect = await SendAsync(owner, HttpMethod.Post, "/api/v1/github/installations",
            JsonContent.Create(new { code = GitHub.CodeFor($"user-{installationId}", installationId), installationId }));
        Assert.Equal(HttpStatusCode.Created, connect.StatusCode);
        var connectionId = (await connect.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var project = await CreateProjectAsync(owner, "HOOK");
        var link = await SendAsync(owner, HttpMethod.Put, $"/api/v1/projects/{project}/github",
            JsonContent.Create(new { installationId = connectionId, repository }));
        Assert.True(link.StatusCode == HttpStatusCode.Created, await link.Content.ReadAsStringAsync());
        return new Linked(project, repository, repositoryId, installationId, (int)(GitHub.NextId() % 10_000) + 1);
    }

    /// <summary>Posts a signed event and waits until the dispatcher processed it; returns its admin log entry.</summary>
    private async Task<DeliveryBody> DeliverAsync(SignedUpUser owner, string eventName, string body)
    {
        var deliveryId = Guid.NewGuid();
        var response = await PostSignedAsync(eventName, deliveryId, body);
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, $"{eventName} answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await WaitProcessedAsync(owner, deliveryId);
    }

    private static async Task<DeliveryBody> WaitProcessedAsync(SignedUpUser owner, Guid deliveryId)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var delivery = (await DeliveriesAsync(owner)).Items.FirstOrDefault(d => d.DeliveryId == deliveryId);
            if (delivery is not null && delivery.Status != "pending")
            {
                return delivery;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Delivery {deliveryId} was not processed within 10 seconds.");
    }

    private static Task<DeliveryPageBody> DeliveriesAsync(SignedUpUser owner)
        => GetAsync<DeliveryPageBody>(owner, "/api/v1/github/webhook-deliveries");

    /// <summary>The item's newest status changes, newest first, once there are at least <paramref name="count"/>.</summary>
    private static async Task<List<JsonElement>> StatusEventsAsync(SignedUpUser user, Guid itemId, int count)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var page = await GetAsync<JsonElement>(user, $"/api/v1/work-items/{itemId}/history");
            var events = page.GetProperty("items").EnumerateArray()
                .Where(e => e.GetProperty("eventType").GetString() == "WorkItemStatusChanged")
                .Select(e => e.Clone())
                .ToList();
            if (events.Count >= count)
            {
                return events;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"Fewer than {count} status changes for {itemId} within 10 seconds.");
    }

    private Task<HttpResponseMessage> PostSignedAsync(string eventName, Guid deliveryId, string body)
        => PostAsync(eventName, deliveryId, body, Sign(TrekkyApiFactory.WebhookSecret, body));

    private async Task<HttpResponseMessage> PostAsync(string eventName, Guid? deliveryId, string body, string? signature)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, WebhooksPath)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-GitHub-Event", eventName);
        if (deliveryId is { } id)
        {
            request.Headers.Add("X-GitHub-Delivery", id.ToString());
        }

        if (signature is not null)
        {
            request.Headers.Add("X-Hub-Signature-256", signature);
        }

        return await client.SendAsync(request);
    }

    private static string Sign(string secret, string body)
        => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));

    private static string PullRequestBody(
        Linked linked,
        string action,
        string branch,
        bool draft = false,
        bool merged = false,
        string baseBranch = "dev",
        string? title = null,
        int updatedAt = 0,
        bool fromFork = false)
        => new JsonObject
        {
            ["action"] = action,
            ["installation"] = new JsonObject { ["id"] = linked.InstallationId },
            ["repository"] = new JsonObject { ["id"] = linked.RepositoryId, ["full_name"] = linked.Repository },
            ["pull_request"] = new JsonObject
            {
                ["number"] = linked.PullRequest,
                ["title"] = title ?? $"{branch[..Math.Max(branch.IndexOf('-', branch.IndexOf('-') + 1), 0)]}: Follow pull requests",
                ["html_url"] = $"https://github.com/{linked.Repository}/pull/{linked.PullRequest}",
                ["state"] = action == "closed" ? "closed" : "open",
                ["draft"] = draft,
                ["merged"] = merged,
                ["updated_at"] = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero).AddMinutes(updatedAt).ToString("O"),
                ["head"] = new JsonObject
                {
                    ["ref"] = branch,
                    ["repo"] = new JsonObject { ["id"] = fromFork ? linked.RepositoryId + 1 : linked.RepositoryId },
                },
                ["base"] = new JsonObject { ["ref"] = baseBranch },
            },
        }.ToJsonString();

    private static string PushBody(Linked linked, string branch, bool created)
        => new JsonObject
        {
            ["ref"] = $"refs/heads/{branch}",
            ["created"] = created,
            ["deleted"] = false,
            ["installation"] = new JsonObject { ["id"] = linked.InstallationId },
            ["repository"] = new JsonObject { ["id"] = linked.RepositoryId, ["full_name"] = linked.Repository },
        }.ToJsonString();

    private static async Task<string> StatusAsync(SignedUpUser user, Guid itemId)
        => (await GetAsync<JsonElement>(user, $"/api/v1/work-items/{itemId}")).GetProperty("status").GetString()!;

    private static async Task ChangeStatusAsync(SignedUpUser user, Guid itemId, string to)
    {
        var current = await SendAsync(user, HttpMethod.Get, $"/api/v1/work-items/{itemId}");
        var response = await SendAsync(user, HttpMethod.Post, $"/api/v1/work-items/{itemId}/status", JsonContent.Create(new { to }),
            current.Headers.ETag!.ToString());
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> CreateProjectAsync(SignedUpUser user, string key)
    {
        var response = await SendAsync(user, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = $"Project {key}", key }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<ItemBody> CreateItemAsync(SignedUpUser user, Guid projectId, string title)
    {
        var response = await SendAsync(user, HttpMethod.Post, $"/api/v1/projects/{projectId}/work-items", JsonContent.Create(new { type = "task", title }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ItemBody>())!;
    }

    /// <summary>A new user moved into <paramref name="owner"/>'s organization with <paramref name="role"/>, with fresh tokens.</summary>
    private async Task<SignedUpUser> JoinAsync(SignedUpUser owner, string role)
    {
        var user = await AuthFlow.SignedUpUserAsync(factory, "Joiner");
        var userId = (await GetAsync<JsonElement>(user, "/api/v1/me")).GetProperty("user").GetProperty("id").GetGuid();
        var orgId = (await GetAsync<JsonElement>(owner, "/api/v1/me")).GetProperty("organization").GetProperty("id").GetGuid();
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE identity.memberships SET org_id = @org, role = @role WHERE user_id = @user", connection);
        command.Parameters.AddWithValue("org", orgId);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("user", userId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
        return user with { Tokens = await AuthFlow.GetTokensAsync(user.Client) };
    }

    private static async Task<T> GetAsync<T>(SignedUpUser user, string path)
    {
        var response = await SendAsync(user, HttpMethod.Get, path);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path} answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<HttpResponseMessage> SendAsync(
        SignedUpUser user, HttpMethod method, string path, HttpContent? content = null, string? ifMatch = null)
    {
        var request = AuthFlow.WithBearer(method, path, user.Tokens.AccessToken);
        request.Content = content;
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return user.Client.SendAsync(request);
    }

    private sealed record Linked(Guid ProjectId, string Repository, long RepositoryId, long InstallationId, int PullRequest);

    private sealed record ItemBody(Guid Id, string Key);

    private sealed record PullRequestView(
        string Repository, int Number, string Title, string Url, string State, string HeadBranch, string BaseBranch,
        DateTimeOffset UpdatedAt = default);

    private sealed record PullRequestListBody(List<PullRequestView> Items);

    private sealed record DeliveryBody(
        Guid Id, Guid DeliveryId, string Event, string Action, string Repository, int? PullRequest, string Branch,
        string? WorkItemKey, string Status, string? Detail, int Attempts);

    private sealed record DeliveryPageBody(List<DeliveryBody> Items, string? NextCursor);
}
