using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Application.Members;
using Trekky.Modules.Identity.Domain;
using Trekky.Modules.Identity.Persistence;
using Trekky.Persistence.Outbox;
using Trekky.SharedKernel;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>
/// Role changes and removals (TREK-48, ADR-0026), for people and bots alike (TREK-49). Each runs in one transaction that
/// holds the organization's lock, so the last-Owner check cannot be raced; the change, its activity event and the member's
/// token revocation commit together.
/// </summary>
internal sealed class MemberService(
    IdentityDbContext db,
    ITenantContext tenant,
    UserManager<User> users,
    SessionRevoker sessions,
    BotClients bots,
    TimeProvider time) : IMemberService
{
    public async Task<(MemberChangeOutcome Outcome, Member? Member)> ChangeRoleAsync(
        Guid userId, string role, string ifMatch, MemberActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(ifMatch);
        ArgumentNullException.ThrowIfNull(actor);
        var orgId = RequireTenant();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockOrganizationAsync(orgId, cancellationToken);

        var membership = await db.FindActiveMembershipAsync(orgId, userId, cancellationToken);
        if (membership is null)
        {
            return (MemberChangeOutcome.NotFound, null);
        }

        if (!MemberRules.CanChangeRole(await db.CurrentRoleAsync(orgId, actor.UserId, cancellationToken), membership.Role, role))
        {
            return (MemberChangeOutcome.RoleNotAllowed, null);
        }

        var user = await UserAsync(userId);
        if (user.IsBot && !MemberRules.IsBotRole(role))
        {
            return (MemberChangeOutcome.BotCannotBeOwner, null);
        }

        if (!MemberVersion.IfMatchAccepts(ifMatch, membership.Version))
        {
            return (MemberChangeOutcome.Stale, await ToContractAsync(user, membership, cancellationToken));
        }

        if (membership.Role == role)
        {
            // Nothing changes: no write, no event, and the member's tokens stay valid.
            return (MemberChangeOutcome.Done, await ToContractAsync(user, membership, cancellationToken));
        }

        if (MemberRules.LeavesNoOwner(membership.Role, role, await OwnersAsync(orgId, cancellationToken)))
        {
            return (MemberChangeOutcome.LastOwner, null);
        }

        var from = membership.Role;
        membership.Role = role;
        db.AddActivityEvent(MemberEvents.Create(
            MemberEventTypes.MemberRoleChanged, time.GetUtcNow(), orgId, user, actor.UserId, new JsonObject { ["from"] = from, ["to"] = role }));
        await db.SaveChangesAsync(cancellationToken);

        // Their tokens carry the old role (ADR-0026): revoked, their next request fails, and the web app signs in again
        // silently with the session cookie, which is kept, getting a token with the new role. A bot asks for a new token.
        await sessions.RevokeTokensAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (MemberChangeOutcome.Done, await ToContractAsync(user, membership, cancellationToken));
    }

    public async Task<MemberChangeOutcome> RemoveAsync(Guid userId, MemberActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var orgId = RequireTenant();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockOrganizationAsync(orgId, cancellationToken);

        var membership = await db.FindActiveMembershipAsync(orgId, userId, cancellationToken);
        if (membership is null)
        {
            return MemberChangeOutcome.NotFound;
        }

        if (!MemberRules.CanRemove(await db.CurrentRoleAsync(orgId, actor.UserId, cancellationToken), membership.Role))
        {
            return MemberChangeOutcome.RoleNotAllowed;
        }

        if (MemberRules.LeavesNoOwner(membership.Role, newRole: null, await OwnersAsync(orgId, cancellationToken)))
        {
            return MemberChangeOutcome.LastOwner;
        }

        var user = await UserAsync(userId);
        var now = time.GetUtcNow();
        membership.RemovedAt = now;
        db.AddActivityEvent(MemberEvents.Create(
            MemberEventTypes.MemberRemoved, now, orgId, user, actor.UserId, new JsonObject { ["role"] = membership.Role }));
        await db.SaveChangesAsync(cancellationToken);

        if (user.IsBot)
        {
            // A bot has no session; deleting its client ends its secret and, with the client's authorizations, its tokens.
            await bots.DeleteAsync(user, cancellationToken);
        }
        else
        {
            // Every token and session ends: refresh tokens are revoked, access tokens fail on their next request (token
            // entries are checked on every call), and the session cookie stops working (security stamp).
            await sessions.RevokeAllAsync(user, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return MemberChangeOutcome.Done;
    }

    private Guid RequireTenant() => tenant.OrgId ?? throw new InvalidOperationException("Managing members needs a tenant.");

    private Task<int> OwnersAsync(Guid orgId, CancellationToken cancellationToken)
        => db.Memberships.CountAsync(m => m.OrgId == orgId && m.RemovedAt == null && m.Role == Roles.Owner, cancellationToken);

    private async Task<User> UserAsync(Guid userId)
        => await users.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException($"Membership {userId} has no user.");

    private async Task<Member> ToContractAsync(User user, Membership membership, CancellationToken cancellationToken)
        => new(
            new UserRef(user.Id, user.DisplayName, user.Email),
            membership.Role,
            user.IsBot ? MemberKinds.Bot : MemberKinds.Person,
            MemberVersion.ETagFor(membership.Version),
            user.IsBot ? new MemberBot(BotClient.ClientIdFor(user.Id), await bots.HasSecretAsync(user, cancellationToken)) : null);
}
