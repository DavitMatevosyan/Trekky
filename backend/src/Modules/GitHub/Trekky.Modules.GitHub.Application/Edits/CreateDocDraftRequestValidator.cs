using FluentValidation;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>A draft needs a Markdown path inside the docs folder, its text, and a well-formed base SHA when it has one.</summary>
internal sealed class CreateDocDraftRequestValidator : AbstractValidator<CreateDocDraftRequest>
{
    public CreateDocDraftRequestValidator()
    {
        RuleFor(r => r.Path)
            .Must(path => DocPath.Normalize(path) is { } normalized && DocPath.IsMarkdown(normalized))
            .WithMessage("Path must be a .md file inside the docs folder, like guide/setup.md.")
            .OverridePropertyName("path");

        RuleFor(r => r.Content).DraftContent().OverridePropertyName("content");

        RuleFor(r => r.BaseBlobSha).BlobSha().OverridePropertyName("baseBlobSha");
    }
}
