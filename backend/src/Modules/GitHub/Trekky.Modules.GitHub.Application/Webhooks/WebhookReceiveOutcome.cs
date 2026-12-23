namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>What <see cref="IWebhookReceiver.ReceiveAsync"/> did with a signed event.</summary>
internal enum WebhookReceiveOutcome
{
    /// <summary>Stored and queued for the status sync, or a failed delivery queued again.</summary>
    Queued,

    /// <summary>Stored as ignored: its repository is not linked to a project of the organization, or it comes from a fork.</summary>
    Ignored,

    /// <summary>GitHub redelivered an event Trekky already has; nothing changed.</summary>
    Duplicate,

    /// <summary>No organization connected the installation that sent it; nothing stored.</summary>
    UnknownInstallation,
}
