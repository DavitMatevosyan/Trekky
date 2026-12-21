namespace Trekky.Modules.GitHub.Application.GitHub;

/// <summary>One change to a tree (TREK-131): the blob <paramref name="BlobSha"/> placed at <paramref name="Path"/>, or the path removed when it is <c>null</c>.</summary>
/// <param name="Path">The path in the repository.</param>
internal sealed record GitHubTreeChange(string Path, string? BlobSha);
