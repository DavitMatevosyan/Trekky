namespace Trekky.SharedKernel.Events;

/// <summary>
/// Who caused an event: <c>user</c>, <c>agent</c> or <c>system</c> (no id). <paramref name="Via"/> names what a user acted
/// through, if not Trekky itself: <see cref="AssistantToken.Via"/> for the desktop assistant (TREK-64, ADR-0045), so
/// history shows "Davit (via Assistant)". Modules never set it; Persistence adds it for the request's own user.
/// </summary>
public sealed record EventActor(string Type, Guid? Id, string? Via = null)
{
    public const string UserType = "user";

    public const string SystemType = "system";

    /// <summary>Trekky itself, e.g. after it saw something happen on GitHub (TREK-131).</summary>
    public static EventActor System { get; } = new(SystemType, null);

    public static EventActor User(Guid userId) => new(UserType, userId);
}
