using System.Buffers.Text;
using System.Security.Cryptography;

namespace Trekky.Modules.Identity.Domain;

/// <summary>
/// A bot's client secret (TREK-49): 32 random bytes as base64url (43 characters). It is shown once; OpenIddict stores only
/// a hash of it (ADR-0036).
/// </summary>
internal static class BotSecret
{
    public const int ByteLength = 32;

    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ByteLength));
}
