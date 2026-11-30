using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Application.Members;
using Trekky.Modules.Identity.Persistence;
using Trekky.SharedKernel;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>
/// Users are not tenant-scoped, so the lookup goes through <c>memberships</c>, which RLS limits to the request's
/// organization: a user of another organization is never found.
/// </summary>
internal sealed class UserDirectory(IdentityDbContext db, ITenantContext tenant) : IUserDirectory
{
    public async Task<IReadOnlyList<Member>> ListMembersAsync(CancellationToken cancellationToken)
    {
        var orgId = tenant.OrgId ?? throw new InvalidOperationException("Listing members needs a tenant.");

        // The organization by name as well as by RLS: user_self_read (ADR-0007) also shows the caller's own other memberships.
        var members = await db.Memberships
            .AsNoTracking()
            .Where(m => m.OrgId == orgId && m.RemovedAt == null)
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { u.Id, u.DisplayName, u.Email, u.IsBot, m.Role, m.Version })
            .ToListAsync(cancellationToken);

        // Which bots have a client, and so a secret, now (TREK-49): one query for all of them.
        var botClientIds = members.Where(m => m.IsBot).Select(m => BotClient.ClientIdFor(m.Id)).ToList();
        var withSecret = botClientIds.Count == 0
            ? []
            : (await db.Set<OpenIddictEntityFrameworkCoreApplication<Guid>>()
                .AsNoTracking()
                .Where(a => a.ClientId != null && botClientIds.Contains(a.ClientId))
                .Select(a => a.ClientId!)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        return members
            .OrderBy(m => m.DisplayName, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(m => m.Id)
            .Select(m => new Member(
                new UserRef(m.Id, m.DisplayName, m.Email),
                m.Role,
                m.IsBot ? MemberKinds.Bot : MemberKinds.Person,
                MemberVersion.ETagFor(m.Version),
                m.IsBot ? new MemberBot(BotClient.ClientIdFor(m.Id), withSecret.Contains(BotClient.ClientIdFor(m.Id))) : null))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, UserRef>> FindMembersAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, UserRef>();
        }

        var orgId = tenant.OrgId ?? throw new InvalidOperationException("Finding members needs a tenant.");
        var ids = userIds.Distinct().ToList();
        // The organization by name as well as by RLS, as in ListMembersAsync. Removed members too (TREK-48): their past
        // work keeps their name.
        return await db.Memberships
            .AsNoTracking()
            .Where(m => m.OrgId == orgId && ids.Contains(m.UserId))
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new UserRef(u.Id, u.DisplayName, u.Email))
            // Once each, even where another policy (user_self_read, ADR-0007) would show a user's other memberships.
            .Distinct()
            .ToDictionaryAsync(u => u.Id, cancellationToken);
    }

    public async Task<bool> IsMemberAsync(Guid userId, CancellationToken cancellationToken)
    {
        var orgId = tenant.OrgId ?? throw new InvalidOperationException("Checking a member needs a tenant.");
        return await db.Memberships.AnyAsync(m => m.OrgId == orgId && m.UserId == userId && m.RemovedAt == null, cancellationToken);
    }
}
