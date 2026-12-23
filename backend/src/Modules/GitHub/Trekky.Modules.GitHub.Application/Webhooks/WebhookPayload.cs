using System.Globalization;
using System.Text.Json;

namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>
/// Reads the few fields Trekky needs from a GitHub webhook body (TREK-79). Call it only after the signature passed:
/// the body is GitHub's, but its shape is still checked, and anything else is <see cref="WebhookParseOutcome.Malformed"/>.
/// </summary>
internal static class WebhookPayload
{
    /// <summary>
    /// The pull request actions that change what Trekky shows: the item's status (opened, reopened, ready for review,
    /// closed) or the pull request's state and title on the item page (converted to draft, edited).
    /// </summary>
    public static readonly IReadOnlySet<string> PullRequestActions = new HashSet<string>(StringComparer.Ordinal)
    {
        "opened", "reopened", "ready_for_review", "converted_to_draft", "closed", "edited",
    };

    private const string BranchRefPrefix = "refs/heads/";

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 64 };

    public static (WebhookParseOutcome Outcome, WebhookEvent? Event) Read(string eventName, ReadOnlyMemory<byte> body)
    {
        if (eventName == WebhookEvent.PingEvent)
        {
            return (WebhookParseOutcome.Ping, null);
        }

        if (eventName is not (WebhookEvent.PullRequestEvent or WebhookEvent.PushEvent))
        {
            return (WebhookParseOutcome.NotRelevant, null);
        }

        try
        {
            using var document = JsonDocument.Parse(body, Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetLong(root, "installation", "id", out var installationId)
                || !TryGetLong(root, "repository", "id", out var repositoryId)
                || !TryGetString(root, "repository", "full_name", out var repository))
            {
                return (WebhookParseOutcome.Malformed, null);
            }

            return eventName == WebhookEvent.PushEvent
                ? ReadPush(root, installationId, repositoryId, repository)
                : ReadPullRequest(root, installationId, repositoryId, repository);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return (WebhookParseOutcome.Malformed, null);
        }
    }

    private static (WebhookParseOutcome, WebhookEvent?) ReadPush(JsonElement root, long installationId, long repositoryId, string repository)
    {
        if (root.TryGetProperty("ref", out var reference) is false || reference.ValueKind != JsonValueKind.String)
        {
            return (WebhookParseOutcome.Malformed, null);
        }

        // Only a push that created a branch says work started; every later push to it is not news.
        var created = root.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.True;
        var deleted = root.TryGetProperty("deleted", out var d) && d.ValueKind == JsonValueKind.True;
        var name = reference.GetString()!;
        if (!created || deleted || !name.StartsWith(BranchRefPrefix, StringComparison.Ordinal))
        {
            return (WebhookParseOutcome.NotRelevant, null);
        }

        return (WebhookParseOutcome.Event, new WebhookEvent(
            WebhookEvent.PushEvent, WebhookEvent.BranchCreatedAction, installationId, repositoryId, repository,
            name[BranchRefPrefix.Length..], null));
    }

    private static (WebhookParseOutcome, WebhookEvent?) ReadPullRequest(
        JsonElement root, long installationId, long repositoryId, string repository)
    {
        if (!root.TryGetProperty("action", out var actionElement) || actionElement.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("pull_request", out var pr) || pr.ValueKind != JsonValueKind.Object)
        {
            return (WebhookParseOutcome.Malformed, null);
        }

        var action = actionElement.GetString()!;
        if (!PullRequestActions.Contains(action))
        {
            return (WebhookParseOutcome.NotRelevant, null);
        }

        if (!pr.TryGetProperty("number", out var number) || !number.TryGetInt32(out var prNumber) || prNumber <= 0
            || !TryGetString(pr, "head", "ref", out var head)
            || !TryGetString(pr, "base", "ref", out var baseBranch)
            || !pr.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String
            || !pr.TryGetProperty("updated_at", out var updatedAt) || updatedAt.ValueKind != JsonValueKind.String)
        {
            return (WebhookParseOutcome.Malformed, null);
        }

        // The head repository is null when the fork was deleted; either way the branch is not the repository's own.
        var headRepositoryId = pr.TryGetProperty("head", out var headObject) && headObject.TryGetProperty("repo", out var headRepo)
            && headRepo.ValueKind == JsonValueKind.Object && headRepo.TryGetProperty("id", out var headId) && headId.TryGetInt64(out var id)
                ? id
                : (long?)null;
        var fromFork = headRepositoryId != repositoryId;

        var title = pr.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : string.Empty;
        var url = pr.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString()! : string.Empty;
        var pullRequest = new WebhookPullRequest(
            prNumber,
            title,
            url,
            state.GetString() == "open",
            pr.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True,
            pr.TryGetProperty("merged", out var merged) && merged.ValueKind == JsonValueKind.True,
            baseBranch,
            DateTimeOffset.Parse(updatedAt.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
            fromFork);
        return (WebhookParseOutcome.Event, new WebhookEvent(
            WebhookEvent.PullRequestEvent, action, installationId, repositoryId, repository, head, pullRequest));
    }

    private static bool TryGetLong(JsonElement parent, string objectName, string property, out long value)
    {
        value = 0;
        return parent.TryGetProperty(objectName, out var child) && child.ValueKind == JsonValueKind.Object
            && child.TryGetProperty(property, out var element) && element.TryGetInt64(out value) && value > 0;
    }

    private static bool TryGetString(JsonElement parent, string objectName, string property, out string value)
    {
        value = string.Empty;
        if (parent.TryGetProperty(objectName, out var child) && child.ValueKind == JsonValueKind.Object
            && child.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String
            && element.GetString() is { Length: > 0 } text)
        {
            value = text;
            return true;
        }

        return false;
    }
}
