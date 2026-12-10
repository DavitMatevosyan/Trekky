using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Api.Tests;

/// <summary>
/// The Trekky MCP server (TREK-50) in front of the real API of <see cref="TrekkyApiFactory"/>: its API calls go to the
/// API's in-memory server, and clients reach it at https://localhost/mcp, the origin the API's tokens are issued for.
/// </summary>
internal sealed class TrekkyMcpFactory(TrekkyApiFactory api) : WebApplicationFactory<Trekky.Mcp.Program>
{
    public static readonly Uri Origin = new("https://localhost");

    public static readonly Uri Endpoint = new(Origin, "/mcp");

    public static string Basic(string clientId, string clientSecret)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));

    /// <summary>An MCP client that sends this Authorization header with every request.</summary>
    public Task<McpClient> ConnectAsync(AuthenticationHeaderValue authorization)
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = Endpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = authorization.ToString() },
            },
            CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Origin }),
            loggerFactory: null,
            ownsHttpClient: true);
        return McpClient.CreateAsync(transport);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mcp:ApiBaseUrl"] = Origin.ToString(),
            ["Mcp:PublicHost"] = Origin.Authority,
        }));
        builder.ConfigureServices(services => services.AddHttpClient(TrekkyApiClient.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler()));
    }
}
