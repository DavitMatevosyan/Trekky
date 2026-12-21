using FluentValidation;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>
/// A move needs the doc's path and a new Markdown path inside the docs folder that differs from it, the blob SHA the doc
/// was opened at, and a summary like any submitted edit (TREK-131).
/// </summary>
internal sealed class MoveDocRequestValidator : AbstractValidator<MoveDocRequest>
{
    public MoveDocRequestValidator()
    {
        RuleFor(r => r.Path)
            .Must(path => DocPath.Normalize(path) is { } normalized && DocPath.IsMarkdown(normalized))
            .WithMessage("Path must be the .md file being moved, like guide/setup.md.")
            .OverridePropertyName("path");

        RuleFor(r => r.NewPath)
            .Must(path => DocPath.Normalize(path) is { } normalized && DocPath.IsMarkdown(normalized))
            .WithMessage("The new path must be a .md file inside the docs folder, like guide/setup.md.")
            .Must((request, newPath) => !string.Equals(newPath, request.Path, StringComparison.Ordinal))
            .WithMessage("The new path is the doc's current path.")
            .OverridePropertyName("newPath");

        RuleFor(r => r.BaseBlobSha)
            .NotNull().WithMessage("baseBlobSha is required: the doc's ETag when it was opened.")
            .BlobSha()
            .OverridePropertyName("baseBlobSha");

        RuleFor(r => r.Summary)
            .Must(summary => !string.IsNullOrWhiteSpace(summary)).WithMessage("Say why the doc moves.")
            .MaximumLength(DocSubmission.SummaryMaxLength)
            .WithMessage($"The summary can be at most {DocSubmission.SummaryMaxLength} characters.")
            .OverridePropertyName("summary");
    }
}
