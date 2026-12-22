using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-76: members draft edits of a project's docs and submit them as pull requests opened by the Trekky app, with a
/// conflict check on the doc's blob SHA and the pull request's state read back from GitHub (ADR-0035).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed partial class DocEditEndpointsTests(TrekkyApiFactory factory)
{
    private const string Setup = "# Setting up\n\nRun Docker Compose.\n";

    private static readonly Dictionary<string, string?> Handbook = new()
    {
        ["docs/README.md"] = "# Handbook\n",
        ["docs/guide/setup.md"] = Setup,
    };

    private FakeGitHub GitHub => factory.GitHub;

    [Fact]
    public async Task A_member_drafts_an_edit_and_submits_it_as_a_pull_request_from_a_new_branch()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        using var member = await JoinAsync(owner, "member");
        var me = (await GetAsync<MeBody>(member, "/api/v1/me")).User;

        var created = await CreateDraftAsync(member, docs.ProjectId, "guide/setup.md", Setup, ShaOf(Setup));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<DraftBody>())!;
        var saved = await SaveDraftAsync(member, docs.ProjectId, draft.Id, Setup + "\nThen run the API.\n", ShaOf(Setup), created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var submitted = await SubmitAsync(member, docs.ProjectId, draft.Id, "Explain how to run the API\n\nNew readers kept asking.");

        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var answer = (await submitted.Content.ReadFromJsonAsync<SubmittedBody>())!;
        Assert.False(answer.DraftKept);
        var pullRequest = answer.PullRequest;
        var opened = Assert.Single(GitHub.PullRequests(docs.Repository));
        Assert.Equal(opened.Number, pullRequest.Number);
        Assert.Equal("open", pullRequest.Status);
        Assert.Equal("dev", opened.Base);
        Assert.Matches(@"\Adocs/setup-[0-9a-f]{6}\z", opened.Head);
        Assert.Equal(opened.Head, pullRequest.Branch);
        Assert.Equal("Explain how to run the API", opened.Title);
        Assert.StartsWith("Explain how to run the API\n\nNew readers kept asking.", opened.Body, StringComparison.Ordinal);
        Assert.Contains("(http://localhost:5173/DOC/docs/guide/setup.md)", opened.Body, StringComparison.Ordinal);

        // Only the edited file changed, committed by the app with the user as co-author; dev is untouched.
        var commit = GitHub.HeadCommit(docs.Repository, opened.Head)!.Value;
        Assert.Equal("trekky[bot]", commit.Author);
        Assert.EndsWith($"\n\nCo-authored-by: {me.DisplayName} <{me.Email}>", commit.Message, StringComparison.Ordinal);
        Assert.Equal(Setup + "\nThen run the API.\n", commit.Files["docs/guide/setup.md"]);
        Assert.Equal("# Handbook\n", commit.Files["docs/README.md"]);
        Assert.Equal(Setup, GitHub.HeadCommit(docs.Repository, "dev")!.Value.Files["docs/guide/setup.md"]);

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(member, HttpMethod.Get, DraftPath(docs.ProjectId, draft.Id))).StatusCode);
        Assert.Equal(["DocDraftSaved", "DocDraftSaved", "DocEditSubmitted"], await OutboxEventsAsync(docs.ProjectId, "Doc"));
    }

    [Fact]
    public async Task A_new_doc_is_committed_as_a_new_file()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);

        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/deploy.md", "# Deploying\n", baseBlobSha: null);
        var submitted = await SubmitAsync(owner, docs.ProjectId, draft.Id, "Add a deploy guide");

        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var opened = Assert.Single(GitHub.PullRequests(docs.Repository));
        Assert.StartsWith("docs/deploy-", opened.Head, StringComparison.Ordinal);
        Assert.Equal("# Deploying\n", GitHub.HeadCommit(docs.Repository, opened.Head)!.Value.Files["docs/guide/deploy.md"]);
    }

    [Fact]
    public async Task A_doc_changed_on_GitHub_since_the_draft_began_is_a_conflict_until_the_draft_is_merged()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "Mine.\n", ShaOf(Setup));
        const string theirs = "# Setting up\n\nRun Docker Compose, then seed the database.\n";
        GitHub.CommitFiles(docs.Repository, "dev", "Someone else's edit", new Dictionary<string, string?> { ["docs/guide/setup.md"] = theirs });

        var conflict = await SubmitAsync(owner, docs.ProjectId, draft.Id, "My edit");

        var problem = await AssertProblemAsync(conflict, HttpStatusCode.Conflict);
        Assert.Equal("docChanged", problem.Extensions["reason"].GetString());
        Assert.Equal(ShaOf(theirs), problem.Extensions["currentBlobSha"].GetString());
        Assert.Equal(theirs, problem.Extensions["currentContent"].GetString());
        Assert.Empty(GitHub.PullRequests(docs.Repository));

        // Merged by the user, and saved on top of their version: now it goes through.
        var current = await SendAsync(owner, HttpMethod.Get, DraftPath(docs.ProjectId, draft.Id));
        var merged = await SaveDraftAsync(owner, docs.ProjectId, draft.Id, theirs + "Mine.\n", ShaOf(theirs), current.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, merged.StatusCode);
        var submitted = await SubmitAsync(owner, docs.ProjectId, draft.Id, "My edit");

        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var opened = Assert.Single(GitHub.PullRequests(docs.Repository));
        Assert.Equal(theirs + "Mine.\n", GitHub.HeadCommit(docs.Repository, opened.Head)!.Value.Files["docs/guide/setup.md"]);
    }

    [Fact]
    public async Task A_new_doc_someone_created_meanwhile_is_a_conflict_with_their_version()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/faq.md", "# FAQ\n", baseBlobSha: null);
        GitHub.CommitFiles(docs.Repository, "dev", "Their FAQ", new Dictionary<string, string?> { ["docs/guide/faq.md"] = "# Their FAQ\n" });

        var problem = await AssertProblemAsync(await SubmitAsync(owner, docs.ProjectId, draft.Id, "Add a FAQ"), HttpStatusCode.Conflict);

        Assert.Equal("# Their FAQ\n", problem.Extensions["currentContent"].GetString());
    }

    [Fact]
    public async Task A_draft_the_same_as_the_doc_has_nothing_to_submit_and_a_summary_is_required()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup, ShaOf(Setup));

        await AssertProblemAsync(await SubmitAsync(owner, docs.ProjectId, draft.Id, "Nothing"), HttpStatusCode.UnprocessableEntity);
        var noSummary = await AssertProblemAsync(await SubmitAsync(owner, docs.ProjectId, draft.Id, "   "), HttpStatusCode.BadRequest);

        Assert.Equal(["summary"], noSummary.Errors!.Keys);
        Assert.Empty(GitHub.PullRequests(docs.Repository));
    }

    [Fact]
    public async Task A_file_written_with_CRLF_keeps_its_line_endings()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        const string windows = "# Setting up\r\n\r\nRun Docker Compose.\r\n";
        var docs = await LinkedDocsAsync(owner, new Dictionary<string, string?> { ["docs/guide/setup.md"] = windows });
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", "# Setting up\n\nRun Docker Compose.\nAnd more.\n", ShaOf(windows));

        Assert.Equal(HttpStatusCode.Created, (await SubmitAsync(owner, docs.ProjectId, draft.Id, "More")).StatusCode);

        var opened = Assert.Single(GitHub.PullRequests(docs.Repository));
        Assert.Equal("# Setting up\r\n\r\nRun Docker Compose.\r\nAnd more.\r\n", GitHub.HeadCommit(docs.Repository, opened.Head)!.Value.Files["docs/guide/setup.md"]);
    }

    [Fact]
    public async Task Saving_a_draft_needs_its_current_etag_and_a_second_draft_of_the_same_doc_points_to_the_first()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var created = await CreateDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "1\n", ShaOf(Setup));
        var draft = (await created.Content.ReadFromJsonAsync<DraftBody>())!;
        var etag = created.Headers.ETag!.ToString();

        await AssertProblemAsync(await SaveDraftAsync(owner, docs.ProjectId, draft.Id, Setup + "2\n", ShaOf(Setup), ifMatch: null), (HttpStatusCode)428);
        Assert.Equal(HttpStatusCode.OK, (await SaveDraftAsync(owner, docs.ProjectId, draft.Id, Setup + "2\n", ShaOf(Setup), etag)).StatusCode);
        var stale = await SaveDraftAsync(owner, docs.ProjectId, draft.Id, Setup + "3\n", ShaOf(Setup), etag);
        await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed);
        Assert.NotNull(stale.Headers.ETag);

        var again = await AssertProblemAsync(await CreateDraftAsync(owner, docs.ProjectId, "guide/setup.md", "x", ShaOf(Setup)), HttpStatusCode.Conflict);
        Assert.Equal(draft.Id, again.Extensions["draftId"].GetGuid());
        var list = await GetAsync<DraftListBody>(owner, $"/api/v1/projects/{docs.ProjectId}/docs/drafts");
        Assert.Equal(draft.Id, Assert.Single(list.Items).Id);
        Assert.Equal(Setup + "2\n", (await GetAsync<DraftBody>(owner, DraftPath(docs.ProjectId, draft.Id))).Content);
    }

    [Fact]
    public async Task Discarding_a_draft_deletes_it_and_is_recorded()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, DraftPath(docs.ProjectId, draft.Id))).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(owner, HttpMethod.Delete, DraftPath(docs.ProjectId, draft.Id))).StatusCode);
        Assert.Empty((await GetAsync<DraftListBody>(owner, $"/api/v1/projects/{docs.ProjectId}/docs/drafts")).Items);
        Assert.Equal(["DocDraftSaved", "DocDraftDiscarded"], await OutboxEventsAsync(docs.ProjectId, "Doc"));
    }

    [Theory]
    [InlineData("../README.md")]
    [InlineData("guide/notes.txt")]
    [InlineData("")]
    public async Task A_draft_path_must_be_a_Markdown_file_inside_the_docs_folder(string path)
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);

        var problem = await AssertProblemAsync(await CreateDraftAsync(owner, docs.ProjectId, path, "x", null), HttpStatusCode.BadRequest);

        Assert.Equal(["path"], problem.Errors!.Keys);
    }

    [Fact]
    public async Task Drafts_are_private_to_their_author_and_viewers_cannot_edit()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));
        using var member = await JoinAsync(owner, "member");
        using var viewer = await JoinAsync(owner, "viewer");

        Assert.Empty((await GetAsync<DraftListBody>(member, $"/api/v1/projects/{docs.ProjectId}/docs/drafts")).Items);
        await AssertProblemAsync(await SendAsync(member, HttpMethod.Get, DraftPath(docs.ProjectId, draft.Id)), HttpStatusCode.NotFound);
        await AssertProblemAsync(await SaveDraftAsync(member, docs.ProjectId, draft.Id, "x", ShaOf(Setup), "*"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await SubmitAsync(member, docs.ProjectId, draft.Id, "Theirs"), HttpStatusCode.NotFound);
        await AssertProblemAsync(await SendAsync(member, HttpMethod.Delete, DraftPath(docs.ProjectId, draft.Id)), HttpStatusCode.NotFound);

        foreach (var response in new[]
        {
            await SendAsync(viewer, HttpMethod.Get, $"/api/v1/projects/{docs.ProjectId}/docs/drafts"),
            await CreateDraftAsync(viewer, docs.ProjectId, "guide/setup.md", "x", ShaOf(Setup)),
            await SubmitAsync(viewer, docs.ProjectId, draft.Id, "x"),
        })
        {
            await AssertProblemAsync(response, HttpStatusCode.Forbidden);
        }

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(viewer, HttpMethod.Get, PullRequestsPath(docs.ProjectId, "guide/setup.md"))).StatusCode);
    }

    [Fact]
    public async Task The_pull_request_state_is_read_back_from_GitHub_once_it_is_stale()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));
        Assert.Equal(HttpStatusCode.Created, (await SubmitAsync(owner, docs.ProjectId, draft.Id, "Edit")).StatusCode);
        var pull = Assert.Single(GitHub.PullRequests(docs.Repository));

        async Task<PullRequestBody> StatusAsync()
        {
            await AgeStatusesAsync(docs.ProjectId);
            var list = await GetAsync<PullRequestListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"));
            return Assert.Single(list.Items);
        }

        pull.CheckRuns.Add(("in_progress", null));
        var running = await StatusAsync();
        Assert.Equal("checksRunning", running.Status);
        Assert.True(running.ChecksReadable);

        pull.CheckRuns[0] = ("completed", "failure");
        Assert.Equal("checksFailed", (await StatusAsync()).Status);

        pull.CheckRuns[0] = ("completed", "success");
        pull.Reviews.Add(("ada", "CHANGES_REQUESTED", DateTimeOffset.UtcNow.AddMinutes(-2)));
        Assert.Equal("changesRequested", (await StatusAsync()).Status);

        pull.Reviews.Add(("ada", "APPROVED", DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal("approved", (await StatusAsync()).Status);

        GitHub.DenyChecks(docs.Repository);
        pull.Reviews.Clear();
        var noChecks = await StatusAsync();
        Assert.Equal("open", noChecks.Status);
        Assert.False(noChecks.ChecksReadable);

        pull.State = "closed";
        pull.Merged = true;
        Assert.Equal("merged", (await StatusAsync()).Status);
        GitHub.DenyChecks(docs.Repository, denied: false);
    }

    [Fact]
    public async Task A_fresh_state_is_served_without_asking_GitHub()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));
        Assert.Equal(HttpStatusCode.Created, (await SubmitAsync(owner, docs.ProjectId, draft.Id, "Edit")).StatusCode);
        Assert.Single(GitHub.PullRequests(docs.Repository)).State = "closed";

        var list = await GetAsync<PullRequestListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"));

        Assert.Equal("open", Assert.Single(list.Items).Status);
    }

    [Fact]
    public async Task A_draft_saved_while_it_is_being_submitted_is_kept_with_the_later_text()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var created = await CreateDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "First.\n", ShaOf(Setup));
        var draft = (await created.Content.ReadFromJsonAsync<DraftBody>())!;
        var etag = created.Headers.ETag!.ToString();
        HttpStatusCode? savedMidway = null;
        GitHub.OnPullRequestOpening[docs.Repository] = async () =>
        {
            // The claim changed the row, so its ETag moved: save as another window would, after reading it again.
            var current = await SendAsync(owner, HttpMethod.Get, DraftPath(docs.ProjectId, draft.Id));
            savedMidway = (await SaveDraftAsync(owner, docs.ProjectId, draft.Id, Setup + "First.\nSecond.\n", ShaOf(Setup), current.Headers.ETag!.ToString())).StatusCode;
        };

        var submitted = await SubmitAsync(owner, docs.ProjectId, draft.Id, "First");

        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, savedMidway);
        Assert.True((await submitted.Content.ReadFromJsonAsync<SubmittedBody>())!.DraftKept);
        var opened = Assert.Single(GitHub.PullRequests(docs.Repository));
        Assert.Equal(Setup + "First.\n", GitHub.HeadCommit(docs.Repository, opened.Head)!.Value.Files["docs/guide/setup.md"]);
        Assert.Equal(Setup + "First.\nSecond.\n", (await GetAsync<DraftBody>(owner, DraftPath(docs.ProjectId, draft.Id))).Content);
        Assert.Single((await GetAsync<PullRequestListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"))).Items);
        Assert.NotEqual(etag, (await SendAsync(owner, HttpMethod.Get, DraftPath(docs.ProjectId, draft.Id))).Headers.ETag!.ToString());
    }

    [Fact]
    public async Task A_draft_being_submitted_cannot_be_submitted_again_until_the_claim_lapses()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));

        await SetSubmittingAtAsync(draft.Id, "now()");
        var refused = await AssertProblemAsync(await SubmitAsync(owner, docs.ProjectId, draft.Id, "Twice"), HttpStatusCode.Conflict);
        Assert.Equal("submitting", refused.Extensions["reason"].GetString());
        Assert.Empty(GitHub.PullRequests(docs.Repository));

        // A submit cut off midway leaves its claim behind; after two minutes it no longer counts.
        await SetSubmittingAtAsync(draft.Id, "now() - interval '3 minutes'");
        Assert.Equal(HttpStatusCode.Created, (await SubmitAsync(owner, docs.ProjectId, draft.Id, "Again")).StatusCode);
    }

    [Fact]
    public async Task A_commit_GitHub_refuses_for_another_reason_is_a_502_and_the_draft_can_be_submitted_again()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var draft = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));
        GitHub.RefuseWrites(docs.Repository);

        await AssertProblemAsync(await SubmitAsync(owner, docs.ProjectId, draft.Id, "Edit"), HttpStatusCode.BadGateway);

        Assert.Empty(GitHub.PullRequests(docs.Repository));
        Assert.Equal(draft.Id, Assert.Single((await GetAsync<DraftListBody>(owner, $"/api/v1/projects/{docs.ProjectId}/docs/drafts")).Items).Id);
        await SetSubmittingAtAsync(draft.Id, "NULL", expectAlready: true);
    }

    [Fact]
    public async Task Linking_another_docs_folder_drops_the_drafts_and_pull_requests_of_the_old_one()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var submitted = await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));
        Assert.Equal(HttpStatusCode.Created, (await SubmitAsync(owner, docs.ProjectId, submitted.Id, "Edit")).StatusCode);
        await CreatedDraftAsync(owner, docs.ProjectId, "README.md", "# Handbook\nMore.\n", ShaOf("# Handbook\n"));

        var link = await SendAsync(owner, HttpMethod.Get, $"/api/v1/projects/{docs.ProjectId}/github");
        var connection = (await link.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("installationId").GetGuid();
        var relinked = await SendAsync(owner, HttpMethod.Put, $"/api/v1/projects/{docs.ProjectId}/github",
            JsonContent.Create(new { installationId = connection, repository = docs.Repository, docsPath = "docs/guide" }), link.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, relinked.StatusCode);

        Assert.Empty((await GetAsync<DraftListBody>(owner, $"/api/v1/projects/{docs.ProjectId}/docs/drafts")).Items);
        Assert.Empty((await GetAsync<PullRequestListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"))).Items);
        Assert.Equal("DocDraftDiscarded", (await OutboxEventsAsync(docs.ProjectId, "Doc")).Last());
    }

    [Fact]
    public async Task Unlinking_the_project_drops_its_drafts_and_submissions()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        await CreatedDraftAsync(owner, docs.ProjectId, "guide/setup.md", Setup + "x\n", ShaOf(Setup));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(owner, HttpMethod.Delete, $"/api/v1/projects/{docs.ProjectId}/github")).StatusCode);

        Assert.Empty((await GetAsync<DraftListBody>(owner, $"/api/v1/projects/{docs.ProjectId}/docs/drafts")).Items);
        await AssertProblemAsync(await SendAsync(owner, HttpMethod.Get, PullRequestsPath(docs.ProjectId, "guide/setup.md")), HttpStatusCode.NotFound);
    }

    private static string ShaOf(string text) => FakeGitHub.BlobSha(Encoding.UTF8.GetBytes(text));

    private static string DraftPath(Guid projectId, Guid draftId) => $"/api/v1/projects/{projectId}/docs/drafts/{draftId}";

    private static string PullRequestsPath(Guid projectId, string path)
        => $"/api/v1/projects/{projectId}/docs/pull-requests?path={Uri.EscapeDataString(path)}";

    private static Task<HttpResponseMessage> CreateDraftAsync(SignedUpUser user, Guid projectId, string path, string content, string? baseBlobSha)
        => SendAsync(user, HttpMethod.Post, $"/api/v1/projects/{projectId}/docs/drafts", JsonContent.Create(new { path, content, baseBlobSha }));

    private static async Task<DraftBody> CreatedDraftAsync(SignedUpUser user, Guid projectId, string path, string content, string? baseBlobSha)
    {
        var response = await CreateDraftAsync(user, projectId, path, content, baseBlobSha);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DraftBody>())!;
    }

    private static Task<HttpResponseMessage> SaveDraftAsync(
        SignedUpUser user, Guid projectId, Guid draftId, string content, string? baseBlobSha, string? ifMatch)
        => SendAsync(user, HttpMethod.Put, DraftPath(projectId, draftId), JsonContent.Create(new { content, baseBlobSha }), ifMatch);

    private static Task<HttpResponseMessage> SubmitAsync(SignedUpUser user, Guid projectId, Guid draftId, string summary)
        => SendAsync(user, HttpMethod.Post, $"{DraftPath(projectId, draftId)}/submit", JsonContent.Create(new { summary }));

    /// <summary>
    /// A repository with <paramref name="files"/> (by default <see cref="Handbook"/>) committed on <c>dev</c>, reached by
    /// a new installation connected to <paramref name="owner"/>'s organization and linked to a new project DOC.
    /// </summary>
    private async Task<LinkedDocs> LinkedDocsAsync(SignedUpUser owner, IReadOnlyDictionary<string, string?>? files = null)
    {
        var repository = $"acme/edits-{GitHub.NextId()}";
        GitHub.CommitFiles(repository, "dev", "Initial docs", files ?? Handbook);
        var installationId = GitHub.AddInstallation(
            $"acct-{GitHub.NextId()}", "Organization", new FakeRepository(GitHub.NextId(), repository, false, ["dev"], [], []));
        var connect = await SendAsync(owner, HttpMethod.Post, "/api/v1/github/installations",
            JsonContent.Create(new { code = GitHub.CodeFor($"user-{installationId}", installationId), installationId }));
        Assert.Equal(HttpStatusCode.Created, connect.StatusCode);
        var connectionId = (await connect.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var project = await SendAsync(owner, HttpMethod.Post, "/api/v1/projects", JsonContent.Create(new { name = "Docs", key = "DOC" }));
        Assert.Equal(HttpStatusCode.Created, project.StatusCode);
        var projectId = (await project.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var link = await SendAsync(owner, HttpMethod.Put, $"/api/v1/projects/{projectId}/github",
            JsonContent.Create(new { installationId = connectionId, repository }));
        Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        return new LinkedDocs(projectId, repository);
    }

    /// <summary>A new user moved into <paramref name="owner"/>'s organization with <paramref name="role"/>, with fresh tokens.</summary>
    private async Task<SignedUpUser> JoinAsync(SignedUpUser owner, string role)
    {
        var user = await AuthFlow.SignedUpUserAsync(factory, "Left behind");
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

    /// <summary>Sets a draft's submit claim directly (<paramref name="value"/> is SQL); with <paramref name="expectAlready"/>, asserts it already had that value.</summary>
    private async Task SetSubmittingAtAsync(Guid draftId, string value, bool expectAlready = false)
    {
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        if (expectAlready)
        {
            await using var check = new NpgsqlCommand("SELECT submitting_at IS NULL FROM github.doc_drafts WHERE id = @id", connection);
            check.Parameters.AddWithValue("id", draftId);
            Assert.True((bool)(await check.ExecuteScalarAsync())!, "the claim should have been released");
            return;
        }

        await using var command = new NpgsqlCommand($"UPDATE github.doc_drafts SET submitting_at = {value} WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", draftId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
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

    /// <summary>The project's queued github events whose type starts with <paramref name="prefix"/>, in order.</summary>
    private async Task<List<string>> OutboxEventsAsync(Guid projectId, string prefix)
    {
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT event_type FROM github.outbox WHERE envelope -> 'entity' ->> 'id' = @id AND event_type LIKE @prefix ORDER BY id", connection);
        command.Parameters.AddWithValue("id", projectId.ToString());
        command.Parameters.AddWithValue("prefix", prefix + "%");
        var types = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            types.Add(reader.GetString(0));
        }

        return types;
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

    private static async Task<ProblemExtensionsBody> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.True(
            response.StatusCode == status,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} answered {response.StatusCode}, expected {status}: "
            + await response.Content.ReadAsStringAsync());
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return (await response.Content.ReadFromJsonAsync<ProblemExtensionsBody>())!;
    }

    private sealed record LinkedDocs(Guid ProjectId, string Repository);

    private sealed record DraftBody(Guid Id, string Path, string? BaseBlobSha, string Content);

    private sealed record DraftListBody(List<DraftSummaryBody> Items);

    private sealed record DraftSummaryBody(Guid Id, string Path, bool IsNew);

    private sealed record SubmittedBody(PullRequestBody PullRequest, bool DraftKept);

    private sealed record PullRequestBody(Guid Id, string Path, int Number, string HtmlUrl, string Branch, string Status, bool ChecksReadable);

    private sealed record PullRequestListBody(List<PullRequestBody> Items);

    /// <summary>A problem with its extension members, which <see cref="ProblemBody"/> doesn't keep.</summary>
    private sealed class ProblemExtensionsBody
    {
        public string? Title { get; init; }

        public Dictionary<string, string[]>? Errors { get; init; }

        [System.Text.Json.Serialization.JsonExtensionData]
        public Dictionary<string, JsonElement> Extensions { get; init; } = [];
    }
}
