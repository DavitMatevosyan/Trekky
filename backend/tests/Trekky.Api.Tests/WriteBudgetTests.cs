using ModelContextProtocol;
using Trekky.Mcp.Auth;

namespace Trekky.Api.Tests;

/// <summary>TREK-64 (ADR-0045): the MCP server's cap of writes per bearer token, one assistant turn.</summary>
public sealed class WriteBudgetTests
{
    private static TrekkyCaller Bearer(string token) => new(token, $"bearer:{token}", Renewable: false);

    [Fact]
    public void A_token_makes_ten_writes_then_every_further_write_is_refused()
    {
        using var budget = new WriteBudget();
        var caller = Bearer("header.payload.one");

        for (var i = 0; i < WriteBudget.WritesPerToken; i++)
        {
            budget.Spend(caller);
        }

        var refused = Assert.Throws<McpException>(() => budget.Spend(caller));
        Assert.Contains("send another message", refused.Message, StringComparison.Ordinal);
        Assert.Throws<McpException>(() => budget.Spend(caller));
    }

    [Fact]
    public void The_count_follows_the_token_alone_whatever_origin_it_came_through()
    {
        using var budget = new WriteBudget();
        for (var i = 0; i < WriteBudget.WritesPerToken; i++)
        {
            budget.Spend(new TrekkyCaller("header.payload.same", $"origin-{i}:token", Renewable: false));
        }

        Assert.Throws<McpException>(() => budget.Spend(new TrekkyCaller("header.payload.same", "another-origin", false)));
        budget.Spend(Bearer("header.payload.next-turn"));
    }

    [Fact]
    public void A_bot_is_not_limited()
    {
        using var budget = new WriteBudget();
        var bot = new TrekkyCaller("header.payload.bot", "bot:trekky-bot", Renewable: true);

        for (var i = 0; i < WriteBudget.WritesPerToken * 3; i++)
        {
            budget.Spend(bot);
        }
    }
}
