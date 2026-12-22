using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.Links.Domain;
using Trekky.Modules.Links.Persistence;
using Trekky.Persistence.Outbox;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.Links.Infrastructure;

/// <summary>
/// Moves a doc's links when Trekky saw the doc's move merged (TREK-131, ADR-0043): on the GitHub module's public
/// <see cref="DocMovedEvent"/>, every link to the old path points at the new one, each with a
/// <see cref="LinkEventTypes.WorkItemDocLinkMoved"/> event in the same transaction. Runs in the outbox dispatcher's scope,
/// whose tenant is the event's organization (ADR-0044). Delivery is at least once and the sink is idempotent by state: a
/// second delivery finds no link at the old path and writes nothing, unless a link to the old path was made in between,
/// which it then moves too.
/// </summary>
internal sealed class DocMovedLinkSink(LinksDbContext db, TimeProvider time) : IActivityEventSink
{
    public async Task WriteAsync(ActivityEnvelope envelope, CancellationToken cancellationToken)
    {
        if (DocMovedEvent.TryRead(envelope) is not { } moved)
        {
            return;
        }

        var links = await DocLinksTo(moved.ProjectId, moved.From).AsTracking().ToListAsync(cancellationToken);
        if (links.Count == 0)
        {
            return;
        }

        // Items linked to the new path already keep that one link; their link to the old path goes into it.
        var sources = links.Select(l => l.FromId).ToList();
        var linkedToNew = (await DocLinksTo(moved.ProjectId, moved.To)
                .Where(l => sources.Contains(l.FromId))
                .Select(l => l.FromId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var now = time.GetUtcNow();
        foreach (var link in links)
        {
            var merged = linkedToNew.Contains(link.FromId);
            if (merged)
            {
                db.Links.Remove(link);
            }
            else
            {
                link.ToKey = moved.To;
                link.ToUrl = moved.Url.Length is > 0 and <= Link.UrlMaxLength ? moved.Url : null;
            }

            var payload = new JsonObject
            {
                ["linkId"] = link.Id.ToString(),
                ["from"] = moved.From,
                ["to"] = moved.To,
                ["pullRequest"] = moved.PullRequest,
                ["pullRequestUrl"] = moved.PullRequestUrl,
            };
            if (merged)
            {
                payload["merged"] = true;
            }

            db.AddActivityEvent(ActivityEnvelope.Create(
                LinkEventTypes.WorkItemDocLinkMoved,
                now,
                envelope.OrgId,
                EventActor.System,
                new EventEntity(LinkEntityTypes.WorkItem, link.FromId, link.FromKey),
                moved.ProjectId,
                payload));
        }

        // One SaveChanges is one transaction: the links and their events commit together, or neither does (then the
        // dispatcher delivers the move again).
        await db.SaveChangesAsync(cancellationToken);
    }

    private IQueryable<Link> DocLinksTo(Guid projectId, string path)
        => db.Links.AsNoTracking()
            .Where(l => l.FromType == LinkEntityTypes.WorkItem
                && l.ToType == LinkEntityTypes.Doc && l.ToId == projectId && l.ToKey == path);
}
