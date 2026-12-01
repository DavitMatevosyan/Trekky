namespace Trekky.Modules.Identity.Application.Contracts;

/// <summary>Whether a member is a person or a bot (TREK-49: a client-credentials account), as <see cref="Member.Kind"/> says.</summary>
public static class MemberKinds
{
    public const string Person = "person";

    public const string Bot = "bot";
}
