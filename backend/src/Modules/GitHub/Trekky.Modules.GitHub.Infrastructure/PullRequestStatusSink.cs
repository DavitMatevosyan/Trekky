using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Trekky.Modules.GitHub.Application.Webhooks;
using Trekky.Modules.GitHub.Domain;
using Trekky.Modules.GitHub.Persistence;
using Trekky.Modules.WorkItems.Application.Contracts;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>
/// Makes work items follow their pull requests (TREK-79, ADR-0046): on <see cref="GitHubEventTypes.GitHubWebhookReceived"/>
/// it finds the item the branch or title names, records the pull request for the item page, and moves the item's status
/// through the work items module's <see cref="IWorkItemStatusSync"/>. Runs in the outbox dispatcher's scope, whose tenant
/// is the event's organization (ADR-0044). Delivery is at least once: a delivery that is no longer pending is skipped, and
/// the status move is idempotent by state, so a crash between the move and marking the delivery done changes nothing more
/// on the next run. A failure is counted on the delivery and retried by the dispatcher, up to
/// <see cref="WebhookDelivery.MaxAttempts"/>; then the delivery shows as failed in the admin log.
/// </summary>
internal sealed partial class PullRequestStatusSink(
    GitHubDbContext db,
    IWorkItemDirectory workItems,
    IWorkItemStatusSync statusSync,
    TimeProvider time,
    ILogger<PullRequestStatusSink> logger) : IActivityEventSink
{
    public async Task WriteAsync(ActivityEnvelope envelope, CancellationToken cancellationToken)
    {
        if (envelope.EventType != GitHubEventTypes.GitHubWebhookReceived)
        {
            return;
        }

        if (WebhookEvent.TryRead(envelope) is not { } received)
        {
            // Written by this module, so this is a bug, not GitHub's doing: show it instead of leaving it pending.
            var rowId = envelope.Entity.Id;
            await db.WebhookDeliveries
                .Where(d => d.Id == rowId && d.Status == WebhookDeliveryStatuses.Pending)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(d => d.Status, WebhookDeliveryStatuses.Failed)
                        .SetProperty(d => d.Detail, "Trekky could not read this event back.")
                        .SetProperty(d => d.ProcessedAt, time.GetUtcNow()),
                    cancellationToken);
            return;
        }

        var delivery = await db.WebhookDeliveries.FirstOrDefaultAsync(d => d.Id == received.DeliveryRowId, cancellationToken);
        if (delivery is not { Status: WebhookDeliveryStatuses.Pending })
        {
            return;
        }

        try
        {
            var (status, detail, key) = await ProcessAsync(received.Event, cancellationToken);
            delivery.Status = status;
            delivery.Detail = WebhookDelivery.Fit(detail);
            delivery.WorkItemKey = key;
            delivery.ProcessedAt = time.GetUtcNow();

            // The pull request row and the delivery's outcome commit together.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            var attempts = delivery.Attempts + 1;
            var givenUp = attempts >= WebhookDelivery.MaxAttempts;
            LogDeliveryFailed(logger, delivery.DeliveryId, attempts, exception);

            // The error's text stays in the server log; the admin log says only that it failed and whether it retries.
            var detail = givenUp
                ? $"Failed {attempts} times ({exception.GetType().Name}); given up. Redeliver it from GitHub to try again."
                : $"Failed ({exception.GetType().Name}); retrying.";
            var now = time.GetUtcNow();
            var id = delivery.Id;
            await db.WebhookDeliveries
                .Where(d => d.Id == id && d.Status == WebhookDeliveryStatuses.Pending)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(d => d.Attempts, attempts)
                        .SetProperty(d => d.Detail, detail)
                        .SetProperty(d => d.Status, givenUp ? WebhookDeliveryStatuses.Failed : WebhookDeliveryStatuses.Pending)
                        .SetProperty(d => d.ProcessedAt, givenUp ? now : null),
                    cancellationToken);

            if (!givenUp)
            {
                // Left pending in the outbox too: the dispatcher delivers it again on its next tick.
                throw;
            }
        }
    }

    private async Task<(string Status, string Detail, string? Key)> ProcessAsync(
        WebhookEvent webhookEvent, CancellationToken cancellationToken)
    {
        var repositoryId = webhookEvent.RepositoryId;
        var links = await db.ProjectRepositories.AsNoTracking()
            .Where(l => l.RepositoryId == repositoryId)
            .ToListAsync(cancellationToken);
        if (links.Count == 0)
        {
            return Ignored("The repository is no longer linked to a project.");
        }

        var pullRequest = webhookEvent.PullRequest;
        if (pullRequest is { FromFork: true })
        {
            // The receiver stores these as ignored already; never act on one that got here anyway (ADR-0046).
            return Ignored("Pull request from a fork: Trekky follows only the repository's own branches.");
        }

        if (WorkItemKeyReference.Find(webhookEvent.Branch, pullRequest?.Title) is not { } key)
        {
            await ForgetAsync(webhookEvent, cancellationToken);
            return Ignored("No work item key in the branch or title.");
        }

        // The key must name an item of a project linked to this repository: TRK keys from before Trekky tracked itself,
        // or another project's keys, change nothing.
        var item = await workItems.FindByKeyAsync(key.ProjectKey, key.Number, cancellationToken);
        var link = item is null ? null : links.FirstOrDefault(l => l.ProjectId == item.ProjectId);
        if (item is null || link is null)
        {
            await ForgetAsync(webhookEvent, cancellationToken);
            return Ignored($"{key} is not a work item of a project linked to {webhookEvent.Repository}.", key.ToString());
        }

        var source = new StatusSyncSource(pullRequest?.Number, NullIfEmpty(pullRequest?.Url), webhookEvent.Branch);
        if (pullRequest is not null && !await RecordAsync(webhookEvent, pullRequest, link, item.Id, cancellationToken))
        {
            return (WebhookDeliveryStatuses.Processed,
                $"Older than the last event of pull request #{pullRequest.Number}; {item.Key} left alone.", item.Key);
        }

        if (Stage(webhookEvent, link.DoneBranch) is not { } stage)
        {
            return (WebhookDeliveryStatuses.Processed, Recorded(pullRequest, item.Key, "status unchanged"), item.Key);
        }

        // Closing one pull request (a superseded one, say) leaves the item in review while another is still open.
        if (stage == DevelopmentStage.Closed && pullRequest is not null
            && await AnotherOpenAsync(item.Id, webhookEvent.RepositoryId, pullRequest.Number, cancellationToken))
        {
            return (WebhookDeliveryStatuses.Processed,
                Recorded(pullRequest, item.Key, "another pull request is still open, so status unchanged"), item.Key);
        }

        var result = await statusSync.FollowAsync(item.Id, stage, source, cancellationToken);
        if (result is null)
        {
            // Deleted since it was found: keep no copy of the pull request for it.
            foreach (var entry in db.ChangeTracker.Entries<LinkedPullRequest>())
            {
                entry.State = EntityState.Detached;
            }

            await ForgetAsync(webhookEvent, cancellationToken);
            return Ignored($"{key} no longer exists.", key.ToString());
        }

        var what = result.Steps.Count == 0
            ? $"{result.Key} left in {result.From}"
            : $"{result.Key} moved from {result.From} to {string.Join(" to ", result.Steps)}";
        return (WebhookDeliveryStatuses.Processed, Recorded(pullRequest, result.Key, what), result.Key);
    }

    /// <summary>
    /// The stage a webhook means for the item; <c>null</c> when it moves nothing (a draft conversion, an edit, a merge
    /// into a branch other than the done branch).
    /// </summary>
    internal static DevelopmentStage? Stage(WebhookEvent webhookEvent, string doneBranch)
    {
        if (webhookEvent.Event == WebhookEvent.PushEvent)
        {
            return DevelopmentStage.Started;
        }

        var pullRequest = webhookEvent.PullRequest;
        return webhookEvent.Action switch
        {
            "opened" or "reopened" => pullRequest is { Draft: true } ? DevelopmentStage.Started : DevelopmentStage.InReview,
            "ready_for_review" => DevelopmentStage.InReview,
            "closed" when pullRequest is { Merged: true } => pullRequest.BaseBranch == doneBranch ? DevelopmentStage.Merged : null,
            "closed" => DevelopmentStage.Closed,
            _ => null,
        };
    }

    /// <summary>
    /// Adds or updates the item's copy of the pull request (saved with the delivery); <c>false</c> when the stored copy is
    /// newer than this event, which is then too old to act on.
    /// </summary>
    private async Task<bool> RecordAsync(
        WebhookEvent webhookEvent, WebhookPullRequest pullRequest, ProjectRepository link, Guid workItemId, CancellationToken cancellationToken)
    {
        var repositoryId = webhookEvent.RepositoryId;
        var number = pullRequest.Number;
        var row = await db.PullRequests.FirstOrDefaultAsync(p => p.RepositoryId == repositoryId && p.Number == number, cancellationToken);
        if (row is not null && row.GitHubUpdatedAt > pullRequest.UpdatedAt)
        {
            return false;
        }

        if (row is null)
        {
            row = new LinkedPullRequest
            {
                Id = Guid.CreateVersion7(time.GetUtcNow()),
                OrgId = link.OrgId,
                RepositoryId = repositoryId,
                Number = number,
            };
            db.PullRequests.Add(row);
        }

        row.LinkId = link.Id;
        row.ProjectId = link.ProjectId;
        row.WorkItemId = workItemId;
        row.Repository = TextFit.Cut(webhookEvent.Repository, ProjectRepository.RepositoryMaxLength);
        row.Title = TextFit.Cut(pullRequest.Title, LinkedPullRequest.TitleMaxLength);
        row.Url = TextFit.Cut(pullRequest.Url, LinkedPullRequest.UrlMaxLength);
        row.State = LinkedPullRequestStates.Of(pullRequest.Open, pullRequest.Draft, pullRequest.Merged);
        row.HeadBranch = TextFit.Cut(webhookEvent.Branch, BranchName.MaxLength);
        row.BaseBranch = TextFit.Cut(pullRequest.BaseBranch, BranchName.MaxLength);
        row.GitHubUpdatedAt = pullRequest.UpdatedAt;
        return true;
    }

    /// <summary>
    /// A pull request that no longer names an item of a linked project (its title was edited, say) leaves the item page,
    /// unless the stored copy is newer than this event. Saved with the delivery.
    /// </summary>
    private async Task ForgetAsync(WebhookEvent webhookEvent, CancellationToken cancellationToken)
    {
        if (webhookEvent.PullRequest is not { } pullRequest)
        {
            return;
        }

        var repositoryId = webhookEvent.RepositoryId;
        var number = pullRequest.Number;
        var row = await db.PullRequests.FirstOrDefaultAsync(p => p.RepositoryId == repositoryId && p.Number == number, cancellationToken);
        if (row is not null && row.GitHubUpdatedAt <= pullRequest.UpdatedAt)
        {
            db.PullRequests.Remove(row);
        }
    }

    private Task<bool> AnotherOpenAsync(Guid workItemId, long repositoryId, int number, CancellationToken cancellationToken)
        => db.PullRequests.AsNoTracking().AnyAsync(
            p => p.WorkItemId == workItemId
                && !(p.RepositoryId == repositoryId && p.Number == number)
                && (p.State == LinkedPullRequestStates.Open || p.State == LinkedPullRequestStates.Draft),
            cancellationToken);

    private static string Recorded(WebhookPullRequest? pullRequest, string key, string what)
        => pullRequest is null ? $"{what}." : $"Pull request #{pullRequest.Number} recorded on {key}; {what}.";

    private static (string, string, string?) Ignored(string detail, string? key = null)
        => (WebhookDeliveryStatuses.Ignored, detail, key);

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Processing GitHub webhook delivery {DeliveryId} failed (attempt {Attempts})")]
    private static partial void LogDeliveryFailed(ILogger logger, Guid deliveryId, int attempts, Exception exception);
}
