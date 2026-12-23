using System.Globalization;
using System.Text.Json.Nodes;
using Trekky.Modules.GitHub.Domain;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>
/// A GitHub webhook Trekky acts on (TREK-79): a pull request change, or a push that created a branch. Only these fields
/// are kept; the raw body is never stored.
/// </summary>
/// <param name="Event"><see cref="PullRequestEvent"/> or <see cref="PushEvent"/>.</param>
/// <param name="Action">The pull request action, or <see cref="BranchCreatedAction"/> for a push.</param>
/// <param name="InstallationId">GitHub's id of the app installation that sent it.</param>
/// <param name="RepositoryId">GitHub's repository id.</param>
/// <param name="Repository"><c>owner/name</c>.</param>
/// <param name="Branch">The pull request's head branch, or the pushed branch.</param>
/// <param name="PullRequest">The pull request, for <see cref="PullRequestEvent"/>.</param>
internal sealed record WebhookEvent(
    string Event,
    string Action,
    long InstallationId,
    long RepositoryId,
    string Repository,
    string Branch,
    WebhookPullRequest? PullRequest)
{
    public const string PullRequestEvent = "pull_request";

    public const string PushEvent = "push";

    public const string PingEvent = "ping";

    public const string BranchCreatedAction = "created";

    /// <summary>The payload of <see cref="GitHubEventTypes.GitHubWebhookReceived"/>; the installation is left out.</summary>
    public JsonObject ToPayload()
    {
        var payload = new JsonObject
        {
            ["event"] = Event,
            ["action"] = Action,
            ["repositoryId"] = RepositoryId,
            ["repository"] = Repository,
            ["branch"] = Branch,
            ["pullRequest"] = PullRequest?.Number,
        };
        if (PullRequest is { } pr)
        {
            payload["title"] = pr.Title;
            payload["url"] = pr.Url;
            payload["open"] = pr.Open;
            payload["draft"] = pr.Draft;
            payload["merged"] = pr.Merged;
            payload["baseBranch"] = pr.BaseBranch;
            payload["fromFork"] = pr.FromFork;
            payload["updatedAt"] = pr.UpdatedAt.ToString("O", CultureInfo.InvariantCulture);
        }

        return payload;
    }

    /// <summary>
    /// The delivery row id and the event a <see cref="GitHubEventTypes.GitHubWebhookReceived"/> envelope carries, or
    /// <c>null</c> for any other event or a payload of another shape.
    /// </summary>
    public static (Guid DeliveryRowId, WebhookEvent Event)? TryRead(ActivityEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.EventType != GitHubEventTypes.GitHubWebhookReceived)
        {
            return null;
        }

        var p = envelope.Payload;
        try
        {
            if (p["event"]?.GetValue<string>() is not { } eventName
                || p["action"]?.GetValue<string>() is not { } action
                || p["repositoryId"]?.GetValue<long>() is not { } repositoryId
                || p["repository"]?.GetValue<string>() is not { } repository
                || p["branch"]?.GetValue<string>() is not { } branch)
            {
                return null;
            }

            WebhookPullRequest? pullRequest = null;
            if (p["pullRequest"]?.GetValue<int>() is { } number)
            {
                pullRequest = new WebhookPullRequest(
                    number,
                    p["title"]?.GetValue<string>() ?? string.Empty,
                    p["url"]?.GetValue<string>() ?? string.Empty,
                    p["open"]?.GetValue<bool>() ?? false,
                    p["draft"]?.GetValue<bool>() ?? false,
                    p["merged"]?.GetValue<bool>() ?? false,
                    p["baseBranch"]?.GetValue<string>() ?? string.Empty,
                    DateTimeOffset.Parse(p["updatedAt"]?.GetValue<string>() ?? string.Empty, CultureInfo.InvariantCulture),
                    // Missing means a fork: an event that cannot say where its branch is moves nothing.
                    p["fromFork"]?.GetValue<bool>() ?? true);
            }

            return (envelope.Entity.Id, new WebhookEvent(eventName, action, 0, repositoryId, repository, branch, pullRequest));
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
