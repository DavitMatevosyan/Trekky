using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Edits;
using Trekky.SharedKernel;

namespace Trekky.Modules.GitHub.Api.Endpoints;

/// <summary>
/// Drafts of docs and their submission as pull requests, under /api/v1/projects/{projectId}/docs (TREK-76, ADR-0035).
/// Drafts belong to the signed-in user: nobody else can read, save or submit them.
/// </summary>
internal static class DocEditEndpoints
{
    /// <summary>The <c>reason</c> of a 409 when the doc changed on GitHub since the draft's base version.</summary>
    public const string DocChangedReason = "docChanged";

    /// <summary>The <c>reason</c> of a 409 when the project's docs branch is gone from GitHub.</summary>
    public const string BranchMissingReason = "branchMissing";

    /// <summary>The <c>reason</c> of a 409 when the draft is being submitted already (a double click, another window).</summary>
    public const string SubmittingReason = "submitting";

    /// <summary>The <c>reason</c> of a 409 when a move's new path is taken (TREK-131).</summary>
    public const string TargetExistsReason = "targetExists";

    /// <summary>The <c>reason</c> of a 409 when the same move already waits in an open pull request (TREK-131).</summary>
    public const string MoveOpenReason = "moveOpen";

    public static IEndpointRouteBuilder MapDocEditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var docs = endpoints.MapGroup("/projects/{projectId:guid}/docs")
            .WithTags("Docs")
            // Edits open pull requests on GitHub, and the assistant has no tool for them (ADR-0045).
            .RefuseAssistantToken()
            .AddEndpointFilter(GitHubUnavailableFilter.InvokeAsync)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        docs.MapGet("/drafts", async (Guid projectId, IDocEditService service, ClaimsPrincipal principal, CancellationToken cancellationToken)
                => UserId(principal) is { } userId
                    ? (IResult)TypedResults.Ok(await service.ListDraftsAsync(projectId, userId, cancellationToken))
                    : TypedResults.Unauthorized())
            .WithName("ListDocDrafts")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Your drafts in the project, most recently saved first")
            .Produces<DocDraftList>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        docs.MapPost("/drafts", CreateAsync)
            .WithName("CreateDocDraft")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Start a draft of a doc, or of a new one")
            .WithDescription("baseBlobSha is the doc's ETag when it was opened, or null for a new doc. 409 with draftId when you "
                + "already have a draft of this doc. Sends the ETag for saves.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        docs.MapGet("/drafts/{draftId:guid}", async (Guid projectId, Guid draftId, IDocEditService service, ClaimsPrincipal principal,
                    HttpResponse response, CancellationToken cancellationToken) =>
                {
                    if (UserId(principal) is not { } userId)
                    {
                        return (IResult)TypedResults.Unauthorized();
                    }

                    var draft = await service.GetDraftAsync(projectId, draftId, userId, cancellationToken);
                    if (draft is null)
                    {
                        return DraftNotFound();
                    }

                    response.Headers.ETag = draft.ETag;
                    return TypedResults.Ok(draft.Draft);
                })
            .WithName("GetDocDraft")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("One of your drafts, with its ETag")
            .Produces<DocDraftView>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        docs.MapPut("/drafts/{draftId:guid}", SaveAsync)
            .WithName("SaveDocDraft")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Save a draft's text and base version")
            .WithDescription("Needs If-Match with the draft's ETag (428 without, 412 when it was saved elsewhere since, with the "
                + "current ETag). After merging a conflicting change, send that change's SHA as baseBlobSha.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .ProducesValidationProblem();

        docs.MapDelete("/drafts/{draftId:guid}", async (Guid projectId, Guid draftId, IDocEditService service, ClaimsPrincipal principal,
                    CancellationToken cancellationToken) =>
                {
                    if (UserId(principal) is not { } userId)
                    {
                        return (IResult)TypedResults.Unauthorized();
                    }

                    return await service.DiscardDraftAsync(projectId, draftId, userId, cancellationToken) == DocEditOutcome.Ok
                        ? TypedResults.NoContent()
                        : DraftNotFound();
                })
            .WithName("DiscardDocDraft")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Discard one of your drafts")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        docs.MapPost("/drafts/{draftId:guid}/submit", SubmitAsync)
            .WithName("SubmitDocDraft")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Submit a draft as a pull request")
            .WithDescription("Creates the branch docs/<slug>-<short id> from the project's branch, commits only this doc as the "
                + "Trekky app with you as co-author, and opens a pull request with the summary and a link back to Trekky. "
                + "409 with reason docChanged, currentBlobSha and currentContent when the doc changed on GitHub since the "
                + "draft's base version: merge, save the draft with that SHA, and submit again; 409 with reason submitting while "
                + "another submit of it runs. 422 when nothing changed. draftKept is true when the draft was saved again during "
                + "the submit and so kept.")
            .Produces<SubmittedDocEdit>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        docs.MapPost("/moves", MoveAsync)
            .WithName("MoveDoc")
            .RequireAuthorization(TrekkyPolicies.EditWork)
            .WithSummary("Rename or move a doc inside the docs folder as a pull request")
            .WithDescription("Creates the branch docs/<slug>-<short id> with one commit, made as the Trekky app with you as "
                + "co-author, that adds the doc at newPath and deletes it at path, and opens a pull request with the summary. "
                + "baseBlobSha is the doc's ETag when it was opened. 409 with reason docChanged and currentBlobSha (null when "
                + "deleted) when the doc changed on GitHub since; targetExists when something is at newPath; branchMissing; "
                + "moveOpen with pullRequest when the same move already waits in an open pull request; submitting while "
                + "another request is moving the same doc. Once Trekky sees the "
                + "pull request merged, links to the doc follow it to newPath.")
            .Produces<DocPullRequest>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        docs.MapGet("/pull-requests", async (Guid projectId, [FromQuery] string? path, IDocEditService service,
                    CancellationToken cancellationToken) =>
                {
                    var (outcome, list) = await service.ListPullRequestsAsync(projectId, path ?? string.Empty, cancellationToken);
                    return list is not null ? (IResult)TypedResults.Ok(list) : Problem(outcome);
                })
            .WithName("ListDocPullRequests")
            .RequireAuthorization(TrekkyPolicies.ReadWork)
            .WithSummary("The pull requests submitted for a doc, newest first, with their state")
            .WithDescription("States older than a minute are read again from GitHub; when GitHub can't be reached, the last "
                + "known ones are sent. checksReadable is false while the Trekky app lacks the Checks permission.")
            .Produces<DocPullRequestList>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<IResult> CreateAsync(
        Guid projectId,
        CreateDocDraftRequest request,
        IValidator<CreateDocDraftRequest> validator,
        IDocEditService service,
        ClaimsPrincipal principal,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (UserId(principal) is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var result = await service.CreateDraftAsync(projectId, request, userId, cancellationToken);
        if (result.Outcome == DocEditOutcome.Created && result.Draft is { } draft)
        {
            response.Headers.ETag = draft.ETag;
            return TypedResults.Created($"/api/v1/projects/{projectId}/docs/drafts/{draft.Draft.Id}", draft.Draft);
        }

        if (result.Outcome == DocEditOutcome.DraftExists)
        {
            return TypedResults.Problem(
                title: "Draft exists",
                detail: "You already have a draft of this doc. Open it to continue, or discard it first.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["draftId"] = result.ExistingDraftId });
        }

        return Problem(result.Outcome);
    }

    private static async Task<IResult> SaveAsync(
        Guid projectId,
        Guid draftId,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        SaveDocDraftRequest request,
        IValidator<SaveDocDraftRequest> validator,
        IDocEditService service,
        ClaimsPrincipal principal,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (UserId(principal) is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var result = await service.SaveDraftAsync(projectId, draftId, request, ifMatch, userId, cancellationToken);
        if (result.Draft is { } draft)
        {
            // A stale save also sends the current ETag, to save again after reloading.
            response.Headers.ETag = draft.ETag;
        }

        return result.Outcome switch
        {
            DocEditOutcome.Ok => TypedResults.Ok(result.Draft!.Draft),
            DocEditOutcome.NotFound => DraftNotFound(),
            DocEditOutcome.IfMatchRequired => TypedResults.Problem(
                title: "If-Match required",
                detail: "Send the draft's ETag from your last read or save in If-Match.",
                statusCode: StatusCodes.Status428PreconditionRequired),
            DocEditOutcome.Stale => TypedResults.Problem(
                title: "Draft changed",
                detail: "This draft was saved in another window since you opened it. Reload it to continue.",
                statusCode: StatusCodes.Status412PreconditionFailed),
            _ => Problem(result.Outcome),
        };
    }

    private static async Task<IResult> SubmitAsync(
        Guid projectId,
        Guid draftId,
        SubmitDocDraftRequest request,
        IValidator<SubmitDocDraftRequest> validator,
        IDocEditService service,
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        if (UserId(principal) is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var result = await service.SubmitAsync(projectId, draftId, request, userId, cancellationToken);
        return result.Outcome switch
        {
            DocEditOutcome.Created => TypedResults.Created(
                $"/api/v1/projects/{projectId}/docs/pull-requests?path={Uri.EscapeDataString(result.PullRequest!.Path)}",
                new SubmittedDocEdit(result.PullRequest, result.DraftKept)),
            DocEditOutcome.Submitting => TypedResults.Problem(
                title: "Already submitting",
                detail: "This draft is being submitted already. Wait for that to finish.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["reason"] = SubmittingReason }),
            DocEditOutcome.NotFound => DraftNotFound(),
            DocEditOutcome.Conflict => TypedResults.Problem(
                title: "Doc changed on GitHub",
                detail: "Someone changed this doc since you started editing. Merge their version with yours, then submit again.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["reason"] = DocChangedReason,
                    ["currentBlobSha"] = result.CurrentBlobSha,
                    ["currentContent"] = result.CurrentContent,
                }),
            DocEditOutcome.NoChanges => TypedResults.Problem(
                title: "Nothing changed",
                detail: "The draft is the same as the doc on GitHub, so there is nothing to submit.",
                statusCode: StatusCodes.Status422UnprocessableEntity),
            DocEditOutcome.BranchMissing => BranchMissing(),
            _ => Problem(result.Outcome),
        };
    }

    private static async Task<IResult> MoveAsync(
        Guid projectId,
        MoveDocRequest request,
        IValidator<MoveDocRequest> validator,
        IDocEditService service,
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        if (UserId(principal) is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var result = await service.MoveAsync(projectId, request, userId, cancellationToken);
        return result.Outcome switch
        {
            DocEditOutcome.Created => TypedResults.Created(
                $"/api/v1/projects/{projectId}/docs/pull-requests?path={Uri.EscapeDataString(result.PullRequest!.Path)}",
                result.PullRequest),
            DocEditOutcome.Conflict => TypedResults.Problem(
                title: "Doc changed on GitHub",
                detail: "Someone changed or moved this doc since you opened it. Open it again, then move it.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["reason"] = DocChangedReason,
                    ["currentBlobSha"] = result.CurrentBlobSha,
                }),
            DocEditOutcome.TargetExists => TypedResults.Problem(
                title: "Path taken",
                detail: "There is already a file or folder at the new path. Pick another.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["reason"] = TargetExistsReason }),
            DocEditOutcome.Submitting => TypedResults.Problem(
                title: "Already moving",
                detail: "This doc is being moved already. Wait for that to finish.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["reason"] = SubmittingReason }),
            DocEditOutcome.MoveOpen => TypedResults.Problem(
                title: "Move already submitted",
                detail: "This move already waits in an open pull request.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["reason"] = MoveOpenReason, ["pullRequest"] = result.PullRequest }),
            DocEditOutcome.BranchMissing => BranchMissing(),
            _ => Problem(result.Outcome),
        };
    }

    private static ProblemHttpResult BranchMissing()
        => TypedResults.Problem(
            title: "Docs branch missing",
            detail: "The project's docs branch no longer exists on GitHub. An Admin can pick another in project settings.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["reason"] = BranchMissingReason });

    private static Guid? UserId(ClaimsPrincipal principal)
        => Guid.TryParse(principal.FindFirstValue(TrekkyClaimTypes.Subject), out var userId) ? userId : null;

    private static ProblemHttpResult DraftNotFound()
        => TypedResults.Problem(title: "Draft not found", statusCode: StatusCodes.Status404NotFound);

    private static ProblemHttpResult Problem(DocEditOutcome outcome) => outcome switch
    {
        DocEditOutcome.NotConfigured => GitHubProblems.NotConfigured(),
        DocEditOutcome.NotLinked => TypedResults.Problem(title: "No GitHub repository linked", statusCode: StatusCodes.Status404NotFound),
        DocEditOutcome.InstallationGone => GitHubProblems.InstallationGone(),
        _ => throw new InvalidOperationException($"Unhandled outcome {outcome}."),
    };
}
