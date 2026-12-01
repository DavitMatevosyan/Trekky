using System.Text.Json.Nodes;
using Trekky.Modules.GitHub.Domain;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>The activity events about doc drafts and their submission (TREK-76); their entity is the project.</summary>
internal static class DocEditEvents
{
    public static ActivityEnvelope Saved(DocDraft draft, string? projectKey, DateTimeOffset now)
        => Create(GitHubEventTypes.DocDraftSaved, draft, projectKey, now, Draft(draft));

    /// <summary>The user discarded their draft.</summary>
    public static ActivityEnvelope Discarded(DocDraft draft, string? projectKey, DateTimeOffset now)
        => Create(GitHubEventTypes.DocDraftDiscarded, draft, projectKey, now, Draft(draft));

    /// <summary>
    /// The draft was dropped because the project was linked to another repository or docs folder, by
    /// <paramref name="actorId"/>; <c>"reason": "linkChanged"</c>.
    /// </summary>
    public static ActivityEnvelope DroppedWithLink(DocDraft draft, string? projectKey, Guid actorId, DateTimeOffset now)
    {
        var payload = Draft(draft);
        payload["reason"] = LinkChangedReason;
        return Create(GitHubEventTypes.DocDraftDiscarded, draft, projectKey, now, payload, actorId);
    }

    public const string LinkChangedReason = "linkChanged";

    public static ActivityEnvelope Submitted(DocDraft draft, DocSubmission submission, string? projectKey, DateTimeOffset now)
    {
        var payload = Draft(draft);
        payload["branch"] = submission.Branch;
        payload["pullRequest"] = submission.PullRequestNumber;
        payload["pullRequestUrl"] = submission.PullRequestUrl;
        payload["summary"] = submission.Summary;
        return Create(GitHubEventTypes.DocEditSubmitted, draft, projectKey, now, payload);
    }

    private static JsonObject Draft(DocDraft draft)
        => new()
        {
            ["draftId"] = draft.Id.ToString(),
            ["path"] = draft.Path,
            ["baseBlobSha"] = draft.BaseBlobSha,
        };

    private static ActivityEnvelope Create(
        string eventType, DocDraft draft, string? projectKey, DateTimeOffset now, JsonObject payload, Guid? actorId = null)
        => ActivityEnvelope.Create(
            eventType,
            now,
            draft.OrgId,
            EventActor.User(actorId ?? draft.UserId),
            new EventEntity(ProjectRepositoryEvents.ProjectEntityType, draft.ProjectId, projectKey),
            draft.ProjectId,
            payload);
}
