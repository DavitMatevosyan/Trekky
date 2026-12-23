using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Webhooks;
using Trekky.SharedKernel;

namespace Trekky.Modules.GitHub.Api.Endpoints;

/// <summary>
/// GitHub's webhooks (TREK-79, ADR-0045): the endpoint GitHub posts pull request and push events to, the admin log of
/// what Trekky did with them, and each work item's pull requests.
/// </summary>
internal static class WebhookEndpoints
{
    /// <summary>
    /// The largest body read. A pull request event is tens of kilobytes; GitHub caps payloads at 25 MB, but a push that
    /// creates a branch with that many commits is not one Trekky needs to read.
    /// </summary>
    public const int MaxBodyBytes = 1024 * 1024;

    public const int DefaultDeliveryPageSize = 50;

    public const int MaxDeliveryPageSize = 100;

    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/github/webhooks", (HttpRequest request, IWebhookSignature signature, IWebhookReceiver receiver,
                    CancellationToken cancellationToken)
                => ReceiveAsync(request, signature, receiver, cancellationToken))
            .WithName("ReceiveGitHubWebhook")
            .WithTags("GitHub")
            .AllowAnonymous()
            .WithMetadata(new WebhookBodySizeLimit())
            .WithSummary("GitHub posts the Trekky app's webhooks here")
            .WithDescription("Not for people: GitHub signs each body with the app's webhook secret (X-Hub-Signature-256), and "
                + "anything unsigned or wrongly signed answers 401 before the body is read as JSON. pull_request and push "
                + "(branch created) events of a repository linked to a project are queued (202) and move the work item the "
                + "branch or title names; a redelivery answers 200 and changes nothing; ping answers 200; other events 204. "
                + "503 when the server has no webhook secret.")
            .Accepts<object>("application/json")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        endpoints.MapGet("/github/webhook-deliveries", (string? cursor, int? limit, IWebhookLog log, CancellationToken cancellationToken)
                => ListDeliveriesAsync(cursor, limit, log, cancellationToken))
            .WithName("ListGitHubWebhookDeliveries")
            .WithTags("GitHub")
            .RequireAuthorization(TrekkyPolicies.ManageProjects)
            .WithSummary("The webhooks GitHub sent and what Trekky did with each, newest first")
            .WithDescription($"Admins and Owners. limit 1 to {MaxDeliveryPageSize} (default {DefaultDeliveryPageSize}); pass "
                + "nextCursor as cursor for older ones. A failed delivery is retried up to 5 times, then shown as failed.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        endpoints.MapGet("/work-items/{workItemId:guid}/pull-requests", (Guid workItemId, IWebhookLog log, CancellationToken cancellationToken)
                => ListPullRequestsAsync(workItemId, log, cancellationToken))
            .WithName("ListWorkItemPullRequests")
            .WithTags("GitHub")
            .RequireAuthorization(TrekkyPolicies.ReadWork)
            .WithSummary("The pull requests whose branch or title names the item, newest first")
            .WithDescription("As GitHub's webhooks last described them: open, draft, merged or closed.")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<Results<Ok, Accepted, NoContent, ProblemHttpResult>> ReceiveAsync(
        HttpRequest request, IWebhookSignature signature, IWebhookReceiver receiver, CancellationToken cancellationToken)
    {
        if (!signature.IsConfigured)
        {
            return TypedResults.Problem(
                title: "GitHub webhooks are not set up",
                detail: "This Trekky server has no webhook secret.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (request.ContentLength > MaxBodyBytes || await ReadBodyAsync(request, cancellationToken) is not { } body)
        {
            return TypedResults.Problem(title: "Webhook body too large", statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        // Nothing in the body or the other headers is trusted before this.
        if (!signature.IsValid(body.Span, request.Headers["X-Hub-Signature-256"].ToString()))
        {
            return TypedResults.Problem(title: "Invalid signature", statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!Guid.TryParse(request.Headers["X-GitHub-Delivery"].ToString(), out var deliveryId))
        {
            return TypedResults.Problem(title: "X-GitHub-Delivery must be a GUID", statusCode: StatusCodes.Status400BadRequest);
        }

        var (outcome, webhookEvent) = WebhookPayload.Read(request.Headers["X-GitHub-Event"].ToString(), body);
        switch (outcome)
        {
            case WebhookParseOutcome.Ping:
                return TypedResults.Ok();
            case WebhookParseOutcome.NotRelevant:
                return TypedResults.NoContent();
            case WebhookParseOutcome.Malformed:
                return TypedResults.Problem(title: "Not a webhook body Trekky can read", statusCode: StatusCodes.Status400BadRequest);
        }

        return await receiver.ReceiveAsync(deliveryId, webhookEvent!, cancellationToken) switch
        {
            WebhookReceiveOutcome.Duplicate => TypedResults.Ok(),
            WebhookReceiveOutcome.Queued or WebhookReceiveOutcome.Ignored or WebhookReceiveOutcome.UnknownInstallation
                => TypedResults.Accepted((string?)null),
            var other => throw new InvalidOperationException($"Unhandled outcome {other}."),
        };
    }

    /// <summary>A chunk of the body; -1 when Kestrel refused the rest for its size (<see cref="WebhookBodySizeLimit"/>).</summary>
    private static async Task<int> ReadChunkAsync(HttpRequest request, byte[] chunk, CancellationToken cancellationToken)
    {
        try
        {
            return await request.Body.ReadAsync(chunk, cancellationToken);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return -1;
        }
    }

    /// <summary>The body, or <c>null</c> when it is longer than <see cref="MaxBodyBytes"/> (a chunked body has no length up front).</summary>
    private static async Task<ReadOnlyMemory<byte>?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await ReadChunkAsync(request, chunk, cancellationToken)) != 0)
        {
            if (read < 0 || buffer.Length + read > MaxBodyBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static async Task<Results<Ok<WebhookDeliveryPage>, ProblemHttpResult>> ListDeliveriesAsync(
        string? cursor, int? limit, IWebhookLog log, CancellationToken cancellationToken)
    {
        Guid? before = null;
        if (cursor is not null)
        {
            if (!Guid.TryParseExact(cursor, "N", out var parsed))
            {
                return TypedResults.Problem(title: "Invalid cursor", statusCode: StatusCodes.Status400BadRequest);
            }

            before = parsed;
        }

        if (limit is < 1 or > MaxDeliveryPageSize)
        {
            return TypedResults.Problem(
                title: "Invalid limit", detail: $"limit must be 1 to {MaxDeliveryPageSize}.", statusCode: StatusCodes.Status400BadRequest);
        }

        return TypedResults.Ok(await log.ListDeliveriesAsync(before, limit ?? DefaultDeliveryPageSize, cancellationToken));
    }

    private static async Task<Results<Ok<WorkItemPullRequestList>, ProblemHttpResult>> ListPullRequestsAsync(
        Guid workItemId, IWebhookLog log, CancellationToken cancellationToken)
        => await log.ListPullRequestsAsync(workItemId, cancellationToken) is { } list
            ? TypedResults.Ok(list)
            : TypedResults.Problem(title: "Work item not found", statusCode: StatusCodes.Status404NotFound);
}
