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

    public async Task<WorkItemRef?> FindByKeyAsync(string projectKey, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectKey);
        var row = await db.WorkItems.AsNoTracking()
            .Where(w => w.ProjectKey == projectKey && w.Number == number)
            .Select(w => new { w.Id, w.ProjectId, w.ProjectKey, w.Number, w.Type, w.Status, w.Title })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new WorkItemRef(row.Id, row.ProjectId, WorkItemKey.Format(row.ProjectKey, row.Number), row.Type, row.Status, row.Title);
    }
}
