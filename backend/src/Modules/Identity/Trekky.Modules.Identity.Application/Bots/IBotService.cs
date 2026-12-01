using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Application.Members;

namespace Trekky.Modules.Identity.Application.Bots;

/// <summary>Bot accounts of the caller's organization (TREK-49, ADR-0036). Implemented in Infrastructure.</summary>
internal interface IBotService
{
    /// <summary>Adds a bot member with its own client-credentials client and returns its secret, once.</summary>
    Task<(BotOutcome Outcome, CreatedBot? Created)> CreateAsync(
        string displayName, string role, MemberActor actor, CancellationToken cancellationToken);

    /// <summary>Gives the bot a new secret, replacing any earlier one; the bot's tokens stop working.</summary>
    Task<(BotOutcome Outcome, BotSecretIssued? Issued)> IssueSecretAsync(Guid userId, MemberActor actor, CancellationToken cancellationToken);

    /// <summary>Revokes the bot's secret: it gets no more tokens and its tokens stop working. The bot stays a member.</summary>
    Task<BotOutcome> RevokeSecretAsync(Guid userId, MemberActor actor, CancellationToken cancellationToken);
}
