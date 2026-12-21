using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-131: a member renames or moves a doc inside the docs folder through a pull request whose one commit adds the
/// doc at the new path and deletes it at the old one, with the same blob-SHA conflict check as edits.
/// </summary>
public sealed partial class DocEditEndpointsTests
{
    [Fact]
    public async Task A_member_moves_a_doc_with_one_commit_that_adds_it_at_the_new_path_and_deletes_the_old_one()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        using var member = await JoinAsync(owner, "member");
        var me = (await GetAsync<MeBody>(member, "/api/v1/me")).User;

        var response = await MoveAsync(member, docs.ProjectId, "guide/setup.md", "start/install.md", ShaOf(Setup), "Move setup under start\n\nIt is the first thing to read.");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var moved = (await response.Content.ReadFromJsonAsync<MoveBody>())!;
        Assert.Equal("start/install.md", moved.Path);
        Assert.Equal("guide/setup.md", moved.PreviousPath);
        Assert.Equal("open", moved.Status);
        var opened = Assert.Single(GitHub.PullRequests(docs.Repository));
        Assert.Equal(opened.Number, moved.Number);
        Assert.Equal("dev", opened.Base);
        Assert.Matches(@"\Adocs/install-[0-9a-f]{6}\z", opened.Head);
        Assert.Equal("Move setup under start", opened.Title);
        Assert.StartsWith("Move setup under start\n\nIt is the first thing to read.", opened.Body, StringComparison.Ordinal);
        Assert.Contains(@"guide\/setup\.md → [start\/install\.md](http://localhost:5173/DOC/docs/start/install.md)", opened.Body, StringComparison.Ordinal);

        // One commit by the app, on dev's head, that changes exactly the two paths; the text moves as it was.
        var commit = GitHub.HeadCommit(docs.Repository, opened.Head)!.Value;
        Assert.Equal("trekky[bot]", commit.Author);
        Assert.EndsWith($"\n\nCo-authored-by: {me.DisplayName} <{me.Email}>", commit.Message, StringComparison.Ordinal);
        Assert.Equal(Setup, commit.Files["docs/start/install.md"]);
        Assert.False(commit.Files.ContainsKey("docs/guide/setup.md"));
        Assert.Equal("# Handbook\n", commit.Files["docs/README.md"]);
        Assert.Equal(["docs/guide/setup.md", "docs/start/install.md"], GitHub.HeadCommitChanges(docs.Repository, opened.Head)!.Order());
        Assert.Equal(Setup, GitHub.HeadCommit(docs.Repository, "dev")!.Value.Files["docs/guide/setup.md"]);

        // The move is listed on both paths, and recorded.
        foreach (var path in new[] { "guide/setup.md", "start/install.md" })
        {
            var listed = Assert.Single((await GetAsync<MoveListBody>(member, PullRequestsPath(docs.ProjectId, path))).Items);
            Assert.Equal(moved.Id, listed.Id);
            Assert.Equal("guide/setup.md", listed.PreviousPath);
        }

