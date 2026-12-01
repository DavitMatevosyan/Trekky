using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Trekky.Api.Tests;

/// <summary>
/// The fake GitHub's writes (TREK-76): branches made from a commit, files committed to a branch with GitHub's SHA checks,
/// pull requests with reviews and check runs that tests set, and a switch for an app without the Checks permission.
/// </summary>
public sealed partial class FakeGitHub
{
    private readonly ConcurrentDictionary<string, List<FakePullRequest>> _pullRequests = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _checksDenied = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _refusedWrites = new(StringComparer.OrdinalIgnoreCase);
    private int _nextPullRequest;

    /// <summary>Runs while GitHub opens a pull request on the repository, before it answers: a test's way to act mid-submit.</summary>
    public ConcurrentDictionary<string, Func<Task>> OnPullRequestOpening { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Makes file commits to <paramref name="fullName"/> fail with 422 for a reason other than a changed file.</summary>
    public void RefuseWrites(string fullName) => _refusedWrites[fullName] = true;

    /// <summary>A pull request the API opened, and what tests make of it.</summary>
    public sealed class FakePullRequest
    {
        public required int Number { get; init; }

        public required string Title { get; init; }

        public required string Body { get; init; }

        public required string Head { get; init; }

        public required string Base { get; init; }

        public string State { get; set; } = "open";

        public bool Merged { get; set; }

        public List<(string Reviewer, string State, DateTimeOffset At)> Reviews { get; } = [];

        public List<(string Status, string? Conclusion)> CheckRuns { get; } = [];
    }

    /// <summary>The pull requests opened on <paramref name="fullName"/>, oldest first.</summary>
    public IReadOnlyList<FakePullRequest> PullRequests(string fullName)
    {
        var list = _pullRequests.GetValueOrDefault(fullName) ?? [];
        lock (list)
        {
            return [.. list];
        }
    }

    /// <summary>The newest commit on <paramref name="branch"/>: its message, author and files.</summary>
    public (string Message, string Author, IReadOnlyDictionary<string, string> Files)? HeadCommit(string fullName, string branch)
        => Resolve(fullName, branch) is { } snapshot
            ? (snapshot.Message, snapshot.Author, snapshot.Files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetString(_blobs[f.Value])))
            : null;

    /// <summary>Makes check runs unreadable for <paramref name="fullName"/>, as for an app without the Checks permission.</summary>
    public void DenyChecks(string fullName, bool denied = true)
    {
        if (denied)
        {
            _checksDenied[fullName] = true;
        }
        else
        {
            _checksDenied.TryRemove(fullName, out _);
        }
    }

