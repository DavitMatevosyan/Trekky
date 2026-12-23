namespace Trekky.Modules.GitHub.Application.Webhooks;

/// <summary>Checks that a webhook came from GitHub (TREK-79, ADR-0045): GitHub signs each body with the app's webhook secret.</summary>
internal interface IWebhookSignature
{
    /// <summary>Whether this server has a webhook secret; without one, no webhook is accepted.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Whether <paramref name="signatureHeader"/> (<c>X-Hub-Signature-256</c>: <c>sha256=</c> and the lowercase hex
    /// HMAC-SHA256 of the raw body) matches <paramref name="body"/>. Compared in constant time.
    /// </summary>
    bool IsValid(ReadOnlySpan<byte> body, string? signatureHeader);
}
