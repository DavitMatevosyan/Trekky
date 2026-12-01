using Microsoft.Extensions.Configuration;
using Trekky.Modules.GitHub.Application.GitHub;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>
/// Links from GitHub back to the Trekky web app (TREK-76): the address is <c>GitHub:TrekkyUrl</c> when set, otherwise the
/// origin of the web client's first redirect URI (the public address in production), as invite links do. Without
/// either there is no link.
/// </summary>
internal sealed class TrekkyLinks(IConfiguration configuration)
{
    /// <summary>The doc's page in Trekky, or <c>null</c> when the web app's address is unknown.</summary>
    public string? Doc(string projectKey, string path)
    {
        var baseUrl = BaseUrl();
        return baseUrl is null ? null : $"{baseUrl}/{Uri.EscapeDataString(projectKey)}/docs/{GitHubUrls.EscapeSegments(path)}";
    }

    private string? BaseUrl()
    {
        var configured = configuration["GitHub:TrekkyUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.TrimEnd('/');
        }

        var redirect = configuration["Identity:WebClient:RedirectUris:0"];
        return Uri.TryCreate(redirect, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : null;
    }
}
