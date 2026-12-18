using FluentValidation;
using Trekky.Modules.GitHub.Application.Contracts;

namespace Trekky.Modules.Links.Application.DocLinks;

internal sealed class DocWorkItemsQueryValidator : AbstractValidator<DocWorkItemsQuery>
{
    public DocWorkItemsQueryValidator()
    {
        RuleFor(q => q.Path)
            .NotEmpty()
            .WithMessage("Give the path of a doc inside the docs folder, like guide/setup.md.")
            .MaximumLength(DocPaths.MaxLength)
            .Must(DocPaths.IsDocPath)
            .WithMessage("Give the path of a Markdown file inside the docs folder, like guide/setup.md.")
            .OverridePropertyName("path");

        RuleFor(q => q.Limit)
            .InclusiveBetween(1, LinkCursor.MaxLimit)
            .WithMessage($"Limit must be between 1 and {LinkCursor.MaxLimit}.")
            .OverridePropertyName("limit");

        RuleFor(q => q.Cursor)
            .Must(cursor => LinkCursor.TryDecode(cursor, out _))
            .WithMessage("The cursor is not valid; use nextCursor from the previous page.")
            .OverridePropertyName("cursor");
    }
}
