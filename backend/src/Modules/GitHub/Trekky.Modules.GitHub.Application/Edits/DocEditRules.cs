using System.Text.RegularExpressions;
using FluentValidation;
using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>The field rules the draft and submit validators share (TREK-76).</summary>
internal static partial class DocEditRules
{
    public static IRuleBuilderOptions<T, string?> DraftContent<T>(this IRuleBuilder<T, string?> rule)
        => rule
            .NotNull().WithMessage("Content is required (it may be empty).")
            .MaximumLength(DocDraft.MaxContentLength).WithMessage("A doc can be at most 1 MB.");

    public static IRuleBuilderOptions<T, string?> BlobSha<T>(this IRuleBuilder<T, string?> rule)
        => rule
            .Must(sha => sha is null || Sha().IsMatch(sha))
            .WithMessage("baseBlobSha must be a Git object SHA (40 or 64 hexadecimal characters), or null for a new doc.");

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z")]
    private static partial Regex Sha();
}
