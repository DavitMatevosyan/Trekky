using Trekky.Modules.GitHub.Application.Contracts;

namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>What the webhooks left for people to read (TREK-79): the deliveries and the pull requests of each item.</summary>
internal interface IWebhookLog
{
    /// <summary>The organization's deliveries, newest first, after <paramref name="before"/> when given.</summary>
    Task<WebhookDeliveryPage> ListDeliveriesAsync(Guid? before, int limit, CancellationToken cancellationToken);

    /// <summary>The pull requests that name the item, newest first; <c>null</c> when the item is not the organization's.</summary>
    Task<WorkItemPullRequestList?> ListPullRequestsAsync(Guid workItemId, CancellationToken cancellationToken);
}
