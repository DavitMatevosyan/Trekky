using Microsoft.Extensions.Options;

namespace Trekky.Mcp.Auth;

/// <summary>
/// Guards <c>/mcp</c>: no request reaches the tools without credentials the API accepts (ADR-0039). Only the public Host
/// is served when one is configured. A browser page's
/// request (it sends Origin) is refused unless its origin is allowed. The 401 names only <c>Basic</c>: MCP clients
/// that see a Bearer challenge start an OAuth sign-in this server does not offer.
/// </summary>
internal sealed partial class CallerMiddleware(
    RequestDelegate next, CallerTokens tokens, IOptions<McpServerOptions> options, ILogger<CallerMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var publicHost = options.Value.PublicHost;
        if (!string.IsNullOrEmpty(publicHost) && !IsPublicHost(context.Request, publicHost))
        {
            await TypedResults.Problem(
                    title: "Unknown host",
                    detail: "This MCP server answers only on its public address.",
                    statusCode: StatusCodes.Status421MisdirectedRequest)
                .ExecuteAsync(context);
            return;
        }

        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length > 0 && !options.Value.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            await TypedResults.Problem(
                    title: "Origin not allowed",
                    detail: "The Trekky MCP server does not take requests from web pages.",
                    statusCode: StatusCodes.Status403Forbidden)
                .ExecuteAsync(context);
            return;
        }

        TrekkyCaller? caller;
        try
        {
            caller = await tokens.ResolveAsync(context.Request, context.RequestAborted);
        }
        catch (Exception exception) when (exception is HttpRequestException
                                              || (exception is TaskCanceledException && !context.RequestAborted.IsCancellationRequested))
        {
            LogApiUnavailable(logger, exception);
            await TypedResults.Problem(
                    title: "Trekky is unavailable",
                    detail: "The Trekky API could not check the credentials. Try again later.",
                    statusCode: StatusCodes.Status502BadGateway)
                .ExecuteAsync(context);
            return;
        }

        if (caller is null)
        {
            context.Response.Headers.WWWAuthenticate = "Basic realm=\"Trekky\", charset=\"UTF-8\"";
            await TypedResults.Problem(
                    title: "Credentials required",
                    detail: "Send a Trekky bot's client id and secret as Authorization: Basic base64(clientId:clientSecret), or a Trekky access token as Authorization: Bearer.",
                    statusCode: StatusCodes.Status401Unauthorized)
                .ExecuteAsync(context);
            return;
        }

        context.Features.Set(caller);
        await next(context);
    }

    /// <summary>
    /// The request's Host is the public one: the same name, and the same port, where the default port for the scheme
    /// may be written out or left away (<c>trekky.example:443</c> is <c>trekky.example</c> over HTTPS).
    /// </summary>
    internal static bool IsPublicHost(HttpRequest request, string publicHost)
    {
        var expected = HostString.FromUriComponent(publicHost);
        var defaultPort = request.IsHttps ? 443 : 80;
        return string.Equals(request.Host.Host, expected.Host, StringComparison.OrdinalIgnoreCase)
               && (request.Host.Port ?? defaultPort) == (expected.Port ?? defaultPort);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Trekky API could not check an MCP caller's credentials.")]
    private static partial void LogApiUnavailable(ILogger logger, Exception exception);
}
