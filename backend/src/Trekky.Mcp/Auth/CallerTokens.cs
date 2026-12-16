using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp.Auth;

/// <summary>
/// Turns the credentials on an MCP request into a Trekky access token (ADR-0039). <c>Basic</c> carries a bot's client id
/// and secret (ADR-0036), exchanged at the API's token endpoint with the client-credentials grant; <c>Bearer</c> carries
/// a Trekky access token, checked once against <c>/api/v1/me</c>. Both are cached under a hash of the credentials and
/// the origin (the token's issuer depends on it), never under the secret itself. The API stays the judge of every
/// credential: this only asks it.
/// </summary>
internal sealed partial class CallerTokens(
    IHttpClientFactory httpClients, IMemoryCache cache, TimeProvider timeProvider, ILogger<CallerTokens> logger)
{
    public const int CacheSizeLimit = 10_000;

    /// <summary>How long a bearer token the API accepted is trusted before it is checked again.</summary>
    internal static readonly TimeSpan BearerCheckLifetime = TimeSpan.FromMinutes(1);

    /// <summary>An exchanged token is replaced this long before it expires, so a call never starts with a dying one.</summary>
    internal static readonly TimeSpan RenewBeforeExpiry = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan ShortestCacheLifetime = TimeSpan.FromSeconds(10);

    /// <summary>The caller, or <c>null</c> when the request has no credentials or the API turns them down.</summary>
    /// <exception cref="HttpRequestException">The API could not be reached or failed.</exception>
    public async Task<TrekkyCaller?> ResolveAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!AuthenticationHeaderValue.TryParse(request.Headers.Authorization.ToString(), out var header)
            || string.IsNullOrEmpty(header.Parameter))
        {
            return null;
        }

        var origin = ForwardedOrigin.Of(request);
        if (string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase))
        {
            return TryReadClient(header.Parameter, out var clientId, out var clientSecret)
                ? await ForClientAsync(request, origin, clientId, clientSecret, cancellationToken)
                : null;
        }

        return string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            ? await ForBearerAsync(request, origin, header.Parameter, cancellationToken)
            : null;
    }

    /// <summary>Drops a token the API no longer accepts (a rotated or revoked secret, a changed role), so the next request asks again.</summary>
    public void Forget(TrekkyCaller caller) => cache.Remove(caller.CacheKey);

    private async Task<TrekkyCaller?> ForClientAsync(
        HttpRequest incoming, string origin, string clientId, string clientSecret, CancellationToken cancellationToken)
    {
        // Length-prefixed, so no two id and secret pairs give the same key.
        var key = CacheKey("client", origin, $"{clientId.Length}:{clientId}:{clientSecret}");
        if (cache.TryGetValue(key, out string? cached) && cached is not null)
        {
            return new TrekkyCaller(cached, key, Renewable: true);
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "connect/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
            }),
        };
        ForwardedOrigin.Apply(message, incoming);
        using var response = await Api().SendAsync(message, cancellationToken);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            // What a caller can cause stays quiet: invalid_client (unknown client, wrong or revoked secret, or not a
            // bot), unauthorized_client (a public sign-in client such as trekky-web) and invalid_grant (the bot left
            // its organization). Any other refusal is a set-up fault (the forwarded scheme or host, so the API refuses
            // a non-HTTPS request or another issuer), which would otherwise look exactly like a wrong secret: log it,
            // never the credentials.
            var (error, description) = ReadError(await response.Content.ReadAsStringAsync(cancellationToken));
            if (error is not ("invalid_client" or "unauthorized_client" or "invalid_grant"))
            {
                LogTokenRefused((int)response.StatusCode, error ?? "(none)", description ?? "(none)");
            }

            return null;
        }

        response.EnsureSuccessStatusCode();
        var (token, expiresIn) = ReadToken(await response.Content.ReadAsStringAsync(cancellationToken));
        var lifetime = TimeSpan.FromSeconds(expiresIn) - RenewBeforeExpiry;
        cache.Set(key, token, Entry(lifetime > ShortestCacheLifetime ? lifetime : ShortestCacheLifetime));
        return new TrekkyCaller(token, key, Renewable: true);
    }

    private async Task<TrekkyCaller?> ForBearerAsync(
        HttpRequest incoming, string origin, string token, CancellationToken cancellationToken)
    {
        var key = CacheKey("bearer", origin, token);
        if (cache.TryGetValue(key, out string? cached) && cached is not null)
        {
            return new TrekkyCaller(cached, key, Renewable: false);
        }

        using var message = new HttpRequestMessage(HttpMethod.Get, "api/v1/me");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        ForwardedOrigin.Apply(message, incoming);
        using var response = await Api().SendAsync(message, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }

        // 403: a valid token whose role may not read; the tools then answer 403 too, in words.
        if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            response.EnsureSuccessStatusCode();
        }

        cache.Set(key, token, Entry(BearerCheckLifetime));
        return new TrekkyCaller(token, key, Renewable: false);
    }

    private HttpClient Api() => httpClients.CreateClient(TrekkyApiClient.HttpClientName);

    private MemoryCacheEntryOptions Entry(TimeSpan lifetime)
        => new() { AbsoluteExpiration = timeProvider.GetUtcNow() + lifetime, Size = 1 };

    /// <summary>A Basic value: base64 of <c>client_id:client_secret</c> (RFC 7617), split at the first colon.</summary>
    internal static bool TryReadClient(string parameter, out string clientId, out string clientSecret)
    {
        clientId = clientSecret = string.Empty;
        var bytes = new byte[parameter.Length];
        if (!Convert.TryFromBase64String(parameter, bytes, out var length))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(bytes, 0, length);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon == text.Length - 1 || text.Any(char.IsControl))
        {
            return false;
        }

        (clientId, clientSecret) = (text[..colon], text[(colon + 1)..]);
        return true;
    }

    /// <summary>The access token and its lifetime from a token response; anything else counts as the API failing.</summary>
    private static (string Token, int ExpiresIn) ReadToken(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonObject body
                && body["access_token"] is JsonValue token && token.TryGetValue(out string? value) && value.Length > 0
                && body["expires_in"] is JsonValue expires && expires.TryGetValue(out int seconds))
            {
                return (value, seconds);
            }
        }
        catch (JsonException)
        {
            // Not JSON: the same as JSON without a token, below.
        }

        throw new HttpRequestException("The token endpoint answered without an access token and its lifetime.");
    }

    /// <summary>The OAuth <c>error</c> and <c>error_description</c> of a refused token request, when it has them.</summary>
    private static (string? Error, string? Description) ReadError(string json)
    {
        try
        {
            return JsonNode.Parse(json) is JsonObject body
                ? (Text(body["error"]), Text(body["error_description"]))
                : (null, null);
        }
        catch (JsonException)
        {
            return (null, null);
        }

        static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The Trekky API refused a client-credentials token request with {StatusCode} {Error}: {Description}. Check the forwarded scheme and host (deploy/README.md).")]
    private partial void LogTokenRefused(int statusCode, string error, string description);

    private static string CacheKey(string kind, string origin, string credential)
        => $"caller:{kind}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{origin}\n{credential}")))}";
}
