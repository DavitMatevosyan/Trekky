using System.Security.Claims;

namespace Trekky.SharedKernel;

/// <summary>
/// A token the desktop app got for one assistant turn (TREK-64, ADR-0045): the signed-in user's own identity and role,
/// marked with <c>via=assistant</c>. It passes only <see cref="TrekkyPolicies.AssistantPolicies"/>, and the changes it makes
/// are recorded as the user "via Assistant".
/// </summary>
public static class AssistantToken
{
    /// <summary>The value of the <see cref="TrekkyClaimTypes.Via"/> claim, and of an event actor's <c>via</c>.</summary>
    public const string Via = "assistant";

    /// <summary>Whether the caller signed in with an assistant token.</summary>
    public static bool Is(ClaimsPrincipal? user)
        => user?.HasClaim(TrekkyClaimTypes.Via, Via) == true;
}
