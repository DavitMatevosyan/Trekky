using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Trekky.Modules.Links.Application.Contracts;
using Trekky.Modules.Links.Application.DocLinks;
using Trekky.SharedKernel;

namespace Trekky.Modules.Links.Api.Endpoints;

/// <summary>Links between work items and docs under /api/v1 (TREK-78, ADR-0043).</summary>
internal static class DocLinkEndpoints
{
    public static IEndpointRouteBuilder MapDocLinkEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var links = endpoints.MapGroup(string.Empty)
            .WithTags("Doc links")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        links.MapGet("/work-items/{workItemId:guid}/doc-links", (Guid workItemId, IDocLinkService service,
                    CancellationToken cancellationToken)
                => ListForWorkItemAsync(workItemId, service, cancellationToken))
            .WithName("ListWorkItemDocLinks")
            .RequireAuthorization(TrekkyPolicies.ReadWork)
            .WithSummary("The docs linked to a work item, by path")
            .WithDescription("Each link says whether its doc is still on the project's branch: state ok, missing (deleted "
                + "or renamed on GitHub: a broken link) or unknown (the docs could not be checked; see docs).")
            .ProducesProblem(StatusCodes.Status404NotFound);

        links.MapPost("/work-items/{workItemId:guid}/doc-links", (Guid workItemId, LinkDocRequest request,
                    IValidator<LinkDocRequest> validator, IDocLinkService service, ClaimsPrincipal principal,
                    CancellationToken cancellationToken)
                => LinkAsync(workItemId, request, validator, service, principal, cancellationToken))
            .WithName("LinkDocToWorkItem")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Links a doc of the item's project to the item")
            .WithDescription("path is inside the project's docs folder, e.g. guide/setup.md, and must be a Markdown file "
                + "on the branch now. 409 when it is linked already or the project has no docs repository; 422 when the "
                + "item has 50 doc links.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        links.MapDelete("/work-items/{workItemId:guid}/doc-links/{linkId:guid}", (Guid workItemId, Guid linkId,
                    IDocLinkService service, ClaimsPrincipal principal, CancellationToken cancellationToken)
                => UnlinkAsync(workItemId, linkId, service, principal, cancellationToken))
            .WithName("UnlinkDocFromWorkItem")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Removes a doc link from a work item")
            .WithDescription("Answers with when it was removed: the time of its WorkItemDocUnlinked event.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        links.MapGet("/projects/{projectId:guid}/doc-links", (Guid projectId, [FromQuery] string? path, [FromQuery] int? limit,
                    [FromQuery] string? cursor, IValidator<DocWorkItemsQuery> validator, IDocLinkService service,
                    CancellationToken cancellationToken)
                => ListForDocAsync(projectId, new DocWorkItemsQuery(path, limit, cursor), validator, service, cancellationToken))
            .WithName("ListDocWorkItems")
            .RequireAuthorization(TrekkyPolicies.ReadWork)
            .WithSummary("The work items linked to one doc of the project")
            .WithDescription("path is inside the project's docs folder, e.g. guide/setup.md. Oldest link first, limit 1-100 "
                + "(default 50) with cursor pagination; items come with their key, type, status and title as they are now.")
            .ProducesValidationProblem();

        return endpoints;
    }

    private static async Task<Results<Ok<DocLinkList>, ProblemHttpResult>> ListForWorkItemAsync(
        Guid workItemId, IDocLinkService service, CancellationToken cancellationToken)
        => await service.ListForWorkItemAsync(workItemId, cancellationToken) is { } list
            ? TypedResults.Ok(list)
            : WorkItemNotFound();

    private static async Task<Results<Created<DocLink>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> LinkAsync(
        Guid workItemId,
        LinkDocRequest request,
        IValidator<LinkDocRequest> validator,
        IDocLinkService service,
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(principal.FindFirstValue(TrekkyClaimTypes.Subject), out var actorId))
        {
            return TypedResults.Unauthorized();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var result = await service.LinkAsync(workItemId, request.Path!, actorId, cancellationToken);
        return result.Outcome switch
        {
            DocLinkOutcome.Linked => TypedResults.Created($"/api/v1/work-items/{workItemId}/doc-links/{result.Link!.Id}", result.Link),
            DocLinkOutcome.WorkItemNotFound => WorkItemNotFound(),
            DocLinkOutcome.DocNotFound => TypedResults.Problem(
                title: "Doc not found",
                detail: "There is no such doc in the project's docs folder.",
                statusCode: StatusCodes.Status404NotFound),
            DocLinkOutcome.DocsNotLinked => TypedResults.Problem(
                title: "No docs repository linked",
                detail: "Link a GitHub repository to the project in its settings before linking docs.",
                statusCode: StatusCodes.Status409Conflict),
            DocLinkOutcome.AlreadyLinked => TypedResults.Problem(
                title: "Doc already linked",
                detail: "This doc is linked to the item already.",
                statusCode: StatusCodes.Status409Conflict),
            DocLinkOutcome.TooManyLinks => TypedResults.Problem(
                title: "Too many doc links",
                detail: "A work item can link at most 50 docs. Remove one first.",
                statusCode: StatusCodes.Status422UnprocessableEntity),
            DocLinkOutcome.DocsUnavailable => TypedResults.Problem(
                title: "GitHub unavailable",
                detail: "GitHub cannot be reached right now, so the doc cannot be checked. Try again in a moment.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => throw new InvalidOperationException($"Unhandled outcome {result.Outcome}."),
        };
    }

    private static async Task<Results<Ok<RemovedDocLink>, ProblemHttpResult, UnauthorizedHttpResult>> UnlinkAsync(
        Guid workItemId, Guid linkId, IDocLinkService service, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(principal.FindFirstValue(TrekkyClaimTypes.Subject), out var actorId))
        {
            return TypedResults.Unauthorized();
        }

        return await service.UnlinkAsync(workItemId, linkId, actorId, cancellationToken) is { } removed
            ? TypedResults.Ok(removed)
            : TypedResults.Problem(title: "Doc link not found", statusCode: StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<LinkedWorkItemPage>, ValidationProblem>> ListForDocAsync(
        Guid projectId, DocWorkItemsQuery query, IValidator<DocWorkItemsQuery> validator, IDocLinkService service,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        LinkCursor.TryDecode(query.Cursor, out var after);
        return TypedResults.Ok(await service.ListForDocAsync(
            projectId, query.Path!, query.Limit ?? LinkCursor.DefaultLimit, after, cancellationToken));
    }

    private static ProblemHttpResult WorkItemNotFound()
        => TypedResults.Problem(title: "Work item not found", statusCode: StatusCodes.Status404NotFound);
}
