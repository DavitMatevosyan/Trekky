namespace Trekky.Modules.GitHub.Domain;

/// <summary>
/// One webhook delivery from GitHub that reached an organization (TREK-79, ADR-0046). GitHub's delivery id makes a
/// redelivered event change nothing, and the rows are the admin log of what Trekky did with each event.
/// </summary>
internal sealed class WebhookDelivery
{
    public const string EntityType = "github_webhook_delivery";

    public const int EventMaxLength = 40;

    public const int ActionMaxLength = 40;

    public const int DetailMaxLength = 500;

    /// <summary>Attempts after which a failing delivery is given up and shown as failed.</summary>
    public const int MaxAttempts = 5;

    public Guid Id { get; init; }

    public Guid OrgId { get; init; }

    /// <summary>GitHub's <c>X-GitHub-Delivery</c>; the same on a redelivery.</summary>
    public Guid DeliveryId { get; init; }

    /// <summary><c>X-GitHub-Event</c>: <c>pull_request</c> or <c>push</c>.</summary>
    public string Event { get; init; } = string.Empty;

    /// <summary>The pull request action (<c>opened</c>, <c>closed</c>, …), or <c>created</c> for a new branch.</summary>
    public string Action { get; init; } = string.Empty;

    public long RepositoryId { get; init; }

    /// <summary><c>owner/name</c> as GitHub sent it.</summary>
    public string Repository { get; init; } = string.Empty;

    public int? PullRequest { get; init; }

    /// <summary>The pull request's head branch, or the pushed branch.</summary>
    public string Branch { get; init; } = string.Empty;

    /// <summary>The work item key found in the branch or title, once processed.</summary>
    public string? WorkItemKey { get; set; }

    /// <summary>One of <see cref="WebhookDeliveryStatuses"/>.</summary>
    public string Status { get; set; } = WebhookDeliveryStatuses.Pending;

    /// <summary>What was done, why it was ignored, or the last error.</summary>
    public string? Detail { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset ReceivedAt { get; init; }

    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Text cut to fit <see cref="DetailMaxLength"/>.</summary>
    public static string Fit(string detail) => TextFit.Ellipsis(detail, DetailMaxLength);
}
