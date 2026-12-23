using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Trekky.SharedKernel;

public static class AuthorizationBuilderExtensions
{
    /// <summary>
    /// Adds the <see cref="TrekkyPolicies"/>, each requiring an authenticated user whose <c>role</c> claim is one of its
    /// roles, and makes <see cref="TrekkyPolicies.ReadWork"/> the fallback for an endpoint that names no policy. A policy
    /// outside <see cref="TrekkyPolicies.AssistantPolicies"/> also turns down an <see cref="AssistantToken"/>; one inside
    /// lets it through only to an endpoint it may call (ADR-0045, <see cref="AssistantMayCall"/>).
    /// </summary>
    public static AuthorizationBuilder AddTrekkyPolicies(this AuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        foreach (var (name, roles) in TrekkyPolicies.Roles)
        {
            builder.AddPolicy(name, policy =>
            {
                policy.RequireAuthenticatedUser().RequireClaim(TrekkyClaimTypes.Role, roles);
                if (TrekkyPolicies.AssistantPolicies.Contains(name))
                {
                    policy.RequireAssertion(AssistantMayCall);
                }
                else
                {
                    policy.RequireNoAssistantToken();
                }
            });
        }

        return builder.SetFallbackPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireClaim(TrekkyClaimTypes.Role, TrekkyPolicies.Roles[TrekkyPolicies.ReadWork])
            .RequireAssertion(AssistantMayCall)
            .Build());
    }

    /// <summary>
    /// Any caller but an <see cref="AssistantToken"/>; that one only on an endpoint request that deletes nothing ("no
    /// delete tools" holds in the API too, should the token leave its turn) and has no <see cref="RefusesAssistantToken"/>.
    /// Without the request to judge, it is turned down.
    /// </summary>
    private static bool AssistantMayCall(AuthorizationHandlerContext context)
        => !AssistantToken.Is(context.User)
            || (context.Resource is HttpContext http
                && !HttpMethods.IsDelete(http.Request.Method)
                && http.GetEndpoint()?.Metadata.GetMetadata<RefusesAssistantToken>() is null);

    /// <summary>Turns down a caller with an <see cref="AssistantToken"/> (403).</summary>
    public static AuthorizationPolicyBuilder RequireNoAssistantToken(this AuthorizationPolicyBuilder policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.RequireAssertion(context => !AssistantToken.Is(context.User));
    }
}
