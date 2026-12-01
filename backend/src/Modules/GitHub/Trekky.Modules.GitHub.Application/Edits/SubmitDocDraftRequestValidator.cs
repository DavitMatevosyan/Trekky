using FluentValidation;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Domain;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>An edit summary is required: it becomes the commit message and the pull request's title and description.</summary>
internal sealed class SubmitDocDraftRequestValidator : AbstractValidator<SubmitDocDraftRequest>
{
    public SubmitDocDraftRequestValidator()
    {
        RuleFor(r => r.Summary)
            .Must(summary => !string.IsNullOrWhiteSpace(summary)).WithMessage("Say what you changed and why.")
            .MaximumLength(DocSubmission.SummaryMaxLength)
            .WithMessage($"The summary can be at most {DocSubmission.SummaryMaxLength} characters.")
            .OverridePropertyName("summary");
    }
}
