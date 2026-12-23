namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>One webhook delivery from GitHub and what Trekky did with it (TREK-79), for the admin log.</summary>
/// <param name="Id">Trekky's id of the delivery.</param>
/// <param name="DeliveryId">GitHub's delivery id (<c>X-GitHub-Delivery</c>), to find it in the app's delivery list on GitHub.</param>
/// <param name="Event"><c>pull_request</c> or <c>push</c>.</param>
/// <param name="Action">The pull request action, or <c>created</c> for a new branch.</param>
/// <param name="Repository"><c>owner/name</c>.</param>
/// <param name="PullRequest">The pull request's number, for a pull request event.</param>
/// <param name="Branch">The pull request's or pushed branch.</param>
/// <param name="WorkItemKey">The work item key found in it, once processed.</param>
/// <param name="Status"><c>pending</c>, <c>processed</c>, <c>ignored</c> or <c>failed</c>.</param>
/// <param name="Detail">What was done, why it was ignored, or the last error.</param>
/// <param name="Attempts">How often processing failed and was retried.</param>
/// <param name="ReceivedAt">When it arrived.</param>
/// <param name="ProcessedAt">When processing finished.</param>
public sealed record WebhookDeliveryView(
    Guid Id,
    Guid DeliveryId,
    string Event,
    string Action,
    string Repository,
    int? PullRequest,
    string Branch,
    string? WorkItemKey,
    string Status,
    string? Detail,
    int Attempts,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ProcessedAt);
