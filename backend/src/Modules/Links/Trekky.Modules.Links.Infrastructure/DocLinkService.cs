using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.Links.Application.Contracts;
using Trekky.Modules.Links.Application.DocLinks;
using Trekky.Modules.Links.Domain;
using Trekky.Modules.Links.Persistence;
using Trekky.Modules.WorkItems.Application.Contracts;
using Trekky.Persistence.Outbox;
using Trekky.SharedKernel;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.Links.Infrastructure;

/// <summary>
/// Work item ↔ doc links (TREK-78, ADR-0043). The work item comes from the WorkItems module and the doc from the GitHub
/// module, both through their public contracts; the link and its activity event commit together in this module's schema.
/// </summary>
internal sealed class DocLinkService(
    LinksDbContext db,
    ITenantContext tenant,
    TimeProvider time,
    IWorkItemDirectory workItems,
    IDocDirectory docs) : IDocLinkService
{
    public async Task<DocLinkList?> ListForWorkItemAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        var item = await FindItemAsync(workItemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var links = await DocLinksOf(workItemId)
            .OrderBy(l => l.ToKey)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);
        if (links.Count == 0)
        {
            return new DocLinkList(DocsState(DocLookupOutcome.Ok), []);
        }

        // Showing links never waits on GitHub: the cache is refreshed when the docs are opened (ADR-0033).
        var lookup = await docs.LookUpAsync(item.ProjectId, links.Select(l => l.ToKey!).ToList(), DocLookupMode.Cached, cancellationToken);
        var items = links.Select(link => ToDocLink(link, lookup)).ToList();
        items.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new DocLinkList(DocsState(lookup.Outcome), items);
    }

    public async Task<DocLinkResult> LinkAsync(Guid workItemId, string path, Guid actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        var orgId = tenant.OrgId ?? throw new InvalidOperationException("Linking a doc needs a tenant.");

        var item = await FindItemAsync(workItemId, cancellationToken);
        if (item is null)
        {
            return new DocLinkResult(DocLinkOutcome.WorkItemNotFound);
        }

        if (await DocLinksOf(workItemId).AnyAsync(l => l.ToId == item.ProjectId && l.ToKey == path, cancellationToken))
        {
            return new DocLinkResult(DocLinkOutcome.AlreadyLinked);
        }

        // A soft cap: two links added at the same moment may both pass it, which only matters for its exactness.
        if (await DocLinksOf(workItemId).CountAsync(cancellationToken) >= Link.MaxDocLinksPerWorkItem)
        {
            return new DocLinkResult(DocLinkOutcome.TooManyLinks);
        }

        var lookup = await docs.LookUpAsync(item.ProjectId, [path], DocLookupMode.Current, cancellationToken);
        switch (lookup.Outcome)
        {
            case DocLookupOutcome.NotLinked:
                return new DocLinkResult(DocLinkOutcome.DocsNotLinked);
            case DocLookupOutcome.Unavailable:
                return new DocLinkResult(DocLinkOutcome.DocsUnavailable);
        }

        if (!lookup.Docs.TryGetValue(path, out var doc))
        {
            // Not in a cache cut short, and GitHub could not be asked about it alone: it may exist.
            return new DocLinkResult(lookup.Complete ? DocLinkOutcome.DocNotFound : DocLinkOutcome.DocsUnavailable);
        }

        var now = Now();
        var link = new Link
        {
            Id = Guid.CreateVersion7(now),
            OrgId = orgId,
            FromType = LinkEntityTypes.WorkItem,
            FromId = item.Id,
            FromKey = item.Key,
            ToType = LinkEntityTypes.Doc,
            ToId = item.ProjectId,
            ToKey = doc.Path,
            ToUrl = doc.HtmlUrl.Length <= Link.UrlMaxLength ? doc.HtmlUrl : null,
            CreatedBy = actorId,
            CreatedAt = now,
        };
        db.Links.Add(link);
        db.AddActivityEvent(Event(
            LinkEventTypes.WorkItemDocLinked,
            now,
            orgId,
            actorId,
            item,
            new JsonObject { ["linkId"] = link.Id, ["path"] = doc.Path, ["title"] = doc.Title, ["url"] = doc.HtmlUrl }));

        try
        {
            // One SaveChanges is one transaction: the link and its event commit together, or neither does.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: LinksDbContext.PairIndexName,
            })
        {
            return new DocLinkResult(DocLinkOutcome.AlreadyLinked);
        }

        return new DocLinkResult(DocLinkOutcome.Linked, new DocLink(link.Id, doc.Path, doc.Title, doc.HtmlUrl, DocLinkStates.Ok, link.CreatedAt));
    }

    public async Task<RemovedDocLink?> UnlinkAsync(Guid workItemId, Guid linkId, Guid actorId, CancellationToken cancellationToken)
    {
        var orgId = tenant.OrgId ?? throw new InvalidOperationException("Removing a doc link needs a tenant.");
        var link = await DocLinksOf(workItemId).AsTracking().FirstOrDefaultAsync(l => l.Id == linkId, cancellationToken);
        if (link is null)
        {
            return null;
        }

        var item = await FindItemAsync(workItemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var now = Now();
        db.Links.Remove(link);
        db.AddActivityEvent(Event(
            LinkEventTypes.WorkItemDocUnlinked,
            now,
            orgId,
            actorId,
            item,
            new JsonObject { ["linkId"] = link.Id, ["path"] = link.ToKey }));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Removed by someone else meanwhile: the link is gone either way, and their removal has its event.
            return null;
        }

        return new RemovedDocLink(link.Id, link.ToKey!, now);
    }

    public async Task<LinkedWorkItemPage> ListForDocAsync(
        Guid projectId, string path, int limit, LinkCursor? after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        var query = db.Links.AsNoTracking()
            .Where(l => l.ToType == LinkEntityTypes.Doc && l.ToId == projectId && l.ToKey == path
                && l.FromType == LinkEntityTypes.WorkItem);
        if (after is not null)
        {
            query = query.Where(l => l.Id.CompareTo(after.Id) > 0);
        }

        var rows = await query
            .OrderBy(l => l.Id)
            .Take(limit + 1)
            .Select(l => new { l.Id, l.FromId })
            .ToListAsync(cancellationToken);
        var page = rows.Take(limit).ToList();

        // Items are read fresh; one that is gone (or of a project this doc is not in) is left out.
        var found = await workItems.FindAsync(page.Select(l => l.FromId).ToList(), cancellationToken);
        var items = new List<LinkedWorkItem>(page.Count);
        foreach (var link in page)
        {
            if (found.TryGetValue(link.FromId, out var item) && item.ProjectId == projectId)
            {
                items.Add(new LinkedWorkItem(link.Id, item.Id, item.Key, item.Type, item.Status, item.Title));
            }
        }

        var next = rows.Count > limit ? new LinkCursor(page[^1].Id).Encode() : null;
        return new LinkedWorkItemPage(items, next);
    }

    /// <summary>Now, to the microsecond Postgres keeps, so an answer's time matches what later reads (and its event) say.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    private IQueryable<Link> DocLinksOf(Guid workItemId)
        => db.Links.AsNoTracking()
            .Where(l => l.FromType == LinkEntityTypes.WorkItem && l.FromId == workItemId && l.ToType == LinkEntityTypes.Doc);

    private async Task<WorkItemRef?> FindItemAsync(Guid workItemId, CancellationToken cancellationToken)
        => (await workItems.FindAsync([workItemId], cancellationToken)).GetValueOrDefault(workItemId);

    private static DocLink ToDocLink(Link link, DocLookup lookup)
    {
        var path = link.ToKey!;
        if (lookup.Outcome != DocLookupOutcome.Ok)
        {
            return new DocLink(link.Id, path, null, link.ToUrl, DocLinkStates.Unknown, link.CreatedAt);
        }

        if (lookup.Docs.TryGetValue(path, out var doc))
        {
            return new DocLink(link.Id, path, doc.Title, doc.HtmlUrl, DocLinkStates.Ok, link.CreatedAt);
        }

        // Not in a cache cut short at its file limit: the doc may well exist, so the link is not called broken.
        return lookup.Complete
            ? new DocLink(link.Id, path, null, null, DocLinkStates.Missing, link.CreatedAt)
            : new DocLink(link.Id, path, null, link.ToUrl, DocLinkStates.Unknown, link.CreatedAt);
    }

    private static string DocsState(DocLookupOutcome outcome) => outcome switch
    {
        DocLookupOutcome.Ok => "ok",
        DocLookupOutcome.NotLinked => "not_linked",
        DocLookupOutcome.Unavailable => "unavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };

    private static ActivityEnvelope Event(
        string eventType, DateTimeOffset now, Guid orgId, Guid actorId, WorkItemRef item, JsonObject payload)
        => ActivityEnvelope.Create(
            eventType,
            now,
            orgId,
            EventActor.User(actorId),
            new EventEntity(LinkEntityTypes.WorkItem, item.Id, item.Key),
            item.ProjectId,
            payload);
}
