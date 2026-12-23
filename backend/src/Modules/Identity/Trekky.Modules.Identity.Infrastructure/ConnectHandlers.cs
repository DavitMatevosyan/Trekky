using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Trekky.Modules.Identity.Domain;
using Trekky.Modules.Identity.Persistence;
using Trekky.SharedKernel;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>
/// Passthrough handlers for OpenIddict's authorization and token endpoints (ADR-0003). OpenIddict validates the
/// protocol (client, redirect URI, PKCE, codes, refresh-token rotation); these decide who the user is and which
/// claims they get. Revocation, discovery and JWKS are served by OpenIddict itself. The Api project maps the routes. Bots
/// (TREK-49, ADR-0036) get their tokens here with client credentials, with the same claims as a person's.
/// </summary>
internal sealed class ConnectHandlers(
    UserManager<User> users,
    SignInManager<User> signIn,
    MembershipReader memberships,
    IdentityDbContext db,
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations)
{
    /// <summary>The web app's login page; it continues to <c>returnTo</c> once the user is logged in.</summary>
    public const string LoginPath = "/login";

    /// <summary>How long an assistant token lasts (ADR-0045): the desktop app asks for a new one for every turn.</summary>
    public static readonly TimeSpan AssistantTokenLifetime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Issues an authorization code for the user logged in with the session cookie. Without a session, an interactive
    /// request (no <c>prompt=none</c>, e.g. the desktop app in the system browser, ADR-0019) goes to the web app's login
    /// page and comes back here after login; a silent one gets login_required.
    /// </summary>
    public async Task<Results<SignInHttpResult, ForbidHttpResult, RedirectHttpResult>> AuthorizeAsync(HttpContext http, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);

        var request = http.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        // Login happens in the web app (POST /api/v1/auth/login sets the session cookie); there is no
        // server-rendered login page. The security stamp is checked on every call, so a cookie from before logout
        // stops working at once.
        var session = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var user = session.Succeeded ? await signIn.ValidateSecurityStampAsync(session.Principal) : null;
        if (user is null || !await signIn.CanSignInAsync(user))
        {
            // Only a GET request can be repeated from a URL; a POST's parameters are in its body.
            if (request.HasPromptValue(PromptValues.None) || !HttpMethods.IsGet(http.Request.Method))
            {
                return Forbid(Errors.LoginRequired, "The user is not logged in.");
            }

            // Back to this same request after login: a same-origin path, which the web app only follows to here.
            var returnTo = http.Request.PathBase + http.Request.Path + http.Request.QueryString;
            return TypedResults.Redirect($"{LoginPath}{QueryString.Create("returnTo", returnTo)}");
        }

        var membership = await memberships.FindForUserAsync(user.Id, cancellationToken);
        if (membership is null)
        {
            return Forbid(Errors.AccessDenied, "The user does not belong to an organization.");
        }

        var application = await applications.FindByClientIdAsync(request.ClientId!, cancellationToken)
            ?? throw new InvalidOperationException("The client application cannot be found.");

        var identity = TokenClaims.Create();
        identity.SetScopes(request.GetScopes());
        TokenClaims.Apply(identity, user, membership);

        // One ad-hoc authorization per login: refresh tokens chain to it, so reuse detection and logout can revoke it.
        var authorization = await authorizations.CreateAsync(
            identity,
            user.Id.ToString(),
            (await applications.GetIdAsync(application, cancellationToken))!,
            AuthorizationTypes.AdHoc,
            identity.GetScopes(),
            cancellationToken);
        identity.SetAuthorizationId(await authorizations.GetIdAsync(authorization, cancellationToken));

        return TypedResults.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Exchanges a code or a refresh token, re-reading the user and membership so tokens never outlive them, or issues a
    /// bot's token for its client credentials.
    /// </summary>
    public async Task<Results<SignInHttpResult, ForbidHttpResult>> ExchangeAsync(HttpContext http, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);

        var request = http.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        if (request.IsClientCredentialsGrantType())
        {
            return await IssueBotTokenAsync(request, cancellationToken);
        }

        if (request.IsTokenExchangeGrantType())
        {
            return await IssueAssistantTokenAsync(http, request, cancellationToken);
        }

        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            throw new InvalidOperationException("The grant type is not supported.");
        }

        var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var subject = result.Principal?.GetClaim(Claims.Subject);
        var user = subject is null ? null : await users.FindByIdAsync(subject);
        if (result.Principal is null || user is null || !await signIn.CanSignInAsync(user))
        {
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        var membership = await memberships.FindForUserAsync(user.Id, cancellationToken);
        if (membership is null)
        {
            return Forbid(Errors.InvalidGrant, "The user no longer belongs to an organization.");
        }

        var identity = TokenClaims.Apply(TokenClaims.CopyOf(result.Principal), user, membership);
        return TypedResults.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// A bot's access token (TREK-49). OpenIddict has already checked the client id and secret and that the client may use
    /// client credentials, which only bots' clients may. The token carries the bot's user id, organization and role, like a
    /// person's, and is tied to a permanent authorization reused for each secret, so a role change, a new secret, a revoke or
    /// the bot's removal ends it on its next request, as for people (ADR-0034). The role, the client and its secret are read
    /// again under the organization's lock, which every bot and member change holds, so a token is never issued from a
    /// secret or with a role that such a change has just ended.
    /// </summary>
    private async Task<Results<SignInHttpResult, ForbidHttpResult>> IssueBotTokenAsync(
        OpenIddictRequest request, CancellationToken cancellationToken)
    {
        var bot = BotClient.TryGetUserId(request.ClientId, out var userId) ? await users.FindByIdAsync(userId.ToString()) : null;
        if (bot is not { IsBot: true })
        {
            return Forbid(Errors.InvalidClient, "The client is not a bot's client.");
        }

        var found = await memberships.FindForUserAsync(bot.Id, cancellationToken);
        if (found is null)
        {
            return Forbid(Errors.InvalidGrant, "The bot no longer belongs to an organization.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SetTenantAsync(found.OrgId, cancellationToken);
        await db.LockOrganizationAsync(found.OrgId, cancellationToken);

        var role = await db.CurrentRoleAsync(found.OrgId, bot.Id, cancellationToken);
        if (role is null)
        {
            return Forbid(Errors.InvalidGrant, "The bot no longer belongs to an organization.");
        }

        var application = await applications.FindByClientIdAsync(request.ClientId!, cancellationToken);
        if (application is null || !await applications.ValidateClientSecretAsync(application, request.ClientSecret ?? string.Empty, cancellationToken))
        {
            return Forbid(Errors.InvalidClient, "The bot's secret was revoked or replaced.");
        }

        var applicationId = (await applications.GetIdAsync(application, cancellationToken))!;

        var identity = TokenClaims.Create();
        identity.SetScopes(request.GetScopes());
        TokenClaims.Apply(identity, bot, new MembershipInfo(found.OrgId, role));

        // A permanent authorization reused by the secret's tokens, instead of a new row for each token request.
        object? authorization = null;
        await foreach (var existing in authorizations.FindAsync(
                           bot.Id.ToString(), applicationId, Statuses.Valid, AuthorizationTypes.Permanent, scopes: null, cancellationToken))
        {
            authorization = existing;
            break;
        }

        authorization ??= await authorizations.CreateAsync(
            identity, bot.Id.ToString(), applicationId, AuthorizationTypes.Permanent, identity.GetScopes(), cancellationToken);
        identity.SetAuthorizationId(await authorizations.GetIdAsync(authorization, cancellationToken));

        // OpenIddict saves the token's entry after this commit. A change landing in between revokes or deletes the
        // authorization first: the token is then refused on first use, or (client deleted) its entry fails to save and the
        // request fails. Either way no token outlives the change.
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// The desktop assistant's token for one turn (TREK-64, ADR-0045), exchanged for the signed-in user's own access
    /// token, which OpenIddict has already validated (signature, lifetime, token and authorization entries); only the
    /// desktop client may use this grant. The new token is an access token only: the user, organization and role from
    /// current data, marked <c>via=assistant</c>, for <see cref="AssistantTokenLifetime"/>, and tied to the same login
    /// authorization, so logout, a role change or a removal ends it with the user's own tokens. An assistant token cannot
    /// be exchanged again, so a turn's token never outlives its 10 minutes.
    /// </summary>
    private async Task<Results<SignInHttpResult, ForbidHttpResult>> IssueAssistantTokenAsync(
        HttpContext http, OpenIddictRequest request, CancellationToken cancellationToken)
    {
        // Only the desktop client has the grant's permission; checked here too, should a client ever get it by mistake.
        if (request.ClientId != DesktopClient.ClientId)
        {
            return Forbid(Errors.UnauthorizedClient, "Only the desktop app gets assistant tokens.");
        }

        if (request.SubjectTokenType != TokenTypeIdentifiers.AccessToken)
        {
            return Forbid(Errors.InvalidRequest, "Only an access token can be exchanged for an assistant token.");
        }

        var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var subject = result.Principal;
        var authorizationId = subject?.GetAuthorizationId();
        if (subject is null || authorizationId is null || !subject.GetPresenters().Contains(DesktopClient.ClientId))
        {
            return Forbid(Errors.InvalidGrant, "Only the desktop app's own access token can be exchanged.");
        }

        if (AssistantToken.Is(subject))
        {
            return Forbid(Errors.InvalidGrant, "An assistant token cannot be exchanged again.");
        }

        var userId = subject.GetClaim(Claims.Subject);
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        if (user is null || user.IsBot || !await signIn.CanSignInAsync(user))
        {
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        var membership = await memberships.FindForUserAsync(user.Id, cancellationToken);
        if (membership is null)
        {
            return Forbid(Errors.InvalidGrant, "The user no longer belongs to an organization.");
        }

        var identity = TokenClaims.Create();
        TokenClaims.Apply(identity, user, membership);
        identity.SetClaim(TrekkyClaimTypes.Via, AssistantToken.Via);
        identity.SetDestinations(TokenClaims.GetDestinations);
        identity.SetAuthorizationId(authorizationId);
        identity.SetAccessTokenLifetime(AssistantTokenLifetime);

        return TypedResults.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static ForbidHttpResult Forbid(string error, string description)
        => TypedResults.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
