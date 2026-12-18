using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>The rule for a doc's path, for modules that store one (TREK-78).</summary>
public static class DocPaths
{
    /// <summary>The longest path Trekky accepts.</summary>
    public const int MaxLength = DocFile.PathMaxLength;

    /// <summary>
    /// Whether <paramref name="path"/> names a Markdown file inside a docs folder in its one form: relative, no
    /// <c>.</c> or <c>..</c> segments, no backslashes or control characters.
    /// </summary>
    public static bool IsDocPath(string? path) => DocPath.Normalize(path) is { } normalized && DocPath.IsMarkdown(normalized);
}
