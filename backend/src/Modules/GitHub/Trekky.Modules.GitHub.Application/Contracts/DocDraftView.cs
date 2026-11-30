namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>The signed-in user's draft of one doc (TREK-76).</summary>
/// <param name="Path">The doc's path inside the docs folder.</param>
/// <param name="BaseBlobSha">The version the draft started from; <c>null</c> for a new doc.</param>
public sealed record DocDraftView(
    Guid Id, string Path, string? BaseBlobSha, string Content, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
