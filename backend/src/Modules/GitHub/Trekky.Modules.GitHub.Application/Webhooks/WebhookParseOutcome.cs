namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>What <see cref="WebhookPayload.Read"/> made of a signed webhook body.</summary>
internal enum WebhookParseOutcome
{
    /// <summary>An event Trekky acts on.</summary>
    Event,

    /// <summary>GitHub's test delivery when the webhook is set up.</summary>
    Ping,

    /// <summary>An event or action Trekky does not act on (a push to an existing branch, a label, another event).</summary>
    NotRelevant,

    /// <summary>Not JSON of the shape GitHub sends for this event.</summary>
    Malformed,
}
