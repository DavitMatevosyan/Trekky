namespace Trekky.SharedKernel;

/// <summary>
/// Endpoint metadata: an <see cref="AssistantToken"/> may not call this endpoint, even under a policy it passes
/// (ADR-0045). For writes the assistant has no tool for and that reach further than Trekky, such as doc edits that open
/// pull requests on GitHub. Add it with <see cref="AssistantEndpointExtensions.RefuseAssistantToken{TBuilder}"/>.
/// </summary>
public sealed class RefusesAssistantToken
{
    public static RefusesAssistantToken Instance { get; } = new();

    private RefusesAssistantToken()
    {
    }
}
