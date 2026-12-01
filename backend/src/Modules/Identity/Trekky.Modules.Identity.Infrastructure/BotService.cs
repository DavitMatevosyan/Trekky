using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Trekky.Modules.Identity.Application.Bots;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Application.Members;
using Trekky.Modules.Identity.Domain;
using Trekky.Modules.Identity.Persistence;
using Trekky.Persistence.Outbox;
using Trekky.SharedKernel;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>
/// Bot accounts (TREK-49, ADR-0036): a bot is a user with no email and no password, a membership like a person's, and its
/// own client-credentials client. Each change holds the organization's lock and judges the caller by their current role,
/// as member changes do (ADR-0034); the change, its client and its activity event commit together.
/// </summary>
internal sealed class BotService(
    IdentityDbContext db,
    ITenantContext tenant,
    BotClients clients,
    TimeProvider time) : IBotService
{
    public async Task<(BotOutcome Outcome, CreatedBot? Created)> CreateAsync(
        string displayName, string role, MemberActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(actor);
        var orgId = RequireTenant();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockOrganizationAsync(orgId, cancellationToken);

        if (!MemberRules.CanAddBot(await db.CurrentRoleAsync(orgId, actor.UserId, cancellationToken), role))
        {
            return (BotOutcome.RoleNotAllowed, null);
        }

        // Not through UserManager: its validator requires an email, and a bot has none. The user name is the client id,
        // which no person's (their email) can equal.
        var now = time.GetUtcNow();
        var bot = new User { IsBot = true, DisplayName = displayName.Trim(), CreatedAt = now };
        bot.UserName = BotClient.ClientIdFor(bot.Id);
        bot.NormalizedUserName = bot.UserName.ToUpperInvariant();
        bot.SecurityStamp = Guid.NewGuid().ToString("N");
        db.Users.Add(bot);

        var membership = new Membership { OrgId = orgId, UserId = bot.Id, Role = role, CreatedAt = now };
        db.Memberships.Add(membership);
        db.AddActivityEvent(MemberEvents.Create(
            BotEventTypes.BotCreated, now, orgId, bot, actor.UserId, new JsonObject { ["role"] = role, ["clientId"] = bot.UserName }));
        await db.SaveChangesAsync(cancellationToken);

        var (secret, _) = await clients.IssueSecretAsync(bot, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var member = new Member(
            new UserRef(bot.Id, bot.DisplayName, null),
            role,
            MemberKinds.Bot,
            MemberVersion.ETagFor(membership.Version),
            new MemberBot(bot.UserName, HasSecret: true));
        return (BotOutcome.Done, new CreatedBot(member, new BotSecretIssued(bot.UserName, secret)));
    }

    public async Task<(BotOutcome Outcome, BotSecretIssued? Issued)> IssueSecretAsync(
        Guid userId, MemberActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var orgId = RequireTenant();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (outcome, bot) = await FindToChangeAsync(orgId, userId, actor, cancellationToken);
        if (bot is null)
        {
            return (outcome, null);
        }

        var (secret, replaced) = await clients.IssueSecretAsync(bot, cancellationToken);
        db.AddActivityEvent(MemberEvents.Create(
            BotEventTypes.BotSecretIssued, time.GetUtcNow(), orgId, bot, actor.UserId, new JsonObject { ["rotated"] = replaced }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (BotOutcome.Done, new BotSecretIssued(BotClient.ClientIdFor(bot.Id), secret));
    }

    public async Task<BotOutcome> RevokeSecretAsync(Guid userId, MemberActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var orgId = RequireTenant();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (outcome, bot) = await FindToChangeAsync(orgId, userId, actor, cancellationToken);
        if (bot is null)
        {
            return outcome;
        }

        // Revoking twice changes nothing and records nothing.
        if (await clients.DeleteAsync(bot, cancellationToken))
        {
            db.AddActivityEvent(MemberEvents.Create(
                BotEventTypes.BotSecretRevoked, time.GetUtcNow(), orgId, bot, actor.UserId, new JsonObject()));
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return BotOutcome.Done;
    }

    private Guid RequireTenant() => tenant.OrgId ?? throw new InvalidOperationException("Managing bots needs a tenant.");

    /// <summary>Locks the organization, then finds the bot and checks the caller may manage its secret.</summary>
    private async Task<(BotOutcome Outcome, User? Bot)> FindToChangeAsync(
        Guid orgId, Guid userId, MemberActor actor, CancellationToken cancellationToken)
    {
        await db.LockOrganizationAsync(orgId, cancellationToken);

        var membership = await db.FindActiveMembershipAsync(orgId, userId, cancellationToken);
        var bot = membership is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsBot, cancellationToken);
        if (membership is null || bot is null)
        {
            return (BotOutcome.NotFound, null);
        }

        return MemberRules.CanManageBotSecret(await db.CurrentRoleAsync(orgId, actor.UserId, cancellationToken), membership.Role)
            ? (BotOutcome.Done, bot)
            : (BotOutcome.RoleNotAllowed, null);
    }
}
