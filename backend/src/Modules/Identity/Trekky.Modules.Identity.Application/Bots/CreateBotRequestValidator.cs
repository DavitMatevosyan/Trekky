using FluentValidation;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Domain;

namespace Trekky.Modules.Identity.Application.Bots;

/// <summary>Input rules for <c>POST /api/v1/bots</c> (TREK-49). Who may add which role is checked by the service.</summary>
internal sealed class CreateBotRequestValidator : AbstractValidator<CreateBotRequest>
{
    public CreateBotRequestValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(r => r.DisplayName == null ? string.Empty : r.DisplayName.Trim())
            .NotEmpty().WithMessage("Name is required.")
            .MaximumLength(User.DisplayNameMaxLength).WithMessage($"Name must be at most {User.DisplayNameMaxLength} characters.")
            .OverridePropertyName("displayName");

        RuleFor(r => r.Role)
            .Must(role => role is null || MemberRules.IsBotRole(role))
            .WithMessage($"Role must be one of: {string.Join(", ", MemberRules.BotAssignable)}. A bot cannot be an Owner.")
            .OverridePropertyName("role");
    }
}
