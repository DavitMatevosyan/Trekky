using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Trekky.Modules.GitHub.Infrastructure;

namespace Trekky.Modules.GitHub.Tests;

/// <summary>TREK-79: only a body signed with the app's webhook secret is accepted.</summary>
public sealed class WebhookSignatureTests
{
    private const string Secret = "It's a Secret to Everybody";

    private static readonly byte[] Body = Encoding.UTF8.GetBytes("Hello, World!");

    [Fact]
    public void GitHubs_documented_example_signature_matches()
        // The example from GitHub's "Validating webhook deliveries" page.
        => Assert.True(Signature(Secret).IsValid(
            Body, "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17"));

    [Fact]
    public void A_signature_made_with_the_secret_matches()
        => Assert.True(Signature(Secret).IsValid(Body, Sign(Secret, Body)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sha1=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17")]
    [InlineData("sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e1")]
    [InlineData("sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e1z")]
    [InlineData("sha256=0000000000000000000000000000000000000000000000000000000000000000")]
    public void A_missing_malformed_or_wrong_signature_does_not_match(string? header)
        => Assert.False(Signature(Secret).IsValid(Body, header));

    [Fact]
    public void Another_secret_or_another_body_does_not_match()
    {
        Assert.False(Signature("another secret of twenty+").IsValid(Body, Sign(Secret, Body)));
        Assert.False(Signature(Secret).IsValid(Encoding.UTF8.GetBytes("Hello, World?"), Sign(Secret, Body)));
    }

    [Fact]
    public void Without_a_secret_nothing_matches()
    {
        var signature = Signature(null);
        Assert.False(signature.IsConfigured);
        Assert.False(signature.IsValid(Body, Sign(Secret, Body)));
    }

    internal static string Sign(string secret, byte[] body)
        => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static WebhookSignature Signature(string? secret)
        => new(Options.Create(new GitHubOptions { WebhookSecret = secret }));
}
