using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Trekky.Mcp.Auth;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Api.Tests;

/// <summary>TREK-50: how the MCP server reads Basic credentials and words API problems for the model.</summary>
public sealed class McpApiProblemMessageTests
{
    [Fact]
    public void A_disallowed_move_names_the_statuses_that_are_allowed()
    {
        var problem = JsonNode.Parse("""{"title":"Status change not allowed","detail":"todo cannot move to done.","allowedTransitions":["in_progress"]}""");

        Assert.Equal(
            "Trekky answered 422: Status change not allowed. todo cannot move to done. Allowed next statuses: in_progress.",
            ApiProblemMessage.Describe(422, problem));
    }

    [Fact]
    public void Validation_errors_list_each_field_and_server_errors_hide_their_details()
    {
        var invalid = JsonNode.Parse("""{"title":"One or more validation errors occurred.","errors":{"title":["Title is required."],"type":["Unknown type.","Pick one."]}}""");

        Assert.Equal(
            "Trekky answered 400: One or more validation errors occurred. title: Title is required. type: Unknown type. Pick one.",
            ApiProblemMessage.Describe(400, invalid));
        Assert.Equal(
            "Trekky answered 500: Trekky failed. Try again later.",
            ApiProblemMessage.Describe(500, JsonNode.Parse("""{"title":"Boom","detail":"stack trace"}""")));
        Assert.Equal("Trekky answered 409.", ApiProblemMessage.Describe(409, null));
    }

    [Theory]
    [InlineData("https", "trekky.example", "trekky.example", true)]
    [InlineData("https", "trekky.example:443", "trekky.example", true)]
    [InlineData("https", "TREKKY.example", "trekky.example", true)]
    [InlineData("https", "trekky.example:8443", "trekky.example", false)]
    [InlineData("https", "other.example", "trekky.example", false)]
    [InlineData("https", "localhost:8443", "localhost:8443", true)]
    [InlineData("https", "localhost", "localhost:8443", false)]
    [InlineData("http", "localhost:80", "localhost", true)]
    public void Only_the_public_host_is_served_with_the_default_port_written_out_or_left_away(
        string scheme, string requestHost, string publicHost, bool served)
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = scheme;
        request.Host = HostString.FromUriComponent(requestHost);

        Assert.Equal(served, CallerMiddleware.IsPublicHost(request, publicHost));
    }

    [Theory]
    [InlineData("Ym90LWFiYzpzM2NyZXQ6d2l0aDpjb2xvbnM=", true, "bot-abc", "s3cret:with:colons")]
    [InlineData("Ym90LWFiYzo=", false, "", "")]
    [InlineData("OnNlY3JldA==", false, "", "")]
    [InlineData("bm8tY29sb24=", false, "", "")]
    [InlineData("not base64!", false, "", "")]
    [InlineData("Ym90LWEKYjpjCg==", false, "", "")]
    public void Basic_credentials_split_at_the_first_colon_and_need_both_parts(string parameter, bool valid, string clientId, string secret)
    {
        Assert.Equal(valid, CallerTokens.TryReadClient(parameter, out var readId, out var readSecret));
        Assert.Equal((clientId, secret), (readId, readSecret));
    }
}
