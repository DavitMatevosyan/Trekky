using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;

namespace Trekky.Api.Tests;

/// <summary>What the React app will do (ADR-0003): sign up or log in for the session cookie, then authorization code + PKCE.</summary>
internal static class AuthFlow
{
    public const string ClientId = "trekky-web";
    public const string RedirectUri = "http://localhost:5173/auth/callback";
    public const string Password = "correct horse battery staple";

    /// <summary>The web app's client, as registered in Development.</summary>
    public static readonly OAuthClient Web = new(ClientId, RedirectUri);

    /// <summary>The desktop app's client (TRK-24): its default <c>trekky://</c> deep link.</summary>
    public static readonly OAuthClient Desktop = new("trekky-desktop", "trekky://auth/callback");

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    public static Task<HttpResponseMessage> SignUpAsync(HttpClient client, string email, string organizationName = "Acme", string password = Password)
        => client.PostAsJsonAsync(new Uri("/api/v1/auth/sign-up", UriKind.Relative), new { email, password, organizationName });

    public static Task<HttpResponseMessage> LogInAsync(HttpClient client, string email, string password = Password)
        => client.PostAsJsonAsync(new Uri("/api/v1/auth/login", UriKind.Relative), new { email, password });

    /// <summary>Calls /connect/authorize with the session cookie; returns the redirect.</summary>
    public static async Task<HttpResponseMessage> AuthorizeAsync(
        HttpClient client, string codeChallenge, string? prompt = null, OAuthClient? oauthClient = null, string? redirectUri = null)
    {
        oauthClient ??= Web;
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = oauthClient.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri ?? oauthClient.RedirectUri,
            ["scope"] = "openid email profile offline_access",
            ["state"] = "xyz",
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = prompt,
        };
        return await client.GetAsync(new Uri(QueryHelpers.AddQueryString("/connect/authorize", query), UriKind.Relative));
    }

    /// <summary>Runs authorization code + PKCE for the logged-in client and returns the tokens.</summary>
    public static async Task<TokenResponse> GetTokensAsync(HttpClient client, OAuthClient? oauthClient = null)
    {
        var response = await RedeemCodeAsync(client, oauthClient);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    /// <summary>
    /// Runs authorization code + PKCE for the logged-in client and returns the token endpoint's raw response;
    /// <paramref name="configure"/> can add headers (e.g. Origin) to the token request.
    /// </summary>
    public static async Task<HttpResponseMessage> RedeemCodeAsync(
        HttpClient client, OAuthClient? oauthClient = null, Action<HttpRequestMessage>? configure = null)
    {
        oauthClient ??= Web;
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var authorize = await AuthorizeAsync(client, challenge, oauthClient: oauthClient);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        var redirect = authorize.Headers.Location!;
        Assert.StartsWith(oauthClient.RedirectUri + "?", redirect.ToString(), StringComparison.Ordinal);
        var code = QueryHelpers.ParseQuery(redirect.Query)["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code), $"No code in {redirect}");

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/token", UriKind.Relative))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = oauthClient.ClientId,
                ["code"] = code,
                ["redirect_uri"] = oauthClient.RedirectUri,
                ["code_verifier"] = verifier,
            }),
        };
        configure?.Invoke(request);
        return await client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken, OAuthClient? oauthClient = null)
        => client.PostAsync(new Uri("/connect/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = (oauthClient ?? Web).ClientId,
            ["refresh_token"] = refreshToken,
        }));

    /// <summary>Exchanges an access token for an assistant token (TREK-64, ADR-0045); returns the raw response.</summary>
    public static Task<HttpResponseMessage> ExchangeForAssistantAsync(
        HttpClient client, string subjectToken, OAuthClient? oauthClient = null, string subjectTokenType = "urn:ietf:params:oauth:token-type:access_token")
        => client.PostAsync(new Uri("/connect/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["client_id"] = (oauthClient ?? Desktop).ClientId,
            ["subject_token"] = subjectToken,
            ["subject_token_type"] = subjectTokenType,
        }));

    /// <summary>An assistant token for the desktop app's <paramref name="desktopAccessToken"/>.</summary>
    public static async Task<string> AssistantTokenAsync(HttpClient client, string desktopAccessToken)
    {
        var response = await ExchangeForAssistantAsync(client, desktopAccessToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.TryGetProperty("refresh_token", out _));
        return body.GetProperty("access_token").GetString()!;
    }

    public static HttpRequestMessage WithBearer(HttpMethod method, string path, string accessToken)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new("Bearer", accessToken);
        return request;
    }

    /// <summary>A browser-like client that has signed up a new user and holds their tokens.</summary>
    public static async Task<SignedUpUser> SignedUpUserAsync(TrekkyApiFactory factory, string organizationName = "Acme")
    {
        var client = factory.CreateBrowserClient();
        var email = NewEmail();
        var signUp = await SignUpAsync(client, email, organizationName);
        Assert.Equal(HttpStatusCode.Created, signUp.StatusCode);
        return new SignedUpUser(client, email, SessionCookie(signUp), await GetTokensAsync(client));
    }

    /// <summary>
    /// A new user moved into <paramref name="owner"/>'s organization with <paramref name="role"/> (as a superuser, no
    /// invite), then signed in again so their web tokens carry the new organization and role.
    /// </summary>
    public static async Task<SignedUpUser> JoinAsync(TrekkyApiFactory factory, SignedUpUser owner, string role)
    {
        var user = await SignedUpUserAsync(factory, "Left behind");
        var userId = (await MeAsync(user)).User.Id;
        var orgId = (await MeAsync(owner)).Organization.Id;
        await using var connection = new NpgsqlConnection(factory.SuperuserConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE identity.memberships SET org_id = @org, role = @role WHERE user_id = @user", connection);
        command.Parameters.AddWithValue("org", orgId);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("user", userId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
        return user with { Tokens = await GetTokensAsync(user.Client) };
    }

    private static async Task<MeBody> MeAsync(SignedUpUser user)
    {
        using var request = WithBearer(HttpMethod.Get, "/api/v1/me", user.Tokens.AccessToken);
        var response = await user.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MeBody>())!;
    }

    /// <summary>The <c>trekky.session=...</c> pair from a response's Set-Cookie header.</summary>
    public static string SessionCookie(HttpResponseMessage response)
    {
        var header = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("trekky.session=", StringComparison.Ordinal));
        return header.Split(';')[0];
    }

    /// <summary>Decodes a JWT part (header or payload) without validating it.</summary>
    public static JsonElement DecodeJwtPart(string jwt, int part)
    {
        var segment = jwt.Split('.')[part].Replace('-', '+').Replace('_', '/');
        segment = segment.PadRight(segment.Length + ((4 - (segment.Length % 4)) % 4), '=');
        return JsonDocument.Parse(Convert.FromBase64String(segment)).RootElement.Clone();
    }

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>An OAuth client the tests sign in as, with the redirect URI it uses.</summary>
internal sealed record OAuthClient(string ClientId, string RedirectUri);

internal sealed record SignedUpUser(HttpClient Client, string Email, string SessionCookie, TokenResponse Tokens) : IDisposable
{
    public void Dispose() => Client.Dispose();
}

internal sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

internal sealed record MeBody(MeUser User, MeOrganization Organization, string Role);

internal sealed record MeUser(Guid Id, string DisplayName, string? Email);

internal sealed record MeOrganization(Guid Id, string Name);

internal sealed record ProblemBody(string? Title, string? Detail, int? Status, Dictionary<string, string[]>? Errors);
