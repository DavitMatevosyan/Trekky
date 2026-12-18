using Microsoft.EntityFrameworkCore;
using Trekky.Modules.WorkItems.Application.Contracts;
using Trekky.Modules.WorkItems.Domain;
using Trekky.Modules.WorkItems.Persistence;

namespace Trekky.Modules.WorkItems.Infrastructure;

internal sealed class WorkItemDirectory(WorkItemsDbContext db) : IWorkItemDirectory
{
    public Task<bool> ExistsAsync(Guid workItemId, CancellationToken cancellationToken)
        => db.WorkItems.AsNoTracking().AnyAsync(w => w.Id == workItemId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, WorkItemRef>> FindAsync(
        IReadOnlyCollection<Guid> workItemIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItemIds);
        if (workItemIds.Count == 0)
        {
            return new Dictionary<Guid, WorkItemRef>();
        }

        var ids = workItemIds.Distinct().ToList();
        var rows = await db.WorkItems.AsNoTracking()
            .Where(w => ids.Contains(w.Id))
            .Select(w => new { w.Id, w.ProjectId, w.ProjectKey, w.Number, w.Type, w.Status, w.Title })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            w => w.Id,
            w => new WorkItemRef(w.Id, w.ProjectId, WorkItemKey.Format(w.ProjectKey, w.Number), w.Type, w.Status, w.Title));
    }
}
