using Microsoft.Extensions.Options;
using Trekky.Mcp.Auth;
using Trekky.Mcp.Tools;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp;

/// <summary>Wires the MCP server: options, the caller check on <c>/mcp</c>, the API client and the tools.</summary>
internal static class McpServerApp
{
    /// <summary>The path Claude and other MCP clients connect to.</summary>
    public const string McpPath = "/mcp";

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddOptions<McpServerOptions>()
            .Bind(builder.Configuration.GetSection(McpServerOptions.Section))
            .Validate(o => Uri.TryCreate(o.ApiBaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https",
                $"{McpServerOptions.Section}:{nameof(McpServerOptions.ApiBaseUrl)} must be an absolute http(s) URL.")
            // The Host goes on to the API and into the token cache's key: outside local dev, name the public one.
            .Validate(o => builder.Environment.IsDevelopment() || !string.IsNullOrWhiteSpace(o.PublicHost),
                $"{McpServerOptions.Section}:{nameof(McpServerOptions.PublicHost)} must be set outside Development (TREKKY_HOST).")
            .ValidateOnStart();

        // Request and outgoing-call logs only for warnings: the URIs carry search text and ids, and every call has two.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

        builder.Services.AddProblemDetails();
        builder.Services.AddHttpContextAccessor();
        // Cached access tokens and checked bearer tokens; bounded so unknown callers cannot grow it without limit.
        builder.Services.AddMemoryCache(o => o.SizeLimit = CallerTokens.CacheSizeLimit);
        builder.Services.AddHttpClient(TrekkyApiClient.HttpClientName, (services, client) =>
        {
            // A trailing slash, so relative paths such as api/v1/me keep any path the base URL has.
            var baseUrl = services.GetRequiredService<IOptions<McpServerOptions>>().Value.ApiBaseUrl;
            client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : $"{baseUrl}/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<CallerTokens>();
        builder.Services.AddSingleton<WriteBudget>();
        builder.Services.AddScoped<TrekkyApiClient>();

        builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "trekky", Title = "Trekky", Version = "1.0.0" })
            // No sessions: every request carries its own credentials, so any instance can answer it.
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<OrganizationTools>()
            .WithTools<WorkItemReadTools>()
            .WithTools<WorkItemWriteTools>()
            .WithTools<DocReadTools>();

        var app = builder.Build();

        app.UseExceptionHandler();
        app.MapGet("/health", () => TypedResults.Ok(new { status = "ok" }));
        app.UseWhen(context => context.Request.Path.StartsWithSegments(McpPath), branch => branch.UseMiddleware<CallerMiddleware>());
        app.MapMcp(McpPath);

        return app;
    }
}
