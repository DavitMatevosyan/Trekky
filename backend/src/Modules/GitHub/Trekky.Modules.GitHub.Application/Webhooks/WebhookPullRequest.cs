namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>The pull request a <c>pull_request</c> webhook describes, as far as Trekky reads it.</summary>
/// <param name="Number">Its number in the repository.</param>
/// <param name="Title">Its title.</param>
/// <param name="Url">Its page on GitHub.</param>
/// <param name="Open">Not closed.</param>
/// <param name="Draft">A draft.</param>
/// <param name="Merged">Merged (then also closed).</param>
/// <param name="BaseBranch">The branch it merges into.</param>
/// <param name="UpdatedAt">GitHub's <c>updated_at</c>, to tell an older event from a newer one.</param>
/// <param name="FromFork">
/// Its branch is in another repository (a fork, or a deleted one). Anyone can open such a pull request on a public
/// repository, so its branch and title name no work item Trekky moves (ADR-0045).
/// </param>
internal sealed record WebhookPullRequest(
    int Number,
    string Title,
    string Url,
    bool Open,
    bool Draft,
    bool Merged,
    string BaseBranch,
    DateTimeOffset UpdatedAt,
    bool FromFork);
