namespace Trekky.Modules.GitHub.Domain;

/// <summary>Where a <see cref="WebhookDelivery"/> stands.</summary>
internal static class WebhookDeliveryStatuses
{
    /// <summary>Stored, waiting for the outbox dispatcher.</summary>
    public const string Pending = "pending";

    /// <summary>Done: a pull request was recorded or an item moved, or nothing needed to change.</summary>
    public const string Processed = "processed";

    /// <summary>Not for Trekky: no key, no linked repository or project, or no such item.</summary>
    public const string Ignored = "ignored";

    /// <summary>Failed <see cref="WebhookDelivery.MaxAttempts"/> times; given up.</summary>
    public const string Failed = "failed";
}
