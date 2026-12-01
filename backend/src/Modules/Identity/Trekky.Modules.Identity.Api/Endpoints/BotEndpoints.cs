using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using Trekky.Modules.Identity.Application.Bots;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Application.Members;
using Trekky.SharedKernel;

namespace Trekky.Modules.Identity.Api.Endpoints;

/// <summary>
/// Bot accounts (TREK-49, ADR-0036) under /api/v1/bots, all ManageMembers: Admins and Owners add bots and issue or revoke
/// their secrets, within <c>MemberRules</c>. A bot then appears in <c>GET /members</c> with kind <c>bot</c>, and its role
/// is changed and it is removed there, like a person.
/// </summary>
internal static class BotEndpoints
{
    internal const string RoleNotAllowedMessage = "Only an Owner can add Admin bots or change their secrets.";
    internal const string NotFoundMessage = "There is no such bot in your organization.";

    public static IEndpointRouteBuilder MapBotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var bots = endpoints.MapGroup("/bots")
            .WithTags("Bots")
            .RequireAuthorization(TrekkyPolicies.ManageMembers)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        bots.MapPost("/", CreateAsync)
            .WithName("CreateBot")
            .WithSummary("Add a bot member with a name and a role (member if omitted); returns its client id and secret, once (TREK-49)")
            .WithDescription(
                "Admins add Member and Viewer bots; only an Owner adds Admin bots (403). A bot is never an Owner. The bot gets " +
                "tokens at /connect/token with grant_type=client_credentials; Trekky keeps only a hash of the secret. Records BotCreated.");

        bots.MapPost("/{userId:guid}/secret", IssueSecretAsync)
            .WithName("IssueBotSecret")
            .WithSummary("Give a bot a new secret, returned once; the old secret and the bot's tokens stop working (TREK-49)")
            .WithDescription("Also issues a secret again after a revoke. Records BotSecretIssued.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        bots.MapDelete("/{userId:guid}/secret", RevokeSecretAsync)
            .WithName("RevokeBotSecret")
            .WithSummary("Revoke a bot's secret: it gets no more tokens and its tokens stop working; it stays a member (TREK-49)")
            .WithDescription("Revoking a bot that has no secret changes nothing. Records BotSecretRevoked.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<Results<Created<CreatedBot>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> CreateAsync(
        CreateBotRequest request,
        IValidator<CreateBotRequest> validator,
        IBotService bots,
        ClaimsPrincipal principal,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (Actor(principal) is not { } actor)
        {
            return TypedResults.Unauthorized();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var (outcome, created) = await bots.CreateAsync(
            request.DisplayName!, request.Role ?? TrekkyRoles.Member, actor, cancellationToken);
        if (outcome != BotOutcome.Done || created is null)
        {
            return OutcomeProblem(outcome);
        }

        NoStore(response);
        return TypedResults.Created((string?)null, created);
    }

    private static async Task<Results<Ok<BotSecretIssued>, ProblemHttpResult, UnauthorizedHttpResult>> IssueSecretAsync(
        Guid userId, IBotService bots, ClaimsPrincipal principal, HttpResponse response, CancellationToken cancellationToken)
    {
        if (Actor(principal) is not { } actor)
        {
            return TypedResults.Unauthorized();
        }

        var (outcome, issued) = await bots.IssueSecretAsync(userId, actor, cancellationToken);
        if (outcome != BotOutcome.Done || issued is null)
        {
            return OutcomeProblem(outcome);
        }

        NoStore(response);
        return TypedResults.Ok(issued);
    }

    private static async Task<Results<NoContent, ProblemHttpResult, UnauthorizedHttpResult>> RevokeSecretAsync(
        Guid userId, IBotService bots, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (Actor(principal) is not { } actor)
        {
            return TypedResults.Unauthorized();
        }

        var outcome = await bots.RevokeSecretAsync(userId, actor, cancellationToken);
        return outcome == BotOutcome.Done ? TypedResults.NoContent() : OutcomeProblem(outcome);
    }

    /// <summary>A secret must not be kept by a browser or proxy cache (RFC 9111), as for token responses (RFC 6749 §5.1).</summary>
    private static void NoStore(HttpResponse response) => response.Headers[HeaderNames.CacheControl] = "no-store";

    private static MemberActor? Actor(ClaimsPrincipal principal)
        => Guid.TryParse(principal.FindFirstValue(TrekkyClaimTypes.Subject), out var userId)
            ? new MemberActor(userId)
            : null;

    private static ProblemHttpResult OutcomeProblem(BotOutcome outcome) => outcome switch
    {
        BotOutcome.NotFound => TypedResults.Problem(title: "Bot not found", detail: NotFoundMessage, statusCode: StatusCodes.Status404NotFound),
        BotOutcome.RoleNotAllowed => TypedResults.Problem(
            title: "Role not allowed", detail: RoleNotAllowedMessage, statusCode: StatusCodes.Status403Forbidden),
        _ => throw new InvalidOperationException($"No problem response for {outcome}."),
    };
}
