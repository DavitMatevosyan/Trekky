using OpenIddict.Abstractions;
using Trekky.Modules.Identity.Domain;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>
/// A bot's OAuth client (TREK-49, ADR-0036): confidential, client credentials only, one per bot. The client id is derived
/// from the bot's user id, so the token endpoint knows the bot from the client without a lookup table.
/// </summary>
internal static class BotClient
{
    public const string ClientIdPrefix = "bot-";

    public static string ClientIdFor(Guid userId) => ClientIdPrefix + userId.ToString("N");

    /// <summary>The bot's user id, if <paramref name="clientId"/> is a bot's client id.</summary>
    public static bool TryGetUserId(string? clientId, out Guid userId)
    {
        userId = Guid.Empty;
        return clientId is not null
            && clientId.StartsWith(ClientIdPrefix, StringComparison.Ordinal)
            && Guid.TryParseExact(clientId[ClientIdPrefix.Length..], "N", out userId);
    }

    /// <summary>The client for <paramref name="bot"/> with <paramref name="secret"/>, which OpenIddict stores only as a hash.</summary>
    public static OpenIddictApplicationDescriptor CreateDescriptor(User bot, string secret)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentException.ThrowIfNullOrEmpty(secret);

        return new OpenIddictApplicationDescriptor
        {
            ClientId = ClientIdFor(bot.Id),
            ClientSecret = secret,
            ClientType = ClientTypes.Confidential,
            DisplayName = bot.DisplayName,
            Permissions =
            {
                Permissions.Endpoints.Token,
                Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.ClientCredentials,
            },
        };
    }
}
