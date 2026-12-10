namespace Trekky.Mcp.Auth;

/// <summary>
/// Who an MCP request acts as: a Trekky access token, either issued to a bot for its client id and secret or sent
/// by the caller as is. Kept in the request's features for the tools; never logged or returned.
/// </summary>
/// <param name="AccessToken">The bearer token every API call of this request sends.</param>
/// <param name="CacheKey">Where <see cref="CallerTokens"/> keeps it, so a token the API turns down can be forgotten.</param>
/// <param name="Renewable">
/// <c>true</c> for a token exchanged for a bot's client id and secret: when the API turns it down (a role change
/// revokes a member's tokens), a new one can be asked for with the same credentials.
/// </param>
internal sealed record TrekkyCaller(string AccessToken, string CacheKey, bool Renewable)
{
    /// <summary>Without the token, so a log line or exception message that names the caller cannot leak it.</summary>
    public override string ToString() => $"TrekkyCaller {{ Renewable = {Renewable} }}";
}
