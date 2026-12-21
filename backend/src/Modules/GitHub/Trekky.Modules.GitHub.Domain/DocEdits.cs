using System.Text;

namespace Trekky.Modules.GitHub.Domain;

/// <summary>How a submitted doc edit is written to GitHub (TREK-76, ADR-0035): its branch, commit message and pull request.</summary>
internal static class DocEdits
{
    public const int PullRequestTitleMaxLength = 100;

    private const int SlugMaxLength = 40;

    /// <summary>
    /// The branch for an edit of <paramref name="path"/>: <c>docs/&lt;slug&gt;-&lt;short id&gt;</c>, the slug from the
    /// file name (<c>guide/Set Up.md</c> → <c>set-up</c>).
    /// </summary>
    public static string BranchFor(string path, string shortId)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentException.ThrowIfNullOrEmpty(shortId);
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name[..dot] : name;

        var slug = new StringBuilder();
        foreach (var c in stem.ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var text = slug.ToString().Trim('-');
        if (text.Length > SlugMaxLength)
        {
            text = text[..SlugMaxLength].TrimEnd('-');
        }

        return $"docs/{(text.Length == 0 ? "doc" : text)}-{shortId}";
    }

    /// <summary>The edit summary as written, with line breaks made uniform and surrounding blank space removed.</summary>
    public static string NormalizeSummary(string summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return summary.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
    }

    /// <summary>
    /// The commit message: the summary, then a <c>Co-authored-by</c> trailer for the Trekky user, so GitHub credits them
    /// next to the app that made the commit. Without an email there is no trailer (GitHub needs one to credit anybody).
    /// </summary>
    public static string CommitMessage(string summary, string userName, string? userEmail)
    {
        var message = NormalizeSummary(summary);
        if (string.IsNullOrWhiteSpace(userEmail))
        {
            return message;
        }

        return $"{message}\n\nCo-authored-by: {TrailerText(userName)} <{TrailerText(userEmail)}>";
    }

    /// <summary>The pull request title: the summary's first line, shortened to <see cref="PullRequestTitleMaxLength"/>.</summary>
    public static string PullRequestTitle(string summary)
    {
        var first = NormalizeSummary(summary).Split('\n')[0].Trim();
        return first.Length <= PullRequestTitleMaxLength ? first : first[..(PullRequestTitleMaxLength - 1)].TrimEnd() + "…";
    }

    /// <summary>The pull request body: the summary, then who edited which doc in Trekky, with a link to it.</summary>
    public static string PullRequestBody(string summary, string userName, string path, string trekkyUrl)
        => $"{NormalizeSummary(summary)}\n\n---\nEdited in Trekky by {MarkdownText(TrailerText(userName))}: "
            + $"[{TrailerText(path).Replace("[", "\\[", StringComparison.Ordinal).Replace("]", "\\]", StringComparison.Ordinal)}]({trekkyUrl})";

    /// <summary>The pull request body of a move (TREK-131): the summary, then who moved which doc where in Trekky.</summary>
    /// <param name="trekkyUrl">The doc's page in Trekky at its new path, or <c>null</c> when Trekky's address is unknown.</param>
    public static string MovePullRequestBody(string summary, string userName, string from, string to, string? trekkyUrl)
    {
        var target = MarkdownText(TrailerText(to));
        return $"{NormalizeSummary(summary)}\n\n---\nMoved in Trekky by {MarkdownText(TrailerText(userName))}: "
            + $"{MarkdownText(TrailerText(from))} → {(trekkyUrl is null ? target : $"[{target}]({trekkyUrl})")}";
    }

    /// <summary>
    /// Plain text inside Markdown: every ASCII punctuation character escaped, so a display name like
    /// <c>[Team](https://x)</c> or <c>@org/team</c> shows as written instead of a link or a mention.
    /// </summary>
    private static string MarkdownText(string value)
    {
        var text = new StringBuilder(value.Length * 2);
        foreach (var c in value)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == ' ' || c > 127)
            {
                text.Append(c);
            }
            else
            {
                text.Append('\\').Append(c);
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// Text safe inside a trailer or a Markdown line: angle brackets dropped, line breaks and other control characters
    /// turned into spaces, runs of spaces collapsed.
    /// </summary>
    private static string TrailerText(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            var next = char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c;
            if (next is '<' or '>' || (next == ' ' && (text.Length == 0 || text[^1] == ' ')))
            {
                continue;
            }

            text.Append(next);
        }

        return text.ToString().TrimEnd();
    }
}