        Assert.Equal(["DocMoveSubmitted"], await OutboxEventsAsync(docs.ProjectId, "DocMove"));
    }

    [Fact]
    public async Task A_doc_changed_or_deleted_since_it_was_opened_is_a_conflict()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        const string theirs = "# Setting up\n\nRun Docker Compose, then the API.\n";
        GitHub.CommitFiles(docs.Repository, "dev", "Their edit", new Dictionary<string, string?> { ["docs/guide/setup.md"] = theirs });

        var changed = await AssertProblemAsync(
            await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename"), HttpStatusCode.Conflict);
        Assert.Equal("docChanged", changed.Extensions["reason"].GetString());
        Assert.Equal(ShaOf(theirs), changed.Extensions["currentBlobSha"].GetString());

        GitHub.CommitFiles(docs.Repository, "dev", "Delete", new Dictionary<string, string?> { ["docs/guide/setup.md"] = null });
        var deleted = await AssertProblemAsync(
            await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(theirs), "Rename"), HttpStatusCode.Conflict);
        Assert.Equal("docChanged", deleted.Extensions["reason"].GetString());
        Assert.Equal(JsonValueKind.Null, deleted.Extensions["currentBlobSha"].ValueKind);

        Assert.Empty(GitHub.PullRequests(docs.Repository));
    }

    [Fact]
    public async Task A_new_path_that_is_taken_by_a_file_or_a_folder_is_refused()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner, new Dictionary<string, string?>(Handbook) { ["docs/guide.md/x.md"] = "# Odd\n" });

        foreach (var taken in new[] { "README.md", "guide.md" })
        {
            var problem = await AssertProblemAsync(
                await MoveAsync(owner, docs.ProjectId, "guide/setup.md", taken, ShaOf(Setup), "Rename"), HttpStatusCode.Conflict);
            Assert.Equal("targetExists", problem.Extensions["reason"].GetString());
        }

        Assert.Empty(GitHub.PullRequests(docs.Repository));
    }

    [Fact]
    public async Task A_new_path_under_a_file_is_refused_as_taken()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);

        var problem = await AssertProblemAsync(
            await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "README.md/setup.md", ShaOf(Setup), "Rename"), HttpStatusCode.Conflict);

        Assert.Equal("targetExists", problem.Extensions["reason"].GetString());
        Assert.Empty(GitHub.PullRequests(docs.Repository));
    }

    [Fact]
    public async Task A_doc_being_moved_cannot_be_moved_again_until_that_move_is_recorded()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);

        // While GitHub opens the first move's pull request, the same move and a move elsewhere are refused at once.
        HttpResponseMessage[] during = [];
        GitHub.OnPullRequestOpening[docs.Repository] = async () => during = await Task.WhenAll(
            MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename"),
            MoveAsync(owner, docs.ProjectId, "guide/setup.md", "start/setup.md", ShaOf(Setup), "Move"));
        var first = await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(2, during.Length);
        foreach (var refused in during)
        {
            Assert.Equal("submitting", (await AssertProblemAsync(refused, HttpStatusCode.Conflict)).Extensions["reason"].GetString());
        }

        // Once recorded, the same move points to its pull request.
        var again = await AssertProblemAsync(
            await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename"), HttpStatusCode.Conflict);
        Assert.Equal("moveOpen", again.Extensions["reason"].GetString());
        Assert.Single(GitHub.PullRequests(docs.Repository));
    }

    [Fact]
    public async Task A_viewer_cannot_move_a_doc()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        using var viewer = await JoinAsync(owner, "viewer");

        var response = await MoveAsync(viewer, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(GitHub.PullRequests(docs.Repository));
    }

    [Fact]
    public async Task The_same_move_twice_points_to_its_open_pull_request_until_that_one_is_closed()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        var first = await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var pull = Assert.Single(GitHub.PullRequests(docs.Repository));

        var again = await AssertProblemAsync(
            await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename"), HttpStatusCode.Conflict);
        Assert.Equal("moveOpen", again.Extensions["reason"].GetString());
        Assert.Equal(pull.Number, again.Extensions["pullRequest"].GetProperty("number").GetInt32());

        // Closed on GitHub: GitHub is asked again before refusing, so the move can be submitted anew.
        pull.State = "closed";
        var retried = await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename");
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(2, GitHub.PullRequests(docs.Repository).Count);
    }

    [Fact]
    public async Task A_move_seen_merged_is_recorded_once_as_DocMoved()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        Assert.Equal(HttpStatusCode.Created, (await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename")).StatusCode);
        var pull = Assert.Single(GitHub.PullRequests(docs.Repository));

        // Still open: no DocMoved.
        await AgeStatusesAsync(docs.ProjectId);
        Assert.Equal("open", Assert.Single((await GetAsync<MoveListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"))).Items).Status);
        Assert.Empty(await OutboxEventsAsync(docs.ProjectId, "DocMoved"));

        pull.State = "closed";
        pull.Merged = true;
        await AgeStatusesAsync(docs.ProjectId);
        Assert.Equal("merged", Assert.Single((await GetAsync<MoveListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/setup.md"))).Items).Status);
        await AgeStatusesAsync(docs.ProjectId);
        Assert.Equal("merged", Assert.Single((await GetAsync<MoveListBody>(owner, PullRequestsPath(docs.ProjectId, "guide/install.md"))).Items).Status);

        Assert.Equal(["DocMoved"], await OutboxEventsAsync(docs.ProjectId, "DocMoved"));
    }

    [Fact]
    public async Task Two_reads_that_see_a_merge_at_once_record_DocMoved_once()
    {
        using var owner = await AuthFlow.SignedUpUserAsync(factory);
        var docs = await LinkedDocsAsync(owner);
        Assert.Equal(HttpStatusCode.Created, (await MoveAsync(owner, docs.ProjectId, "guide/setup.md", "guide/install.md", ShaOf(Setup), "Rename")).StatusCode);
        var pull = Assert.Single(GitHub.PullRequests(docs.Repository));
        pull.State = "closed";
        pull.Merged = true;
        await AgeStatusesAsync(docs.ProjectId);

        var lists = await Task.WhenAll(new[] { "guide/setup.md", "guide/install.md", "guide/setup.md" }
            .Select(path => GetAsync<MoveListBody>(owner, PullRequestsPath(docs.ProjectId, path))));

        Assert.All(lists, list => Assert.Equal("merged", Assert.Single(list.Items).Status));
        Assert.Equal(["DocMoved"], await OutboxEventsAsync(docs.ProjectId, "DocMoved"));
    }

    private static Task<HttpResponseMessage> MoveAsync(
        SignedUpUser user, Guid projectId, string path, string newPath, string? baseBlobSha, string summary)
        => SendAsync(user, HttpMethod.Post, $"/api/v1/projects/{projectId}/docs/moves", JsonContent.Create(new { path, newPath, baseBlobSha, summary }));

    private sealed record MoveBody(Guid Id, string Path, string? PreviousPath, int Number, string Branch, string Status);

    private sealed record MoveListBody(List<MoveBody> Items);
}
