using FluentValidation;
using Trekky.Modules.GitHub.Application.Contracts;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>A save sends the draft's whole text and a well-formed base SHA when it has one.</summary>
internal sealed class SaveDocDraftRequestValidator : AbstractValidator<SaveDocDraftRequest>
{
    public SaveDocDraftRequestValidator()
    {
        RuleFor(r => r.Content).DraftContent().OverridePropertyName("content");

        RuleFor(r => r.BaseBlobSha).BlobSha().OverridePropertyName("baseBlobSha");
    }
}
