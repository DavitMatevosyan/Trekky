namespace Trekky.Mcp.Auth;

/// <summary>
/// Calls to the API keep the Host and scheme the MCP client used. OpenIddict takes its issuer from the request, so a
/// token issued at <c>https://trekky.example</c> is only valid on requests that reach the API as that origin, whether
/// they come through Caddy or from this host on the internal network (ADR-0039). In production the API trusts
/// <c>X-Forwarded-Proto</c> (ADR-0015); this host does too, so <see cref="HttpRequest.Scheme"/> is the public one.
/// </summary>
internal static class ForwardedOrigin
{
    public static string Of(HttpRequest request) => $"{request.Scheme}://{request.Host}";

    public static void Apply(HttpRequestMessage message, HttpRequest incoming)
    {
        if (incoming.Host.HasValue)
        {
            message.Headers.Host = incoming.Host.Value;
        }

        message.Headers.TryAddWithoutValidation("X-Forwarded-Proto", incoming.Scheme);
    }
}