    private void MapEdits(WebApplication app)
    {
        app.MapPost("/repos/{owner}/{name}/git/refs", async (HttpRequest request, string owner, string name) =>
        {
            using var body = await JsonDocument.ParseAsync(request.Body);
            var reference = body.RootElement.GetProperty("ref").GetString() ?? string.Empty;
            var sha = body.RootElement.GetProperty("sha").GetString() ?? string.Empty;
            return AsContentReader(request, owner, name, () =>
            {
                const string prefix = "refs/heads/";
                if (!reference.StartsWith(prefix, StringComparison.Ordinal) || !_snapshots.TryGetValue(sha, out var snapshot))
                {
                    return Results.Json(new { message = "Invalid request" }, statusCode: 422);
                }

                var history = _histories.GetOrAdd($"{owner}/{name}@{reference[prefix.Length..]}", _ => []);
                lock (history)
                {
                    if (history.Count > 0)
                    {
                        return Results.Json(new { message = "Reference already exists" }, statusCode: 422);
                    }

                    history.Add(snapshot);
                }

                return Results.Json(new { @ref = reference, @object = new { sha } }, statusCode: 201);
            });
        });

        app.MapPut("/repos/{owner}/{name}/contents/{**path}", async (HttpRequest request, string owner, string name, string path) =>
        {
            using var body = await JsonDocument.ParseAsync(request.Body);
            var root = body.RootElement;
            var message = root.GetProperty("message").GetString() ?? string.Empty;
            var content = Convert.FromBase64String(root.GetProperty("content").GetString() ?? string.Empty);
            var branch = root.GetProperty("branch").GetString() ?? string.Empty;
            var replaces = root.TryGetProperty("sha", out var sha) ? sha.GetString() : null;
            return AsContentReader(request, owner, name, () =>
            {
                var fullName = $"{owner}/{name}";
                if (_refusedWrites.ContainsKey(fullName))
                {
                    return Results.Json(new { message = "Invalid request." }, statusCode: 422);
                }

                if (Resolve(fullName, branch) is not { } head)
                {
                    return Results.NotFound();
                }

                var current = head.Files.GetValueOrDefault(path);
                if (current is not null && replaces is null)
                {
                    return Results.Json(new { message = "\"sha\" wasn't supplied." }, statusCode: 422);
                }

                if (current != replaces)
                {
                    return Results.Json(new { message = $"{path} does not match {replaces}" }, statusCode: 409);
                }

                var commit = CommitBytes(fullName, branch, message, new Dictionary<string, byte[]?> { [path] = content }, author: "trekky[bot]");
                return Results.Json(new { content = new { sha = BlobSha(content) }, commit = new { sha = commit } }, statusCode: current is null ? 201 : 200);
            });
        });

        app.MapPost("/repos/{owner}/{name}/pulls", async (HttpRequest request, string owner, string name) =>
        {
            using var body = await JsonDocument.ParseAsync(request.Body);
            if (OnPullRequestOpening.TryRemove($"{owner}/{name}", out var hook))
            {
                await hook();
            }

            var root = body.RootElement;
            return AsContentReader(request, owner, name, () =>
            {
                var fullName = $"{owner}/{name}";
                var pull = new FakePullRequest
                {
                    Number = Interlocked.Increment(ref _nextPullRequest),
                    Title = root.GetProperty("title").GetString() ?? string.Empty,
                    Body = root.GetProperty("body").GetString() ?? string.Empty,
                    Head = root.GetProperty("head").GetString() ?? string.Empty,
                    Base = root.GetProperty("base").GetString() ?? string.Empty,
                };
                if (Resolve(fullName, pull.Head) is null || Resolve(fullName, pull.Base) is null)
                {
                    return Results.Json(new { message = "Validation Failed" }, statusCode: 422);
                }

                var list = _pullRequests.GetOrAdd(fullName, _ => []);
                lock (list)
                {
                    list.Add(pull);
                }

                return Results.Json(new { number = pull.Number, html_url = $"https://github.com/{fullName}/pull/{pull.Number}" }, statusCode: 201);
            });
        });

        app.MapGet("/repos/{owner}/{name}/pulls/{number:int}", (HttpRequest request, string owner, string name, int number)
            => AsContentReader(request, owner, name, () => FindPull($"{owner}/{name}", number) is { } pull
                ? Results.Json(new
                {
                    number = pull.Number,
                    state = pull.State,
                    merged = pull.Merged,
                    merged_at = pull.Merged ? DateTimeOffset.UtcNow : (DateTimeOffset?)null,
                    head = new { sha = Resolve($"{owner}/{name}", pull.Head)?.Sha ?? string.Empty },
                })
                : Results.NotFound()));

        app.MapGet("/repos/{owner}/{name}/pulls/{number:int}/reviews", (HttpRequest request, string owner, string name, int number)
            => AsContentReader(request, owner, name, () => FindPull($"{owner}/{name}", number) is { } pull
                ? Results.Json(pull.Reviews.Select(r => new { user = new { login = r.Reviewer }, state = r.State, submitted_at = r.At }).ToArray())
                : Results.NotFound()));

        app.MapGet("/repos/{owner}/{name}/commits/{sha}/check-runs", (HttpRequest request, string owner, string name, string sha)
            => AsContentReader(request, owner, name, () =>
            {
                var fullName = $"{owner}/{name}";
                if (_checksDenied.ContainsKey(fullName))
                {
                    return Results.Json(new { message = "Resource not accessible by integration" }, statusCode: 403);
                }

                var pull = PullRequests(fullName).LastOrDefault(p => Resolve(fullName, p.Head)?.Sha == sha);
                var runs = pull?.CheckRuns ?? [];
                return Results.Json(new { total_count = runs.Count, check_runs = runs.Select(r => new { status = r.Status, conclusion = r.Conclusion }).ToArray() });
            }));
    }

    private FakePullRequest? FindPull(string fullName, int number) => PullRequests(fullName).FirstOrDefault(p => p.Number == number);
}
