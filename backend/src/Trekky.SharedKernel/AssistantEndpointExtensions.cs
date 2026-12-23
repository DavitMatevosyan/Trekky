using Microsoft.AspNetCore.Builder;

namespace Trekky.SharedKernel;

public static class AssistantEndpointExtensions
{
    /// <summary>Turns down an <see cref="AssistantToken"/> on these endpoints with 403 (ADR-0045).</summary>
    public static TBuilder RefuseAssistantToken<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(RefusesAssistantToken.Instance);
    }
}
