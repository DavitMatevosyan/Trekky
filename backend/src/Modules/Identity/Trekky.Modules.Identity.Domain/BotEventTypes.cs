namespace Trekky.Modules.Identity.Domain;

/// <summary>
/// Activity event types for bot accounts (TREK-49, docs/tech/activity-events.md). Entity type <c>member</c>, id = the bot's
/// user id. No event carries a secret or its hash.
/// </summary>
internal static class BotEventTypes
{
    /// <summary>An Owner or Admin added a bot member (payload <c>role</c>, <c>clientId</c>).</summary>
    public const string BotCreated = "BotCreated";

    /// <summary>A bot got a new secret (payload <c>rotated</c>: whether it replaced one); its earlier tokens stop working.</summary>
    public const string BotSecretIssued = "BotSecretIssued";

    /// <summary>A bot's secret was revoked: it gets no more tokens and its tokens stop working.</summary>
    public const string BotSecretRevoked = "BotSecretRevoked";
}
