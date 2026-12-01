namespace Trekky.Modules.GitHub.Application.GitHub;

/// <summary>GitHub refused a write because the file changed since the SHA Trekky sent (409 or 422 on a contents write).</summary>
internal sealed class GitHubWriteConflictException(string message) : Exception(message);
