using System.Text.Json.Nodes;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Domain;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>The activity events about doc drafts, their submission (TREK-76) and doc moves (TREK-131); their entity is the project.</summary>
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

    /// <summary>A user submitted a move of a doc as a pull request (TREK-131).</summary>
    public static ActivityEnvelope MoveSubmitted(DocSubmission submission, string? projectKey)
        => ActivityEnvelope.Create(
            GitHubEventTypes.DocMoveSubmitted,
            submission.SubmittedAt,
            submission.OrgId,
            EventActor.User(submission.UserId),
            new EventEntity(ProjectRepositoryEvents.ProjectEntityType, submission.ProjectId, projectKey),
            submission.ProjectId,
            new JsonObject
            {
                ["from"] = submission.PreviousPath,
                ["path"] = submission.Path,
                ["branch"] = submission.Branch,
                ["pullRequest"] = submission.PullRequestNumber,
                ["pullRequestUrl"] = submission.PullRequestUrl,
                ["summary"] = submission.Summary,
            });

    /// <summary>Trekky saw a move's pull request merged (TREK-131): the public <see cref="DocMovedEvent"/>, by the system.</summary>
    public static ActivityEnvelope Moved(DocSubmission submission, string? projectKey, string url, DateTimeOffset now)
        => ActivityEnvelope.Create(
            DocMovedEvent.EventType,
            now,
            submission.OrgId,
            EventActor.System,
            new EventEntity(ProjectRepositoryEvents.ProjectEntityType, submission.ProjectId, projectKey),
            submission.ProjectId,
            new DocMovedEvent(
                submission.ProjectId,
                submission.Id,
                submission.PreviousPath ?? throw new ArgumentException("Only a move is moved.", nameof(submission)),
                submission.Path,
                url,
                submission.PullRequestNumber,
                submission.PullRequestUrl).ToPayload());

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
