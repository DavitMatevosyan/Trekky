using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Trekky.Mcp.Auth;

namespace Trekky.Api.Tests;

/// <summary>
/// TREK-50: a token request the API refuses for a reason other than the client's credentials (most likely the forwarded
/// scheme or host in production) is logged, so it does not look exactly like a wrong secret; the secret never is.
/// </summary>
public sealed class McpCallerTokensTests
{
    private const string ClientId = "bot-0123";
    private const string Secret = "s3cret-value";

    [Fact]
    public async Task A_refusal_that_is_not_about_the_client_is_logged_without_the_secret()
    {
        var logger = new ListLogger();
        var tokens = Tokens(HttpStatusCode.BadRequest,
            """{"error":"invalid_request","error_description":"This server only accepts HTTPS requests."}""", logger);

        Assert.Null(await tokens.ResolveAsync(BasicRequest(), CancellationToken.None));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("400 invalid_request", entry.Message, StringComparison.Ordinal);
        Assert.Contains("only accepts HTTPS", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ClientId, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_without_an_oauth_body_is_logged_too()
    {
        var logger = new ListLogger();
        var tokens = Tokens(HttpStatusCode.Forbidden, "<html>Forbidden</html>", logger);

        Assert.Null(await tokens.ResolveAsync(BasicRequest(), CancellationToken.None));
        Assert.Contains("403 (none): (none)", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"error":"invalid_client","error_description":"The specified client credentials are invalid."}""")]
    [InlineData("""{"error":"unauthorized_client","error_description":"This client application is not allowed to use the client credentials grant."}""")]
    [InlineData("""{"error":"invalid_grant","error_description":"The bot no longer belongs to an organization."}""")]
    public async Task What_a_caller_can_cause_is_refused_quietly(string body)
    {
        var logger = new ListLogger();
        var tokens = Tokens(HttpStatusCode.BadRequest, body, logger);

        Assert.Null(await tokens.ResolveAsync(BasicRequest(), CancellationToken.None));
        Assert.Empty(logger.Entries);
    }

    private static CallerTokens Tokens(HttpStatusCode status, string body, ListLogger logger)
        => new(new StubClients(status, body), new MemoryCache(new MemoryCacheOptions()), TimeProvider.System, logger);

    private static HttpRequest BasicRequest()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("trekky.example");
        context.Request.Headers.Authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ClientId}:{Secret}"));
        return context.Request;
    }

    private sealed class StubClients(HttpStatusCode status, string body) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(new StubHandler(status, body)) { BaseAddress = new Uri("http://api:8080/") };
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private sealed class ListLogger : ILogger<CallerTokens>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
