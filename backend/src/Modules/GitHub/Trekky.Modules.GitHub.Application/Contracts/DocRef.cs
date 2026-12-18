namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>A doc that exists on the project's branch.</summary>
/// <param name="Path">The path inside the docs folder, e.g. <c>guide/setup.md</c>.</param>
/// <param name="Title">The doc's first <c>#</c> heading, or its file name without the extension.</param>
/// <param name="HtmlUrl">The file on GitHub.</param>
public sealed record DocRef(string Path, string Title, string HtmlUrl);
