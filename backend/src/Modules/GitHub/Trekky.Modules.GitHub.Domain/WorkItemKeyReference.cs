using System.Text.RegularExpressions;

namespace Trekky.Modules.GitHub.Domain;

/// <summary>
/// A work item key (<c>TREK-79</c>) that a branch or pull request title names (TREK-79): the branch first
/// (<c>TREK-79-short-description</c>), else a title that starts with the key (<c>TREK-79: …</c>). The project key has
/// the projects module's form (a capital letter, then 1 to 9 capitals or digits); a lower-case branch counts too.
/// </summary>
internal sealed partial record WorkItemKeyReference(string ProjectKey, int Number)
{
    public override string ToString() => $"{ProjectKey}-{Number}";

    /// <summary>The key in <paramref name="branch"/>, else at the start of <paramref name="title"/>; <c>null</c> when neither names one.</summary>
    public static WorkItemKeyReference? Find(string? branch, string? title)
        => Read(BranchKey(), branch) ?? Read(TitleKey(), title);

    private static WorkItemKeyReference? Read(Regex pattern, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = pattern.Match(text);
        return match.Success && int.TryParse(match.Groups["number"].Value, out var number) && number > 0
            ? new WorkItemKeyReference(match.Groups["project"].Value.ToUpperInvariant(), number)
            : null;
    }

    // The whole branch name: TREK-79 or TREK-79-anything. A folder prefix (feature/TREK-79) is not read.
    [GeneratedRegex(@"\A(?<project>[A-Za-z][A-Za-z0-9]{1,9})-(?<number>[0-9]{1,9})(?:-|\z)", RegexOptions.CultureInvariant, 100)]
    private static partial Regex BranchKey();

    // A title that starts with the key, then a word boundary: "TREK-79: …", "TREK-79 …", "[TREK-79] …" is not read.
    [GeneratedRegex(@"\A\s*(?<project>[A-Z][A-Z0-9]{1,9})-(?<number>[0-9]{1,9})\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex TitleKey();
}
