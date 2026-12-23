using Microsoft.AspNetCore.Http.Metadata;

namespace Trekky.Modules.GitHub.Api.Endpoints;

/// <summary>
/// Lets Kestrel refuse a webhook body over <see cref="WebhookEndpoints.MaxBodyBytes"/> before it is read; the endpoint
/// checks again while reading, for servers that do not enforce it.
/// </summary>
internal sealed class WebhookBodySizeLimit : IRequestSizeLimitMetadata
{
    public long? MaxRequestBodySize => WebhookEndpoints.MaxBodyBytes;
}
