using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Trekky.Modules.GitHub.Application.Webhooks;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>GitHub's <c>X-Hub-Signature-256</c> check with <see cref="GitHubOptions.WebhookSecret"/> (TREK-79, ADR-0046).</summary>
internal sealed class WebhookSignature(IOptions<GitHubOptions> options) : IWebhookSignature
{
    private const string Prefix = "sha256=";

    private readonly byte[]? _secret = string.IsNullOrEmpty(options.Value.WebhookSecret)
        ? null
        : Encoding.UTF8.GetBytes(options.Value.WebhookSecret);

    public bool IsConfigured => _secret is not null;

    public bool IsValid(ReadOnlySpan<byte> body, string? signatureHeader)
        => _secret is not null && Matches(_secret, body, signatureHeader);

    internal static bool Matches(byte[] secret, ReadOnlySpan<byte> body, string? signatureHeader)
    {
        if (signatureHeader is null || !signatureHeader.StartsWith(Prefix, StringComparison.Ordinal)
            || signatureHeader.Length != Prefix.Length + (2 * HMACSHA256.HashSizeInBytes))
        {
            return false;
        }

        Span<byte> presented = stackalloc byte[HMACSHA256.HashSizeInBytes];
        if (Convert.FromHexString(signatureHeader.AsSpan(Prefix.Length), presented, out _, out var written)
            != System.Buffers.OperationStatus.Done || written != presented.Length)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(secret, body, expected);
        return CryptographicOperations.FixedTimeEquals(expected, presented);
    }
}
