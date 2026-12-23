namespace Trekky.Modules.GitHub.Domain;

/// <summary>Activity events the GitHub module emits (docs/tech/activity-events.md).</summary>
internal static class GitHubEventTypes
{
    /// <summary>Entity: the installation. Payload: <c>{ "installationId": 123, "account": "acme", "accountType": "Organization" }</c>.</summary>
    public const string GitHubConnected = "GitHubConnected";

    /// <summary>Entity: the installation. Payload: as <see cref="GitHubConnected"/>.</summary>
    public const string GitHubDisconnected = "GitHubDisconnected";

    /// <summary>Entity: the project. Payload: <c>{ "repository": "acme/handbook", "docsPath": "docs/", "branch": "dev" }</c>.</summary>
    public const string ProjectRepositoryLinked = "ProjectRepositoryLinked";

    /// <summary>Entity: the project. Payload: the new settings plus <c>"previous"</c> with the old ones.</summary>
    public const string ProjectRepositoryChanged = "ProjectRepositoryChanged";

    /// <summary>
    /// Entity: the project. Payload: the settings that were removed plus <c>"reason"</c>: <c>"unlinked"</c>, or
    /// <c>"installationDisconnected"</c> when its installation was disconnected.
    /// </summary>
    public const string ProjectRepositoryUnlinked = "ProjectRepositoryUnlinked";

    /// <summary>
    /// Entity: the project. A user created or saved a draft of a doc (TREK-76). Payload:
    /// <c>{ "draftId": "…", "path": "guide/setup.md", "baseBlobSha": "…" | null }</c>; the text stays out of the event.
    /// </summary>
    public const string DocDraftSaved = "DocDraftSaved";

    /// <summary>Entity: the project. A user discarded a draft. Payload: as <see cref="DocDraftSaved"/>.</summary>
    public const string DocDraftDiscarded = "DocDraftDiscarded";

    /// <summary>
    /// Entity: the project. A draft was submitted as a pull request. Payload: <c>{ "draftId", "path", "branch",
    /// "pullRequest": 42, "pullRequestUrl": "https://github.com/…", "summary" }</c>.
    /// </summary>
    public const string DocEditSubmitted = "DocEditSubmitted";

    /// <summary>
    /// Entity: the project. A user submitted a move of a doc as a pull request (TREK-131). Payload: <c>{ "from":
    /// "guide/setup.md", "path": "guide/install.md", "branch", "pullRequest": 42, "pullRequestUrl", "summary" }</c>.
    /// </summary>
    public const string DocMoveSubmitted = "DocMoveSubmitted";

    /// <summary>
    /// Entity: the webhook delivery. GitHub sent a pull request or branch event for a linked repository (TREK-79,
    /// ADR-0045); the outbox dispatcher hands it to the status sync. Payload: <c>{ "event": "pull_request", "action",
    /// "repositoryId", "repository", "branch", "pullRequest": 52 | null, "title", "url", "draft", "merged", "open",
    /// "baseBranch", "updatedAt", "fromFork" }</c> (the pull request fields only for pull request events), never the raw body.
    /// </summary>
    public const string GitHubWebhookReceived = "GitHubWebhookReceived";

    // DocMoved (TREK-131) is named by its public contract, Application.Contracts.DocMovedEvent, which other modules read.
}
