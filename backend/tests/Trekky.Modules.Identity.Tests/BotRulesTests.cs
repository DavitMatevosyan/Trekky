using Trekky.Modules.Identity.Domain;

namespace Trekky.Modules.Identity.Tests;

/// <summary>TREK-49: bots follow the member rules (ADR-0026, ADR-0034), and a bot is never an Owner.</summary>
public sealed class BotRulesTests
{
    [Theory]
    [InlineData("owner", "admin", true)]
    [InlineData("owner", "member", true)]
    [InlineData("owner", "viewer", true)]
    [InlineData("owner", "owner", false)]
    [InlineData("admin", "member", true)]
    [InlineData("admin", "viewer", true)]
    [InlineData("admin", "admin", false)]
    [InlineData("member", "member", false)]
    [InlineData("viewer", "viewer", false)]
    [InlineData(null, "member", false)]
    [InlineData("owner", "boss", false)]
    public void Who_may_add_which_bot(string? actorRole, string role, bool allowed)
        => Assert.Equal(allowed, MemberRules.CanAddBot(actorRole, role));

    [Theory]
    [InlineData("owner", "admin", true)]
    [InlineData("owner", "viewer", true)]
    [InlineData("admin", "member", true)]
    [InlineData("admin", "admin", false)]
    [InlineData("member", "member", false)]
    [InlineData(null, "viewer", false)]
    public void Whoever_may_remove_a_bot_manages_its_secret(string? actorRole, string botRole, bool allowed)
        => Assert.Equal(allowed, MemberRules.CanManageBotSecret(actorRole, botRole));

    [Fact]
    public void A_bot_can_have_every_role_but_owner()
    {
        Assert.Equal(["admin", "member", "viewer"], MemberRules.BotAssignable);
        Assert.False(MemberRules.IsBotRole("owner"));
        Assert.False(MemberRules.IsBotRole(null));
    }

    [Fact]
    public void A_secret_is_43_base64url_characters_and_never_repeats()
    {
        var first = BotSecret.New();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", first);
        Assert.NotEqual(first, BotSecret.New());
    }
}
