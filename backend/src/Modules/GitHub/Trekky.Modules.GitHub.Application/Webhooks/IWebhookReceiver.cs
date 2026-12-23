namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>Takes in a webhook whose signature passed (TREK-79, ADR-0046).</summary>
internal interface IWebhookReceiver
{
    /// <summary>
    /// Finds the organization that connected the event's installation, then, as that organization, stores the delivery
    /// and, when its repository is linked to a project, queues it for the status sync through the outbox, in one
    /// transaction. A <paramref name="deliveryId"/> seen before changes nothing, unless that delivery failed: then
    /// GitHub's redelivery queues it again.
    /// </summary>
    Task<WebhookReceiveOutcome> ReceiveAsync(Guid deliveryId, WebhookEvent webhookEvent, CancellationToken cancellationToken);
}
