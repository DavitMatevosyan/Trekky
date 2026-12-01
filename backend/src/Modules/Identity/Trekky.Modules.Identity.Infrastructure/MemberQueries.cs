using Microsoft.EntityFrameworkCore;
using Trekky.Modules.Identity.Domain;
using Trekky.Modules.Identity.Persistence;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>Membership reads shared by the member and bot services (TREK-48, TREK-49).</summary>
internal static class MemberQueries
{
    /// <summary>
    /// The member's active membership in the organization, tracked. The organization by name as well as by RLS:
    /// user_self_read (ADR-0007) also shows the caller's own membership.
    /// </summary>
    public static Task<Membership?> FindActiveMembershipAsync(
        this IdentityDbContext db, Guid orgId, Guid userId, CancellationToken cancellationToken)
        => db.Memberships.FirstOrDefaultAsync(
            m => m.OrgId == orgId && m.UserId == userId && m.RemovedAt == null, cancellationToken);

    /// <summary>
    /// The caller's role as it is now, read under the organization's lock: the token's role can be up to 15 minutes old,
    /// or the caller may have been demoted or removed while this request waited for the lock. <c>null</c> if removed.
    /// </summary>
    public static async Task<string?> CurrentRoleAsync(
        this IdentityDbContext db, Guid orgId, Guid userId, CancellationToken cancellationToken)
        => (await db.Memberships
                .AsNoTracking()
                .Where(m => m.OrgId == orgId && m.UserId == userId && m.RemovedAt == null)
                .Select(m => m.Role)
                .ToListAsync(cancellationToken))
            .SingleOrDefault();
}
