using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-78: work items link docs of their project's docs repository (ADR-0043). Each link shows whether its doc is
/// still there, the doc shows its linked items, and every link and unlink lands in the item's history.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DocLinkEndpointsTests(TrekkyApiFactory factory)
{
    private static readonly Dictionary<string, string?> Handbook = new()
    {
        ["docs/README.md"] = "# Handbook\n\nStart here.\n",
        ["docs/guide/setup.md"] = "# Setting up\n\nRun Docker Compose.\n",
        ["docs/guide/deploy.md"] = "# Deploying\n\nBehind Tailscale Funnel.\n",
        ["docs/notes.txt"] = "not a doc",
    };

    private FakeGitHub GitHub => factory.GitHub;

    [Fact]
    public async Task Linking_a_doc_shows_it_on_the_item_and_the_item_on_the_doc_with_a_history_event()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Write the setup guide");

        var response = await LinkAsync(owner, item.Id, "guide/setup.md");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var link = (await response.Content.ReadFromJsonAsync<DocLinkBody>())!;
        Assert.Equal("guide/setup.md", link.Path);
        Assert.Equal("Setting up", link.Title);
        Assert.Equal($"https://github.com/{docs.Repository}/blob/dev/docs/guide/setup.md", link.HtmlUrl);
        Assert.Equal("ok", link.State);
        Assert.Equal($"/api/v1/work-items/{item.Id}/doc-links/{link.Id}", response.Headers.Location?.OriginalString);

        var list = await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links");
        Assert.Equal("ok", list.Docs);
        Assert.Equal([link], list.Items);

        var linked = await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "guide/setup.md"));
        var only = Assert.Single(linked.Items);
        Assert.Equal(new LinkedWorkItemBody(link.Id, item.Id, item.Key, "task", "todo", "Write the setup guide"), only);
        Assert.Empty((await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "README.md"))).Items);

        var linkedEvent = await WaitForEventAsync(owner, item.Id, "WorkItemDocLinked");
        var payload = linkedEvent.GetProperty("payload");
        Assert.Equal(link.Id, payload.GetProperty("linkId").GetGuid());
        Assert.Equal("guide/setup.md", payload.GetProperty("path").GetString());
        Assert.Equal("Setting up", payload.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Linked_items_come_a_page_at_a_time_oldest_link_first_with_their_current_status()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var items = new List<ItemBody>();
        for (var i = 0; i < 10; i++)
        {
            items.Add(await CreateItemAsync(owner, docs.ProjectId, $"Item {i}"));
        }

        foreach (var item in items)
        {
            Assert.Equal(HttpStatusCode.Created, (await LinkAsync(owner, item.Id, "README.md")).StatusCode);
        }

        await ChangeStatusAsync(owner, items[0], "in_progress");

        // Oldest link first, a page at a time; the last page has no cursor.
        var first = await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "README.md") + "&limit=6");
        Assert.NotNull(first.NextCursor);
        var second = await GetAsync<LinkedWorkItemListBody>(
            owner, DocItemsPath(docs.ProjectId, "README.md") + $"&limit=6&cursor={Uri.EscapeDataString(first.NextCursor)}");
        Assert.Null(second.NextCursor);
        Assert.Equal(items.Select(i => i.Key), first.Items.Concat(second.Items).Select(i => i.Key));
        Assert.Equal("in_progress", first.Items[0].Status);

        var badCursor = await SendAsync(owner, HttpMethod.Get, DocItemsPath(docs.ProjectId, "README.md") + "&cursor=nope");
        Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
    }

    [Fact]
    public async Task A_doc_deleted_on_GitHub_shows_as_a_missing_link_until_it_is_removed()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Deploy notes");
        var deploy = await LinkedAsync(owner, item.Id, "guide/deploy.md");
        await LinkedAsync(owner, item.Id, "README.md");

        GitHub.CommitFiles(docs.Repository, "dev", "Drop the deploy guide", new Dictionary<string, string?>
        {
            ["docs/guide/deploy.md"] = null,
        });
        var refresh = await SendAsync(owner, HttpMethod.Get, $"/api/v1/projects/{docs.ProjectId}/docs?refresh=true");
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);

        var list = await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links");
        Assert.Equal(["README.md", "guide/deploy.md"], list.Items.Select(l => l.Path));
        Assert.Equal(["ok", "missing"], list.Items.Select(l => l.State));
        Assert.Null(list.Items[1].Title);
        Assert.Null(list.Items[1].HtmlUrl);

        // The doc's side still lists the item, so the broken link can be found and removed from either end.
        Assert.Single((await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "guide/deploy.md"))).Items);
        Assert.Equal(HttpStatusCode.OK, (await UnlinkAsync(owner, item.Id, deploy.Id)).StatusCode);
        Assert.Equal(["README.md"], (await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links")).Items.Select(l => l.Path));
    }

    [Fact]
    public async Task A_docs_cache_cut_short_never_calls_a_doc_it_does_not_list_missing()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Big handbook");
        await LinkedAsync(owner, item.Id, "guide/deploy.md");
        var orgId = (await GetAsync<MeBody>(owner, "/api/v1/me")).Organization.Id;

        // As if the folder held more than the cache keeps (DocFile.MaxFiles): the cache lists neither guide.
        await using (var connection = new NpgsqlConnection(factory.SuperuserConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                """
                UPDATE github.doc_trees SET truncated = true
                WHERE id IN (SELECT tree_id FROM github.doc_files WHERE org_id = @org);
                DELETE FROM github.doc_files WHERE org_id = @org AND path IN ('guide/deploy.md', 'guide/setup.md');
                """,
                connection);
            command.Parameters.AddWithValue("org", orgId);
            await command.ExecuteNonQueryAsync();
        }

        // Shown from the cache, without asking GitHub: not broken, just not known.
        var list = await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links");
        Assert.Equal("unknown", Assert.Single(list.Items).State);

        // Linking asks GitHub about the one doc.
        Assert.Equal(HttpStatusCode.Created, (await LinkAsync(owner, item.Id, "guide/setup.md")).StatusCode);
        var gone = await AssertProblemAsync(await LinkAsync(owner, item.Id, "guide/nowhere.md"), HttpStatusCode.NotFound);
        Assert.Equal("Doc not found", gone.Title);

        // With the app removed from the repository, there is nothing to link, now or after a retry.
        GitHub.Uninstall(docs.InstallationId);
        var uninstalled = await AssertProblemAsync(await LinkAsync(owner, item.Id, "guide/nowhere.md"), HttpStatusCode.Conflict);
        Assert.Equal("No docs repository linked", uninstalled.Title);
    }

    [Fact]
    public async Task Unlinking_removes_the_link_once_with_a_history_event()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Setup");
        var other = await CreateItemAsync(owner, docs.ProjectId, "Other");
        var link = await LinkedAsync(owner, item.Id, "guide/setup.md");

        await AssertProblemAsync(await UnlinkAsync(owner, other.Id, link.Id), HttpStatusCode.NotFound);
        var removed = await UnlinkAsync(owner, item.Id, link.Id);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var body = (await removed.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal((link.Id, "guide/setup.md"), (body.GetProperty("id").GetGuid(), body.GetProperty("path").GetString()));
        var removedAt = body.GetProperty("removedAt").GetDateTimeOffset();
        await AssertProblemAsync(await UnlinkAsync(owner, item.Id, link.Id), HttpStatusCode.NotFound);

        Assert.Empty((await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links")).Items);
        Assert.Empty((await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "guide/setup.md"))).Items);
        var unlinked = await WaitForEventAsync(owner, item.Id, "WorkItemDocUnlinked");
        Assert.Equal("guide/setup.md", unlinked.GetProperty("payload").GetProperty("path").GetString());
        Assert.Equal(removedAt, unlinked.GetProperty("occurredAt").GetDateTimeOffset());

        // Linked again after removal: a new link.
        Assert.Equal(HttpStatusCode.Created, (await LinkAsync(owner, item.Id, "guide/setup.md")).StatusCode);
    }

    [Fact]
    public async Task A_doc_is_linked_once_and_only_when_it_exists()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Setup");
        await LinkedAsync(owner, item.Id, "guide/setup.md");

        var twice = await AssertProblemAsync(await LinkAsync(owner, item.Id, "guide/setup.md"), HttpStatusCode.Conflict);
        Assert.Equal("Doc already linked", twice.Title);
        var missing = await AssertProblemAsync(await LinkAsync(owner, item.Id, "guide/nothing.md"), HttpStatusCode.NotFound);
        Assert.Equal("Doc not found", missing.Title);
        await AssertProblemAsync(await LinkAsync(owner, Guid.CreateVersion7(), "README.md"), HttpStatusCode.NotFound);

        foreach (var path in new[] { "", "../README.md", "/README.md", "guide\\setup.md", "notes.txt", "guide//setup.md" })
        {
            var invalid = await AssertProblemAsync(await LinkAsync(owner, item.Id, path), HttpStatusCode.BadRequest);
            Assert.Contains("path", invalid.Errors!.Keys);
        }

        await AssertProblemAsync(await SendAsync(owner, HttpMethod.Get, DocItemsPath(docs.ProjectId, "../README.md")), HttpStatusCode.BadRequest);
        Assert.Single((await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links")).Items);
    }

    [Fact]
    public async Task A_project_without_a_docs_repository_cannot_link_docs()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var project = await CreateProjectAsync(owner, "NOREPO");
        var item = await CreateItemAsync(owner, project, "No docs here");

        var problem = await AssertProblemAsync(await LinkAsync(owner, item.Id, "README.md"), HttpStatusCode.Conflict);

        Assert.Equal("No docs repository linked", problem.Title);
        var list = await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links");
        Assert.Equal("ok", list.Docs);
        Assert.Empty(list.Items);
    }

    [Fact]
    public async Task Links_of_an_unlinked_repository_are_kept_and_shown_as_unknown()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Setup");
        await LinkedAsync(owner, item.Id, "guide/setup.md");

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/projects/{docs.ProjectId}/github")).StatusCode);

        var list = await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links");
        Assert.Equal("not_linked", list.Docs);
        var link = Assert.Single(list.Items);
        Assert.Equal("unknown", link.State);
        Assert.Equal($"https://github.com/{docs.Repository}/blob/dev/docs/guide/setup.md", link.HtmlUrl);
    }

    [Fact]
    public async Task An_item_links_at_most_50_docs()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Many docs");
        var orgId = (await GetAsync<MeBody>(owner, "/api/v1/me")).Organization.Id;

        await using (var connection = new NpgsqlConnection(factory.SuperuserConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO links.link (id, org_id, from_type, from_id, from_key, to_type, to_id, to_key, created_by, created_at)
                SELECT gen_random_uuid(), @org, 'work_item', @item, @key, 'doc', @project, 'old/' || n || '.md', gen_random_uuid(), now()
                FROM generate_series(1, 50) AS n
                """,
                connection);
            command.Parameters.AddWithValue("org", orgId);
            command.Parameters.AddWithValue("item", item.Id);
            command.Parameters.AddWithValue("key", item.Key);
            command.Parameters.AddWithValue("project", docs.ProjectId);
            await command.ExecuteNonQueryAsync();
        }

        var problem = await AssertProblemAsync(await LinkAsync(owner, item.Id, "README.md"), HttpStatusCode.UnprocessableEntity);

        Assert.Equal("Too many doc links", problem.Title);
    }

    [Fact]
    public async Task A_viewer_reads_links_but_cannot_change_them()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Setup");
        var link = await LinkedAsync(owner, item.Id, "guide/setup.md");
        using var viewer = await JoinAsync(owner, "viewer");

        Assert.Single((await GetAsync<DocLinkListBody>(viewer, $"/api/v1/work-items/{item.Id}/doc-links")).Items);
        Assert.Single((await GetAsync<LinkedWorkItemListBody>(viewer, DocItemsPath(docs.ProjectId, "guide/setup.md"))).Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await LinkAsync(viewer, item.Id, "README.md")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await UnlinkAsync(viewer, item.Id, link.Id)).StatusCode);
        Assert.Single((await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links")).Items);
    }

    [Fact]
    public async Task Another_organization_sees_and_changes_none_of_the_links()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Setup");
        var link = await LinkedAsync(owner, item.Id, "guide/setup.md");
        using var stranger = await AuthFlow.SignedUpUserAsync(factory, "Stranger");

        await AssertProblemAsync(await SendAsync(stranger, HttpMethod.Get, $"/api/v1/work-items/{item.Id}/doc-links"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await LinkAsync(stranger, item.Id, "README.md"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await UnlinkAsync(stranger, item.Id, link.Id), HttpStatusCode.NotFound);
        Assert.Empty((await GetAsync<LinkedWorkItemListBody>(stranger, DocItemsPath(docs.ProjectId, "guide/setup.md"))).Items);

        Assert.Single((await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links")).Items);
    }

    [Fact]
    public async Task Link_rows_are_protected_by_row_level_security()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Setup");
        await LinkedAsync(owner, item.Id, "guide/setup.md");

        // The API's own role with no organization set sees no rows at all.
        await using var connection = new NpgsqlConnection(factory.AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM links.link", connection);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Links_follow_a_doc_moved_through_Trekky_once_its_pull_request_is_seen_merged()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var first = await CreateItemAsync(owner, docs.ProjectId, "Write the setup guide");
        var second = await CreateItemAsync(owner, docs.ProjectId, "Review the setup guide");
        var firstLink = await LinkedAsync(owner, first.Id, "guide/setup.md");
        await LinkedAsync(owner, second.Id, "guide/setup.md");
        var alreadyThere = await LinkedAsync(owner, second.Id, "guide/deploy.md");
        await WaitForEventAsync(owner, second.Id, "WorkItemDocLinked");

        // TREK-131: move setup.md onto a path the second item links already (deploy.md is moved away first so it is free).
        GitHub.CommitFiles(docs.Repository, "dev", "Drop deploy", new Dictionary<string, string?> { ["docs/guide/deploy.md"] = null });
        var move = await SendAsync(owner, HttpMethod.Post, $"/api/v1/projects/{docs.ProjectId}/docs/moves", JsonContent.Create(new
        {
            path = "guide/setup.md",
            newPath = "guide/deploy.md",
            baseBlobSha = FakeGitHub.BlobSha("# Setting up\n\nRun Docker Compose.\n"u8.ToArray()),
            summary = "Setup is part of deploying now",
        }));
        Assert.True(move.StatusCode == HttpStatusCode.Created, await move.Content.ReadAsStringAsync());
        var pull = Assert.Single(GitHub.PullRequests(docs.Repository));

        // Until the merge is seen, the links stay where they were.
        await AgeStatusesAsync(docs.ProjectId);
        await GetAsync<JsonElement>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"));
        Assert.Equal(["guide/setup.md"], (await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{first.Id}/doc-links")).Items.Select(l => l.Path));

        // Merged on GitHub; Trekky sees it when the doc's pull requests are read again, here from the old path.
        pull.State = "closed";
        pull.Merged = true;
        GitHub.CommitFiles(docs.Repository, "dev", "Merge", new Dictionary<string, string?>
        {
            ["docs/guide/setup.md"] = null,
            ["docs/guide/deploy.md"] = "# Setting up\n\nRun Docker Compose.\n",
        });
        await AgeStatusesAsync(docs.ProjectId);
        await GetAsync<JsonElement>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"));

        var moved = await WaitForEventAsync(owner, first.Id, "WorkItemDocLinkMoved");
        var payload = moved.GetProperty("payload");
        Assert.Equal(firstLink.Id, payload.GetProperty("linkId").GetGuid());
        Assert.Equal("guide/setup.md", payload.GetProperty("from").GetString());
        Assert.Equal("guide/deploy.md", payload.GetProperty("to").GetString());
        Assert.Equal(pull.Number, payload.GetProperty("pullRequest").GetInt32());
        Assert.False(payload.TryGetProperty("merged", out _));
        Assert.Equal("system", moved.GetProperty("actor").GetProperty("type").GetString());

        // The first item's link points at the new path with the same id; the second item keeps its one link there.
        var firstLinks = (await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{first.Id}/doc-links")).Items;
        var followed = Assert.Single(firstLinks);
        Assert.Equal((firstLink.Id, "guide/deploy.md"), (followed.Id, followed.Path));
        Assert.Equal($"https://github.com/{docs.Repository}/blob/dev/docs/guide/deploy.md", followed.HtmlUrl);
        var mergedEvent = await WaitForEventAsync(owner, second.Id, "WorkItemDocLinkMoved");
        Assert.True(mergedEvent.GetProperty("payload").GetProperty("merged").GetBoolean());
        var secondLinks = (await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{second.Id}/doc-links")).Items;
        Assert.Equal([(alreadyThere.Id, "guide/deploy.md")], secondLinks.Select(l => (l.Id, l.Path)));
        Assert.Empty((await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "guide/setup.md"))).Items);
        Assert.Equal(2, (await GetAsync<LinkedWorkItemListBody>(owner, DocItemsPath(docs.ProjectId, "guide/deploy.md"))).Items.Count);

        // Delivered again (at least once): nothing changes and no second event is written.
        await RedeliverAsync(docs.ProjectId, "DocMoved");
        Assert.Equal(firstLinks, (await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{first.Id}/doc-links")).Items);
        var history = await GetAsync<JsonElement>(owner, $"/api/v1/work-items/{first.Id}/history");
        Assert.Single(history.GetProperty("items").EnumerateArray(), e => e.GetProperty("eventType").GetString() == "WorkItemDocLinkMoved");
    }

    [Fact]
    public async Task Links_follow_a_chain_of_moves_to_the_last_path()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var item = await CreateItemAsync(owner, docs.ProjectId, "Write the setup guide");
        var link = await LinkedAsync(owner, item.Id, "guide/setup.md");
        const string text = "# Setting up\n\nRun Docker Compose.\n";
        var sha = FakeGitHub.BlobSha(System.Text.Encoding.UTF8.GetBytes(text));

        async Task<FakeGitHub.FakePullRequest> MoveAndMergeAsync(string from, string to)
        {
            var move = await SendAsync(owner, HttpMethod.Post, $"/api/v1/projects/{docs.ProjectId}/docs/moves",
                JsonContent.Create(new { path = from, newPath = to, baseBlobSha = sha, summary = $"Move to {to}" }));
            Assert.True(move.StatusCode == HttpStatusCode.Created, await move.Content.ReadAsStringAsync());
            var pull = GitHub.PullRequests(docs.Repository)[^1];
            pull.State = "closed";
            pull.Merged = true;
            GitHub.CommitFiles(docs.Repository, "dev", $"Merge #{pull.Number}", new Dictionary<string, string?>
            {
                [$"docs/{from}"] = null,
                [$"docs/{to}"] = text,
            });
            return pull;
        }

        // TREK-131: A → B is merged but not yet read back (its state is fresh) when B → C is submitted.
        await MoveAndMergeAsync("guide/setup.md", "guide/install.md");
        await MoveAndMergeAsync("guide/install.md", "guide/final.md");

        // B → C is read back merged from its new page; A → B was recorded before B → C was submitted.
        await AgeStatusesAsync(docs.ProjectId);
        await GetAsync<JsonElement>(owner, PullRequestsPath(docs.ProjectId, "guide/final.md"));

        DocLinkBody? current = null;
        for (var attempt = 0; attempt < 50 && current?.Path != "guide/final.md"; attempt++)
        {
            await Task.Delay(200);
            current = Assert.Single((await GetAsync<DocLinkListBody>(owner, $"/api/v1/work-items/{item.Id}/doc-links")).Items);
        }

        Assert.Equal((link.Id, "guide/final.md"), (current!.Id, current.Path));
    }

    /// <summary>Marks the project's processed <paramref name="eventType"/> in the github outbox pending again, and waits until it is delivered.</summary>
    private async Task RedeliverAsync(Guid projectId, string eventType)
    {
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using (var reset = new NpgsqlCommand(
            "UPDATE github.outbox SET processed_at = NULL WHERE event_type = @type AND envelope ->> 'projectId' = @project", connection))
        {
            reset.Parameters.AddWithValue("type", eventType);
            reset.Parameters.AddWithValue("project", projectId.ToString());
            Assert.Equal(1, await reset.ExecuteNonQueryAsync());
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            await using var pending = new NpgsqlCommand(
                "SELECT count(*) FROM github.outbox WHERE processed_at IS NULL AND envelope ->> 'projectId' = @project", connection);
            pending.Parameters.AddWithValue("project", projectId.ToString());
            if ((long)(await pending.ExecuteScalarAsync())! == 0)
            {
                return;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"{eventType} was not delivered again within 10 seconds.");
    }

    /// <summary>Marks the project's pull request states as read long ago, so the next list reads them from GitHub.</summary>
    private async Task AgeStatusesAsync(Guid projectId)
    {
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE github.doc_submissions SET status_checked_at = now() - interval '1 hour' WHERE project_id = @project", connection);
        command.Parameters.AddWithValue("project", projectId);
        await command.ExecuteNonQueryAsync();
    }

    private static string PullRequestsPath(Guid projectId, string path)
        => $"/api/v1/projects/{projectId}/docs/pull-requests?path={Uri.EscapeDataString(path)}";

    private async Task<LinkedDocs> LinkedDocsAsync(SignedUpUser owner)
    {
        var repository = $"acme/handbook-{GitHub.NextId()}";
        GitHub.CommitFiles(repository, "dev", "Initial docs", Handbook);
        var installationId = GitHub.AddInstallation(
            $"acct-{GitHub.NextId()}", "Organization", new FakeRepository(GitHub.NextId(), repository, false, ["dev"], [], []));
        var connect = await SendAsync(owner, HttpMethod.Post, "/api/v1/github/installations",
            JsonContent.Create(new { code = GitHub.CodeFor($"user-{installationId}", installationId), installationId }));
        Assert.Equal(HttpStatusCode.Created, connect.StatusCode);
        var connectionId = (await connect.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var project = await CreateProjectAsync(owner, "DOC");
        var link = await SendAsync(owner, HttpMethod.Put, $"/api/v1/projects/{project}/github",
            JsonContent.Create(new { installationId = connectionId, repository }));
        Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        return new LinkedDocs(project, repository, installationId);
    }

    private static string DocItemsPath(Guid projectId, string path) => $"/api/v1/projects/{projectId}/doc-links?path={Uri.EscapeDataString(path)}";

    private static Task<HttpResponseMessage> LinkAsync(SignedUpUser user, Guid itemId, string path)
        => SendAsync(user, HttpMethod.Post, $"/api/v1/work-items/{itemId}/doc-links", JsonContent.Create(new { path }));

    private static Task<HttpResponseMessage> UnlinkAsync(SignedUpUser user, Guid itemId, Guid linkId)
        => SendAsync(user, HttpMethod.Delete, $"/api/v1/work-items/{itemId}/doc-links/{linkId}");

    private static async Task<DocLinkBody> LinkedAsync(SignedUpUser user, Guid itemId, string path)
    {
        var response = await LinkAsync(user, itemId, path);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Linking {path} answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<DocLinkBody>())!;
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
        var etag = response.Headers.ETag!.ToString();
        var body = (await response.Content.ReadFromJsonAsync<ItemBody>())!;
        return body with { ETag = etag };
    }

    private static async Task ChangeStatusAsync(SignedUpUser user, ItemBody item, string to)
    {
        var response = await SendAsync(user, HttpMethod.Post, $"/api/v1/work-items/{item.Id}/status", JsonContent.Create(new { to }), item.ETag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A new user moved into <paramref name="owner"/>'s organization with <paramref name="role"/>, with fresh tokens.</summary>
    private async Task<SignedUpUser> JoinAsync(SignedUpUser owner, string role)
    {
        var user = await AuthFlow.SignedUpUserAsync(factory, "Joiner");
        var userId = (await GetAsync<MeBody>(user, "/api/v1/me")).User.Id;
        var orgId = (await GetAsync<MeBody>(owner, "/api/v1/me")).Organization.Id;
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

    /// <summary>The outbox dispatcher runs every 500 ms, so the event reaches the item's history shortly after the change.</summary>
    private static async Task<JsonElement> WaitForEventAsync(SignedUpUser user, Guid itemId, string eventType)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var page = await GetAsync<JsonElement>(user, $"/api/v1/work-items/{itemId}/history");
            foreach (var item in page.GetProperty("items").EnumerateArray())
            {
                if (item.GetProperty("eventType").GetString() == eventType)
                {
                    return item.Clone();
                }
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"No {eventType} event for {itemId} within 10 seconds.");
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

    private static async Task<ProblemBody> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.True(
            response.StatusCode == status,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} answered {response.StatusCode}, expected {status}: {await response.Content.ReadAsStringAsync()}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return (await response.Content.ReadFromJsonAsync<ProblemBody>())!;
    }

    private sealed record LinkedDocs(Guid ProjectId, string Repository, long InstallationId);

    private sealed record ItemBody(Guid Id, string Key, string? ETag);

    private sealed record DocLinkBody(Guid Id, string Path, string? Title, string? HtmlUrl, string State, DateTimeOffset CreatedAt);

    private sealed record DocLinkListBody(string Docs, List<DocLinkBody> Items);

    private sealed record LinkedWorkItemBody(Guid LinkId, Guid Id, string Key, string Type, string Status, string Title);

    private sealed record LinkedWorkItemListBody(List<LinkedWorkItemBody> Items, string? NextCursor);
}
