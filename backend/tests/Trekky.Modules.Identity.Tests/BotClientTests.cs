using Trekky.Modules.Identity.Domain;
using Trekky.Modules.Identity.Infrastructure;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Trekky.Modules.Identity.Tests;

/// <summary>TREK-49: a bot's client id names the bot, and its client may only use client credentials.</summary>
public sealed class BotClientTests
{
    [Fact]
    public void The_client_id_carries_the_bots_user_id()
    {
        var userId = Guid.CreateVersion7();

        var clientId = BotClient.ClientIdFor(userId);

        Assert.Equal($"bot-{userId:N}", clientId);
        Assert.True(BotClient.TryGetUserId(clientId, out var parsed));
        Assert.Equal(userId, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("trekky-web")]
    [InlineData("trekky-desktop")]
    [InlineData("bot-")]
    [InlineData("bot-not-a-guid")]
    [InlineData("BOT-0190a0000000700080000000000000aa")]
    public void Other_client_ids_name_no_bot(string? clientId)
        => Assert.False(BotClient.TryGetUserId(clientId, out _));

    [Fact]
    public void The_client_is_confidential_and_allows_only_client_credentials()
    {
        var bot = new User { IsBot = true, DisplayName = "Claude" };

        var descriptor = BotClient.CreateDescriptor(bot, "secret");

        Assert.Equal(ClientTypes.Confidential, descriptor.ClientType);
        Assert.Equal("secret", descriptor.ClientSecret);
        Assert.Equal("Claude", descriptor.DisplayName);
        Assert.Equal(
            new[] { Permissions.Endpoints.Revocation, Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials }.Order(),
            descriptor.Permissions.Order());
        Assert.Empty(descriptor.RedirectUris);
    }
}
