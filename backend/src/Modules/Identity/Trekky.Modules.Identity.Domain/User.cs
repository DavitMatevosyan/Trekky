using Microsoft.AspNetCore.Identity;

namespace Trekky.Modules.Identity.Domain;

/// <summary>
/// An ASP.NET Core Identity user. Not tenant-scoped: a user can join several organizations later (v1.1). A bot (TREK-49,
/// ADR-0036) is a user too, with no email and no password: it signs in only through its client-credentials client.
/// </summary>
internal sealed class User : IdentityUser<Guid>
{
    public const int EmailMaxLength = 254;
    public const int DisplayNameMaxLength = 80;

    public User()
    {
        Id = Guid.CreateVersion7();
    }

    public string DisplayName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Whether this is a bot account (TREK-49) rather than a person; set when it is created, never changed.</summary>
    public bool IsBot { get; init; }
}
