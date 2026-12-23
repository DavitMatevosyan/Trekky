using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Trekky.SharedKernel;

namespace Trekky.Persistence.Tenancy;

/// <summary>
/// Copies the authenticated user's <c>org_id</c> claim into the request's <see cref="TenantContext"/>, and the user and
/// their <c>via</c> claim (an assistant token, ADR-0045) into its <see cref="RequestActor"/>. Must run after
/// authentication. Requests without the claim run with no tenant, which RLS treats as "see nothing, write nothing".
/// </summary>
internal sealed class TenantContextMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, TenantContext tenant, RequestActor actor)
    {
        var claim = context.User.FindFirst(TrekkyClaimTypes.OrgId)?.Value;
        if (Guid.TryParse(claim, out var orgId) && orgId != Guid.Empty)
        {
            tenant.Set(orgId);
        }

        var via = context.User.FindFirst(TrekkyClaimTypes.Via)?.Value;
        var subject = context.User.FindFirst(TrekkyClaimTypes.Subject)?.Value;
        if (!string.IsNullOrWhiteSpace(via) && Guid.TryParse(subject, out var userId) && userId != Guid.Empty)
        {
            actor.Set(userId, via);
        }

        return next(context);
    }
}

public static class TenantContextApplicationBuilderExtensions
{
    /// <summary>Sets the tenant for each request from the <c>org_id</c> claim. Call after authentication.</summary>
    public static IApplicationBuilder UseTenantContext(this IApplicationBuilder app)
        => app.UseMiddleware<TenantContextMiddleware>();
}
