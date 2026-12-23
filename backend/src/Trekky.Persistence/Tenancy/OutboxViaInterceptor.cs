using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Trekky.Persistence.Outbox;

namespace Trekky.Persistence.Tenancy;

/// <summary>
/// Records what the request's user acted through on the events it writes (TREK-64, ADR-0045): before a module's
/// <c>SaveChanges</c>, every new outbox row whose actor is that user gets <see cref="RequestActor.Via"/>. One place for
/// every module, so no service passes it along; events of another actor or of <c>system</c> keep none.
/// </summary>
internal sealed class OutboxViaInterceptor(RequestActor actor) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null || actor is not { UserId: { } userId, Via: { } via })
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<OutboxMessage>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.StampVia(userId, via);
            }
        }
    }
}
