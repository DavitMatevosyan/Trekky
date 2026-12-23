using Microsoft.EntityFrameworkCore;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Webhooks;
using Trekky.Modules.GitHub.Persistence;
using Trekky.Modules.WorkItems.Application.Contracts;

namespace Trekky.Modules.GitHub.Infrastructure;

internal sealed class WebhookLog(GitHubDbContext db, IWorkItemDirectory workItems) : IWebhookLog
{
    public async Task<WebhookDeliveryPage> ListDeliveriesAsync(Guid? before, int limit, CancellationToken cancellationToken)
    {
        var query = db.WebhookDeliveries.AsNoTracking();
        if (before is { } cursor)
        {
            query = query.Where(d => d.Id < cursor);
        }

        // Ids are UUIDv7, so newest first is id descending; Postgres compares uuids the same way.
        var rows = await query.OrderByDescending(d => d.Id).Take(limit + 1).ToListAsync(cancellationToken);
        var page = rows.Take(limit)
            .Select(d => new WebhookDeliveryView(
                d.Id, d.DeliveryId, d.Event, d.Action, d.Repository, d.PullRequest, d.Branch, d.WorkItemKey, d.Status,
                d.Detail, d.Attempts, d.ReceivedAt, d.ProcessedAt))
            .ToList();
        return new WebhookDeliveryPage(page, rows.Count > limit ? page[^1].Id.ToString("N") : null);
    }

    public async Task<WorkItemPullRequestList?> ListPullRequestsAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        // Another organization's item is invisible under RLS, so it is "not found" too.
        if (!await workItems.ExistsAsync(workItemId, cancellationToken))
        {
            return null;
        }

        var rows = await db.PullRequests.AsNoTracking()
            .Where(p => p.WorkItemId == workItemId)
            .OrderByDescending(p => p.GitHubUpdatedAt)
            .ThenByDescending(p => p.Number)
            .Select(p => new WorkItemPullRequest(p.Repository, p.Number, p.Title, p.Url, p.State, p.HeadBranch, p.BaseBranch, p.GitHubUpdatedAt))
            .ToListAsync(cancellationToken);
        return new WorkItemPullRequestList(rows);
    }
}
