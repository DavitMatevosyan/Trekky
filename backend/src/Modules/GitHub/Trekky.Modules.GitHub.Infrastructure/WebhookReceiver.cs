using Microsoft.EntityFrameworkCore;
using Npgsql;
using Trekky.Modules.GitHub.Application.Webhooks;
using Trekky.Modules.GitHub.Domain;
using Trekky.Modules.GitHub.Persistence;
using Trekky.Persistence.Outbox;
using Trekky.Persistence.Tenancy;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>
/// Stores a signed webhook as the organization that connected its installation (TREK-79, ADR-0046). The installation is
/// found through the <c>installation_webhook_read</c> policy before any tenant is known; from then on the request runs as
/// that organization, so RLS applies to everything it writes.
/// </summary>
internal sealed class WebhookReceiver(GitHubDbContext db, TenantContext tenant, TimeProvider time) : IWebhookReceiver
{
    public async Task<WebhookReceiveOutcome> ReceiveAsync(
        Guid deliveryId, WebhookEvent webhookEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhookEvent);
        if (await db.FindInstallationOwnerAsync(webhookEvent.InstallationId, cancellationToken) is not { } owner)
        {
            return WebhookReceiveOutcome.UnknownInstallation;
        }

        // Every connection opened from here on sets app.org_id to this organization (TenantConnectionInterceptor).
        tenant.Set(owner.OrgId);

        // GitHub's redelivery of a delivery Trekky gave up on queues it again; any other repeat changes nothing.
        var existing = await db.WebhookDeliveries.FirstOrDefaultAsync(d => d.DeliveryId == deliveryId, cancellationToken);
        if (existing is not null)
        {
            return existing.Status == WebhookDeliveryStatuses.Failed
                ? await RequeueAsync(existing, webhookEvent, cancellationToken)
                : WebhookReceiveOutcome.Duplicate;
        }

        var repositoryId = webhookEvent.RepositoryId;
        var linked = await db.ProjectRepositories.AsNoTracking()
            .AnyAsync(l => l.RepositoryId == repositoryId && l.InstallationRowId == owner.RowId, cancellationToken);

        var now = time.GetUtcNow();
        var delivery = new WebhookDelivery
        {
            Id = Guid.CreateVersion7(now),
            OrgId = owner.OrgId,
            DeliveryId = deliveryId,
            Event = webhookEvent.Event,
            Action = TextFit.Cut(webhookEvent.Action, WebhookDelivery.ActionMaxLength),
            RepositoryId = repositoryId,
            Repository = TextFit.Cut(webhookEvent.Repository, ProjectRepository.RepositoryMaxLength),
            PullRequest = webhookEvent.PullRequest?.Number,
            Branch = TextFit.Cut(webhookEvent.Branch, BranchName.MaxLength),
            ReceivedAt = now,
        };
        db.WebhookDeliveries.Add(delivery);

        var ignored = !linked ? "The repository is not linked to a project."
            : webhookEvent.PullRequest is { FromFork: true }
                // Anyone can open a pull request from a fork of a public repository: its branch and title name nothing.
                ? "Pull request from a fork: Trekky follows only the repository's own branches."
                : null;
        if (ignored is null)
        {
            // The delivery and the event that hands it to the status sync commit together.
            db.AddActivityEvent(Received(delivery, webhookEvent, now));
        }
        else
        {
            delivery.Status = WebhookDeliveryStatuses.Ignored;
            delivery.Detail = ignored;
            delivery.ProcessedAt = now;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: GitHubDbContext.WebhookDeliveryIdIndexName,
        })
        {
            // The same delivery arrived twice at once; the other request stored it.
            return WebhookReceiveOutcome.Duplicate;
        }

        return ignored is null ? WebhookReceiveOutcome.Queued : WebhookReceiveOutcome.Ignored;
    }

    /// <summary>A failed delivery redelivered by GitHub: pending again with no attempts, and a new event for the sink.</summary>
    private async Task<WebhookReceiveOutcome> RequeueAsync(
        WebhookDelivery delivery, WebhookEvent webhookEvent, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        delivery.Status = WebhookDeliveryStatuses.Pending;
        delivery.Attempts = 0;
        delivery.Detail = "Redelivered by GitHub; queued again.";
        delivery.ProcessedAt = null;
        db.AddActivityEvent(Received(delivery, webhookEvent, now));
        await db.SaveChangesAsync(cancellationToken);
        return WebhookReceiveOutcome.Queued;
    }

    private static ActivityEnvelope Received(WebhookDelivery delivery, WebhookEvent webhookEvent, DateTimeOffset now)
        => ActivityEnvelope.Create(
            GitHubEventTypes.GitHubWebhookReceived,
            now,
            delivery.OrgId,
            EventActor.GitHub,
            new EventEntity(WebhookDelivery.EntityType, delivery.Id, null),
            null,
            webhookEvent.ToPayload());
}
