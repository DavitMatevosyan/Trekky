using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using Trekky.Mcp.Auth;

namespace Trekky.Mcp.TrekkyApi;

/// <summary>
/// The REST API as the caller of the current MCP request (ADR-0039): their token, the origin they used, and every
/// answer other than success turned into a readable tool error, so roles, workflow rules and RLS apply exactly as
/// they do for the web app.
/// </summary>
internal sealed class TrekkyApiClient(
    IHttpClientFactory httpClients, IHttpContextAccessor httpContextAccessor, CallerTokens tokens, WriteBudget writes)
{
    public const string HttpClientName = "trekky-api";

    private const string MergePatchContentType = "application/merge-patch+json";

    public Task<ApiResult> GetAsync(string path, CancellationToken cancellationToken)
        => SendAsync(HttpMethod.Get, path, body: null, mediaType: null, ifMatch: null, cancellationToken);

    public Task<ApiResult> PostAsync(string path, JsonNode body, string? ifMatch, CancellationToken cancellationToken)
        => SendAsync(HttpMethod.Post, path, body, "application/json", ifMatch, cancellationToken);

    public Task<ApiResult> PatchAsync(string path, JsonObject patch, string ifMatch, CancellationToken cancellationToken)
        => SendAsync(HttpMethod.Patch, path, patch, MergePatchContentType, ifMatch, cancellationToken);

    private async Task<ApiResult> SendAsync(
        HttpMethod method, string path, JsonNode? body, string? mediaType, string? ifMatch, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext
                      ?? throw new InvalidOperationException("Trekky tools run only within an MCP request.");
        var caller = context.Features.Get<TrekkyCaller>()
                     ?? throw new InvalidOperationException("The MCP request has no Trekky caller.");
        if (method != HttpMethod.Get)
        {
            // Every POST and PATCH is a write; counted before it is sent, so a refused one counts too (ADR-0045).
            writes.Spend(caller);
        }

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, mediaType);
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", caller.AccessToken);
            if (ifMatch is not null)
            {
                request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
            }

            ForwardedOrigin.Apply(request, context.Request);
            using var response = await SendOrExplainAsync(request, cancellationToken);
            var answer = await ReadJsonAsync(response, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new ApiResult(answer, response.Headers.TryGetValues("ETag", out var etags) ? etags.FirstOrDefault() : null);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                tokens.Forget(caller);

                // A bot's token is revoked when its role changes; its client id and secret still work, so get a new
                // token and try once more. A 401 means the API did nothing, so repeating a write is safe.
                if (attempt == 1 && caller.Renewable && await RenewAsync(context, cancellationToken) is { } renewed)
                {
                    caller = renewed;
                    continue;
                }
            }

            throw new McpException(ApiProblemMessage.Describe((int)response.StatusCode, answer));
        }
    }

    private async Task<TrekkyCaller?> RenewAsync(HttpContext context, CancellationToken cancellationToken)
    {
        TrekkyCaller? renewed;
        try
        {
            renewed = await tokens.ResolveAsync(context.Request, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException
                                              || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new McpException("Trekky could not be reached. Try again later.", exception);
        }

        if (renewed is not null)
        {
            context.Features.Set(renewed);
        }

        return renewed;
    }

    private async Task<HttpResponseMessage> SendOrExplainAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException
                                              || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new McpException("Trekky could not be reached. Try again later.", exception);
        }
    }

    private static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
