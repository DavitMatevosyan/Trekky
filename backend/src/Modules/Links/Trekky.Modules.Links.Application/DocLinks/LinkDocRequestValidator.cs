using FluentValidation;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.Links.Application.Contracts;

namespace Trekky.Modules.Links.Application.DocLinks;

internal sealed class LinkDocRequestValidator : AbstractValidator<LinkDocRequest>
{
    public LinkDocRequestValidator()
    {
        RuleFor(r => r.Path)
            .NotEmpty()
            .WithMessage("Give the path of a doc inside the docs folder, like guide/setup.md.")
            .MaximumLength(DocPaths.MaxLength)
            .Must(DocPaths.IsDocPath)
            .WithMessage("Give the path of a Markdown file inside the docs folder, like guide/setup.md.")
            .OverridePropertyName("path");
    }
}
