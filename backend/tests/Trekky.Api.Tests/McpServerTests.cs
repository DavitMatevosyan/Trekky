using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-50: the Trekky MCP server signs in as a bot with its client id and secret (or passes on a person's access
/// token), and its tools read and change work items through the REST API, so roles and workflow rules answer exactly
/// as they do in the app; API problems come back as readable tool errors, and there is no delete tool.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class McpServerTests(TrekkyApiFactory factory) : IDisposable
{
    private readonly TrekkyMcpFactory _mcp = new(factory);

    public void Dispose() => _mcp.Dispose();

    [Fact]
    public async Task Requests_without_credentials_the_api_accepts_get_401_with_a_basic_challenge()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Claude");

        foreach (var authorization in new AuthenticationHeaderValue?[]
                 {
                     null,
                     new("Basic", TrekkyMcpFactory.Basic(bot.ClientId, "wrong-secret")),
                     new("Basic", TrekkyMcpFactory.Basic("bot-unknown", bot.Secret)),
                     new("Basic", "not base64!"),
                     new("Bearer", "not-a-token"),
                     new("Negotiate", "abc"),
                 })
        {
            var response = await PostInitializeAsync(authorization);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Basic", response.Headers.WwwAuthenticate.Single().Scheme);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task A_request_from_a_web_page_is_refused_even_with_valid_credentials()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Claude");

        var response = await PostInitializeAsync(new("Basic", TrekkyMcpFactory.Basic(bot.ClientId, bot.Secret)), origin: "https://evil.example");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_request_for_another_host_name_is_refused_even_with_valid_credentials()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var bot = await CreateBotAsync(owner, "Claude");

        var response = await PostInitializeAsync(new("Basic", TrekkyMcpFactory.Basic(bot.ClientId, bot.Secret)), host: "other.example");

        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_server_offers_the_read_and_write_tools_and_no_delete_tool()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await using var client = await ConnectAsync(await CreateBotAsync(owner, "Claude"));

        var tools = await client.ListToolsAsync();

        Assert.Equal(
            ["add_comment", "change_status", "create_work_item", "find_docs", "get_work_item", "list_members", "list_projects", "read_doc", "search_work_items", "update_work_item"],
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools.Where(t => t.Name.StartsWith("list_", StringComparison.Ordinal) || t.Name.StartsWith("get_", StringComparison.Ordinal) || t.Name.StartsWith("search_", StringComparison.Ordinal)
                                    || t.Name.StartsWith("find_", StringComparison.Ordinal) || t.Name.StartsWith("read_", StringComparison.Ordinal)),
            t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
        // Of the writes, only the edit that can overwrite or clear fields is marked destructive.
        Assert.Equal(["update_work_item"], tools
            .Where(t => t.ProtocolTool.Annotations?.ReadOnlyHint != true && t.ProtocolTool.Annotations?.DestructiveHint != false)
            .Select(t => t.Name));
    }

    [Fact]
    public async Task A_bot_creates_finds_edits_moves_and_comments_on_work_items_as_itself()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "MCP");
        var bot = await CreateBotAsync(owner, "Claude");
        await using var client = await ConnectAsync(bot);

        var projects = await CallAsync(client, "list_projects");
        Assert.Equal("MCP", projects.GetProperty("items").EnumerateArray().Single().GetProperty("key").GetString());

        var epic = await CallAsync(client, "create_work_item", new() { ["projectKey"] = "mcp", ["type"] = "epic", ["title"] = "Agent access" });
        var story = await CallAsync(client, "create_work_item", new()
        {
            ["projectKey"] = "MCP",
            ["type"] = "story",
            ["title"] = "MCP server",
            ["description"] = "Over the **REST** API.",
            ["parentKey"] = epic.GetProperty("key").GetString(),
        });
        Assert.Equal(("MCP-2", "todo", "MCP-1", "Claude"), (
            story.GetProperty("key").GetString(),
            story.GetProperty("status").GetString(),
            story.GetProperty("parentKey").GetString(),
            story.GetProperty("createdBy").GetProperty("displayName").GetString()));

        var updated = await CallAsync(client, "update_work_item", new() { ["key"] = "MCP-2", ["title"] = "Trekky MCP server", ["assignee"] = "me" });
        Assert.Equal(("Trekky MCP server", bot.UserId.ToString()), (
            updated.GetProperty("title").GetString(),
            updated.GetProperty("assignee").GetProperty("id").GetString()));
        var cleared = await CallAsync(client, "update_work_item", new() { ["key"] = "MCP-2", ["description"] = "", ["assignee"] = "none" });
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("descriptionMd").ValueKind);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("assignee").ValueKind);
        await CallAsync(client, "update_work_item", new() { ["key"] = "MCP-2", ["assignee"] = owner.Email.ToUpperInvariant() });

        var moved = await CallAsync(client, "change_status", new() { ["key"] = "MCP-2", ["status"] = "in_progress" });
        Assert.Equal("in_progress", moved.GetProperty("status").GetString());
        var comment = await CallAsync(client, "add_comment", new() { ["key"] = "MCP-2", ["body"] = "Started on it." });
        Assert.Equal(("Started on it.", "Claude"), (comment.GetProperty("bodyMd").GetString(), comment.GetProperty("author").GetProperty("displayName").GetString()));

        var found = await CallAsync(client, "search_work_items", new()
        {
            ["projectKey"] = "MCP",
            ["status"] = new[] { "in_progress" },
            ["assignee"] = new[] { owner.Email },
            ["parentKey"] = "MCP-1",
        });
        Assert.Equal(["MCP-2"], found.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("key").GetString()));
        var mine = await CallAsync(client, "search_work_items", new() { ["projectKey"] = "MCP", ["assignee"] = new[] { "me" } });
        Assert.Equal(0, mine.GetProperty("totalCount").GetInt32());

        var detail = await WaitForAsync(client, "MCP-2", d => d.GetProperty("history").GetProperty("items").GetArrayLength() >= 2);
        Assert.Equal(("Trekky MCP server", owner.Email, "Started on it."), (
            detail.GetProperty("item").GetProperty("title").GetString(),
            detail.GetProperty("item").GetProperty("assignee").GetProperty("email").GetString(),
            detail.GetProperty("comments").GetProperty("items")[0].GetProperty("bodyMd").GetString()));
        Assert.All(detail.GetProperty("history").GetProperty("items").EnumerateArray(),
            e => Assert.Equal(bot.UserId.ToString(), e.GetProperty("actor").GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Get_work_item_stays_small_history_only_when_asked_comments_paged_description_optional()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "BIG");
        await using var client = await ConnectAsync(await CreateBotAsync(owner, "Claude"));
        await CallAsync(client, "create_work_item", new() { ["projectKey"] = "BIG", ["type"] = "task", ["title"] = "Busy", ["description"] = "A long text." });
        for (var i = 1; i <= 21; i++)
        {
            await CallAsync(client, "add_comment", new() { ["key"] = "BIG-1", ["body"] = $"Comment {i}" });
        }

        // ADR-0042: no history unless asked for, comments 20 a page, and the description can be left out.
        var first = await CallAsync(client, "get_work_item", new() { ["key"] = "BIG-1" });
        Assert.False(first.TryGetProperty("history", out _));
        Assert.Equal("A long text.", first.GetProperty("item").GetProperty("descriptionMd").GetString());
        Assert.Equal(20, first.GetProperty("comments").GetProperty("items").GetArrayLength());

        var second = await CallAsync(client, "get_work_item", new()
        {
            ["key"] = "BIG-1",
            ["includeDescription"] = false,
            ["commentsCursor"] = first.GetProperty("comments").GetProperty("nextCursor").GetString(),
        });
        Assert.False(second.GetProperty("item").TryGetProperty("descriptionMd", out _));
        Assert.Equal(["Comment 21"], second.GetProperty("comments").GetProperty("items").EnumerateArray().Select(c => c.GetProperty("bodyMd").GetString()));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("comments").GetProperty("nextCursor").ValueKind);

        // The outbox delivers the 22 events one by one; a next page exists once at least 21 are in.
        var history = await WaitForAsync(client, "BIG-1", d => d.GetProperty("history").GetProperty("nextCursor").ValueKind == JsonValueKind.String);
        Assert.Equal(JsonValueKind.String, history.GetProperty("history").GetProperty("nextCursor").ValueKind);
        Assert.Equal(20, history.GetProperty("history").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Docs_are_found_and_read_in_slices_with_the_work_items_linked_to_them()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var projectId = await LinkedDocsProjectAsync(owner, "DOCS", new Dictionary<string, string?>
        {
            ["docs/README.md"] = "# Handbook\n\nStart here.\n",
            ["docs/guide/setup.md"] = "# Setting up\n\nRun Docker Compose to start Postgres.\n",
            ["docs/guide/deploy.md"] = "# Deploying\n\nBehind Tailscale Funnel.\n",
        });
        var item = await SendAsync(owner, HttpMethod.Post, $"/api/v1/projects/{projectId}/work-items", JsonContent.Create(new { type = "task", title = "Setup guide" }));
        var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var link = await SendAsync(owner, HttpMethod.Post, $"/api/v1/work-items/{itemId}/doc-links", JsonContent.Create(new { path = "guide/setup.md" }));
        Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        await using var client = await ConnectAsync(await CreateBotAsync(owner, "Claude", "viewer"));

        var first = await CallAsync(client, "find_docs", new() { ["projectKey"] = "docs", ["folder"] = "guide/", ["limit"] = 1 });
        Assert.Equal(2, first.GetProperty("totalCount").GetInt32());
        Assert.False(first.GetProperty("truncated").GetBoolean());
        Assert.False(first.GetProperty("folderMissing").GetBoolean());
        Assert.Equal(["guide/deploy.md"], first.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("path").GetString()));
        var second = await CallAsync(client, "find_docs", new() { ["projectKey"] = "DOCS", ["folder"] = "guide/", ["limit"] = 1, ["cursor"] = first.GetProperty("nextCursor").GetString() });
        Assert.Equal(["Setting up"], second.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("title").GetString()));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);

        var hits = await CallAsync(client, "find_docs", new() { ["projectKey"] = "DOCS", ["query"] = "dock comp" });
        Assert.Equal(["guide/setup.md"], hits.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("path").GetString()));

        var slice = await CallAsync(client, "read_doc", new() { ["projectKey"] = "DOCS", ["path"] = "guide/setup.md", ["offset"] = 2, ["maxChars"] = 10 });
        var doc = slice.GetProperty("doc");
        Assert.Equal(("Setting up", "Setting up", 12), (doc.GetProperty("title").GetString(), doc.GetProperty("content").GetString(), doc.GetProperty("nextOffset").GetInt32()));
        Assert.Equal(["DOCS-1"], slice.GetProperty("linkedWorkItems").EnumerateArray().Select(i => i.GetProperty("key").GetString()));
        Assert.False(slice.GetProperty("moreLinkedWorkItems").GetBoolean());
        var unlinked = await CallAsync(client, "read_doc", new() { ["projectKey"] = "DOCS", ["path"] = "README.md", ["includeLinkedItems"] = false });
        Assert.Equal(JsonValueKind.Null, unlinked.GetProperty("doc").GetProperty("nextOffset").ValueKind);
        Assert.False(unlinked.TryGetProperty("linkedWorkItems", out _));

        var detail = await CallAsync(client, "get_work_item", new() { ["key"] = "DOCS-1" });
        var docs = detail.GetProperty("docs").GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([("guide/setup.md", "ok")], docs.Select(d => (d.GetProperty("path").GetString(), d.GetProperty("state").GetString())));
        Assert.False((await CallAsync(client, "get_work_item", new() { ["key"] = "DOCS-1", ["includeDocs"] = false })).TryGetProperty("docs", out _));

        Assert.Contains("404", await CallForErrorAsync(client, "read_doc", new() { ["projectKey"] = "DOCS", ["path"] = "guide/nothing.md" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bots_of_two_organizations_called_in_turn_each_see_only_their_own_work()
    {
        using var first = await AuthFlow.SignedUpUserAsync(factory);
        using var second = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(first, "ONE");
        await CreateProjectAsync(second, "TWO");
        await using var one = await ConnectAsync(await CreateBotAsync(first, "One"));
        await using var two = await ConnectAsync(await CreateBotAsync(second, "Two"));

        for (var round = 0; round < 2; round++)
        {
            Assert.Equal(["ONE"], (await CallAsync(one, "list_projects")).GetProperty("items").EnumerateArray().Select(p => p.GetProperty("key").GetString()));
            Assert.Equal(["TWO"], (await CallAsync(two, "list_projects")).GetProperty("items").EnumerateArray().Select(p => p.GetProperty("key").GetString()));
        }

        Assert.StartsWith("Trekky answered 404: Project not found.",
            await CallForErrorAsync(one, "search_work_items", new() { ["projectKey"] = "TWO" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workflow_and_input_problems_come_back_as_readable_tool_errors()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "ERR");
        await using var client = await ConnectAsync(await CreateBotAsync(owner, "Claude"));
        await CallAsync(client, "create_work_item", new() { ["projectKey"] = "ERR", ["type"] = "task", ["title"] = "Workflow" });

        var skip = await CallForErrorAsync(client, "change_status", new() { ["key"] = "ERR-1", ["status"] = "done" });
        Assert.StartsWith("Trekky answered 422: Status change not allowed.", skip, StringComparison.Ordinal);
        Assert.EndsWith("Allowed next statuses: in_progress.", skip, StringComparison.Ordinal);

        var badType = await CallForErrorAsync(client, "create_work_item", new() { ["projectKey"] = "ERR", ["type"] = "saga", ["title"] = "x" });
        Assert.StartsWith("Trekky answered 400:", badType, StringComparison.Ordinal);
        Assert.Contains("type:", badType, StringComparison.Ordinal);

        Assert.StartsWith("Trekky answered 404: Work item not found.",
            await CallForErrorAsync(client, "get_work_item", new() { ["key"] = "ERR-99" }), StringComparison.Ordinal);
        Assert.StartsWith("Trekky answered 404: Project not found.",
            await CallForErrorAsync(client, "search_work_items", new() { ["projectKey"] = "NOPE" }), StringComparison.Ordinal);
        Assert.StartsWith("No member of this organization is \"Nobody Here\". Members: ",
            await CallForErrorAsync(client, "update_work_item", new() { ["key"] = "ERR-1", ["assignee"] = "Nobody Here" }), StringComparison.Ordinal);
        Assert.Equal("\"..\" is not a work item key (like TREK-42).",
            await CallForErrorAsync(client, "get_work_item", new() { ["key"] = ".." }));
        Assert.Equal("\"ERR/1\" is not a project key (like TREK).",
            await CallForErrorAsync(client, "search_work_items", new() { ["projectKey"] = "ERR/1" }));
        Assert.StartsWith("Nothing to change",
            await CallForErrorAsync(client, "update_work_item", new() { ["key"] = "ERR-1" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_viewer_bot_reads_but_every_write_is_a_readable_403_tool_error()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "VIEW");
        await using (var member = await ConnectAsync(await CreateBotAsync(owner, "Writer")))
        {
            await CallAsync(member, "create_work_item", new() { ["projectKey"] = "VIEW", ["type"] = "task", ["title"] = "Read me" });
        }

        await using var viewer = await ConnectAsync(await CreateBotAsync(owner, "Reader", "viewer"));

        Assert.Equal("Read me", (await CallAsync(viewer, "get_work_item", new() { ["key"] = "VIEW-1" })).GetProperty("item").GetProperty("title").GetString());
        foreach (var (tool, arguments) in new (string, Dictionary<string, object?>)[]
                 {
                     ("create_work_item", new() { ["projectKey"] = "VIEW", ["type"] = "task", ["title"] = "No" }),
                     ("update_work_item", new() { ["key"] = "VIEW-1", ["title"] = "No" }),
                     ("change_status", new() { ["key"] = "VIEW-1", ["status"] = "in_progress" }),
                     ("add_comment", new() { ["key"] = "VIEW-1", ["body"] = "No" }),
                 })
        {
            Assert.StartsWith("Trekky answered 403: not allowed.", await CallForErrorAsync(viewer, tool, arguments), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task After_the_bots_role_changes_its_next_call_gets_a_new_token_and_the_new_roles_answer()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "ROLE");
        var bot = await CreateBotAsync(owner, "Claude");
        await using var client = await ConnectAsync(bot);
        await CallAsync(client, "create_work_item", new() { ["projectKey"] = "ROLE", ["type"] = "task", ["title"] = "As a member" });

        // Changing the role revokes the bot's tokens (ADR-0034); its client id and secret stay valid.
        var members = await (await SendAsync(owner, HttpMethod.Get, "/api/v1/members")).Content.ReadFromJsonAsync<JsonElement>();
        var member = members.GetProperty("items").EnumerateArray().Single(m => m.GetProperty("user").GetProperty("id").GetGuid() == bot.UserId);
        var change = AuthFlow.WithBearer(HttpMethod.Patch, $"/api/v1/members/{bot.UserId}", owner.Tokens.AccessToken);
        change.Content = JsonContent.Create(new { role = "viewer" });
        change.Headers.TryAddWithoutValidation("If-Match", member.GetProperty("etag").GetString());
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.SendAsync(change)).StatusCode);

        Assert.StartsWith("Trekky answered 403: not allowed.",
            await CallForErrorAsync(client, "create_work_item", new() { ["projectKey"] = "ROLE", ["type"] = "task", ["title"] = "As a viewer" }),
            StringComparison.Ordinal);
        Assert.Equal("As a member", (await CallAsync(client, "get_work_item", new() { ["key"] = "ROLE-1" })).GetProperty("item").GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_person_uses_the_tools_with_their_own_access_token()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "MINE");
        await using var client = await _mcp.ConnectAsync(new("Bearer", owner.Tokens.AccessToken));

        var created = await CallAsync(client, "create_work_item", new() { ["projectKey"] = "MINE", ["type"] = "bug", ["title"] = "Mine" });

        Assert.Equal(owner.Email, created.GetProperty("createdBy").GetProperty("email").GetString());
    }

    [Fact]
    public async Task The_assistant_acts_as_the_signed_in_user_and_history_says_via_assistant()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "ASST");
        var desktop = await AuthFlow.GetTokensAsync(owner.Client, AuthFlow.Desktop);
        var assistant = await AuthFlow.AssistantTokenAsync(owner.Client, desktop.AccessToken);
        await using var client = await _mcp.ConnectAsync(new("Bearer", assistant));

        var created = await CallAsync(client, "create_work_item", new() { ["projectKey"] = "ASST", ["type"] = "bug", ["title"] = "Found by the assistant" });
        Assert.Equal(owner.Email, created.GetProperty("createdBy").GetProperty("email").GetString());

        // The workflow answers as it does in the UI: To Do cannot go straight to Done.
        Assert.StartsWith("Trekky answered 422:",
            await CallForErrorAsync(client, "change_status", new() { ["key"] = "ASST-1", ["status"] = "done" }), StringComparison.Ordinal);

        var detail = await WaitForAsync(client, "ASST-1", d => d.GetProperty("history").GetProperty("items").GetArrayLength() >= 1);
        var actor = detail.GetProperty("history").GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("eventType").GetString() == "WorkItemCreated").GetProperty("actor");
        Assert.Equal("user", actor.GetProperty("type").GetString());
        Assert.Equal("assistant", actor.GetProperty("via").GetString());
    }

    [Fact]
    public async Task A_viewers_assistant_reads_but_its_writes_are_readable_403_tool_errors()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "AVW");
        await using (var member = await _mcp.ConnectAsync(new("Bearer", owner.Tokens.AccessToken)))
        {
            await CallAsync(member, "create_work_item", new() { ["projectKey"] = "AVW", ["type"] = "task", ["title"] = "Read me" });
        }

        using var viewer = await AuthFlow.JoinAsync(factory, owner, "viewer");
        var desktop = await AuthFlow.GetTokensAsync(viewer.Client, AuthFlow.Desktop);
        await using var client = await _mcp.ConnectAsync(new("Bearer", await AuthFlow.AssistantTokenAsync(viewer.Client, desktop.AccessToken)));

        Assert.Equal("Read me", (await CallAsync(client, "get_work_item", new() { ["key"] = "AVW-1" })).GetProperty("item").GetProperty("title").GetString());
        Assert.StartsWith("Trekky answered 403: not allowed.",
            await CallForErrorAsync(client, "create_work_item", new() { ["projectKey"] = "AVW", ["type"] = "task", ["title"] = "No" }),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_bearer_token_makes_at_most_ten_writes_and_a_bot_is_not_limited()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "CAP");
        var desktop = await AuthFlow.GetTokensAsync(owner.Client, AuthFlow.Desktop);
        await using var turn = await _mcp.ConnectAsync(new("Bearer", await AuthFlow.AssistantTokenAsync(owner.Client, desktop.AccessToken)));

        for (var i = 1; i <= 10; i++)
        {
            await CallAsync(turn, "create_work_item", new() { ["projectKey"] = "CAP", ["type"] = "task", ["title"] = $"Item {i}" });
        }

        Assert.StartsWith("This turn already tried 10 changes",
            await CallForErrorAsync(turn, "add_comment", new() { ["key"] = "CAP-1", ["body"] = "One too many" }), StringComparison.Ordinal);
        // Reads still work, and the next turn's token starts afresh.
        Assert.Equal("Item 1", (await CallAsync(turn, "get_work_item", new() { ["key"] = "CAP-1" })).GetProperty("item").GetProperty("title").GetString());
        await using var next = await _mcp.ConnectAsync(new("Bearer", await AuthFlow.AssistantTokenAsync(owner.Client, desktop.AccessToken)));
        await CallAsync(next, "add_comment", new() { ["key"] = "CAP-1", ["body"] = "Next turn" });

        await using var bot = await ConnectAsync(await CreateBotAsync(owner, "Busy"));
        for (var i = 1; i <= 11; i++)
        {
            await CallAsync(bot, "add_comment", new() { ["key"] = "CAP-2", ["body"] = $"Bot {i}" });
        }
    }

    [Fact]
    public async Task After_the_bots_secret_is_rotated_the_old_secret_stops_working_at_once()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        await CreateProjectAsync(owner, "ROT");
        var bot = await CreateBotAsync(owner, "Claude");
        await using var client = await ConnectAsync(bot);
        await CallAsync(client, "list_projects");

        var rotated = await SendAsync(owner, HttpMethod.Post, $"/api/v1/bots/{bot.UserId}/secret");
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var newSecret = (await rotated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("clientSecret").GetString()!;

        // The cached token was revoked with the old secret: the API refuses it and the server forgets it.
        Assert.StartsWith("Trekky answered 401: the credentials are no longer accepted",
            await CallForErrorAsync(client, "list_projects"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await PostInitializeAsync(new("Basic", TrekkyMcpFactory.Basic(bot.ClientId, bot.Secret)))).StatusCode);
        await using var renewed = await ConnectAsync(bot with { Secret = newSecret });
        await CallAsync(renewed, "list_projects");
    }

    private Task<McpClient> ConnectAsync(Bot bot)
        => _mcp.ConnectAsync(new AuthenticationHeaderValue("Basic", TrekkyMcpFactory.Basic(bot.ClientId, bot.Secret)));

    private static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?>? arguments = null)
    {
        var result = await client.CallToolAsync(tool, arguments ?? []);
        var text = Text(result);
        Assert.False(result.IsError == true, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string> CallForErrorAsync(McpClient client, string tool, Dictionary<string, object?>? arguments = null)
    {
        var result = await client.CallToolAsync(tool, arguments ?? []);
        var text = Text(result);
        Assert.True(result.IsError, text);
        // The SDK puts "An error occurred invoking '<tool>': " before the message the tool gave.
        var prefix = $"An error occurred invoking '{tool}': ";
        Assert.StartsWith(prefix, text, StringComparison.Ordinal);
        return text[prefix.Length..];
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    /// <summary>The item through get_work_item with its history, once the history has caught up through the outbox.</summary>
    private static async Task<JsonElement> WaitForAsync(McpClient client, string key, Func<JsonElement, bool> ready)
    {
        for (var attempt = 0; ; attempt++)
        {
            var detail = await CallAsync(client, "get_work_item", new() { ["key"] = key, ["includeHistory"] = true });
            if (ready(detail) || attempt == 50)
            {
                return detail;
            }

            await Task.Delay(100);
        }
    }

    private async Task<HttpResponseMessage> PostInitializeAsync(AuthenticationHeaderValue? authorization, string? origin = null, string? host = null)
    {
        using var http = _mcp.CreateClient(new() { BaseAddress = TrekkyMcpFactory.Origin });
        using var request = new HttpRequestMessage(HttpMethod.Post, TrekkyMcpFactory.Endpoint)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Authorization = authorization;
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (host is not null)
        {
            request.Headers.Host = host;
        }

        return await http.SendAsync(request);
    }

    private static async Task<Bot> CreateBotAsync(SignedUpUser owner, string displayName, string? role = null)
    {
        var response = await SendAsync(owner, HttpMethod.Post, "/api/v1/bots", JsonContent.Create(new { displayName, role }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new Bot(
            created.GetProperty("member").GetProperty("user").GetProperty("id").GetGuid(),
            created.GetProperty("credentials").GetProperty("clientId").GetString()!,
            created.GetProperty("credentials").GetProperty("clientSecret").GetString()!);
    }

    /// <summary>A project linked to a new fake GitHub repository holding <paramref name="files"/>.</summary>
    private async Task<Guid> LinkedDocsProjectAsync(SignedUpUser owner, string key, IReadOnlyDictionary<string, string?> files)
    {
        var repository = $"acme/handbook-{factory.GitHub.NextId()}";
        factory.GitHub.CommitFiles(repository, "dev", "Initial docs", files);
        var installationId = factory.GitHub.AddInstallation(
            $"acct-{factory.GitHub.NextId()}", "Organization", new FakeRepository(factory.GitHub.NextId(), repository, false, ["dev"], [], []));
        var connect = await SendAsync(owner, HttpMethod.Post, "/api/v1/github/installations",
            JsonContent.Create(new { code = factory.GitHub.CodeFor($"user-{installationId}", installationId), installationId }));
        Assert.Equal(HttpStatusCode.Created, connect.StatusCode);
        var connectionId = (await connect.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var created = await SendAsync(owner, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = $"Project {key}", key }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var projectId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var link = await SendAsync(owner, HttpMethod.Put, $"/api/v1/projects/{projectId}/github",
            JsonContent.Create(new { installationId = connectionId, repository }));
        Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        return projectId;
    }

    private static async Task CreateProjectAsync(SignedUpUser owner, string key)
    {
        var response = await SendAsync(owner, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = $"Project {key}", key }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static Task<HttpResponseMessage> SendAsync(SignedUpUser user, HttpMethod method, string path, HttpContent? content = null)
    {
        var request = AuthFlow.WithBearer(method, path, user.Tokens.AccessToken);
        request.Content = content;
        return user.Client.SendAsync(request);
    }

    private sealed record Bot(Guid UserId, string ClientId, string Secret);
}
