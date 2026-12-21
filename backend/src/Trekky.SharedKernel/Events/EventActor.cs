namespace Trekky.SharedKernel.Events;

/// <summary>Who caused an event: <c>user</c>, <c>agent</c> or <c>system</c> (no id).</summary>
public sealed record EventActor(string Type, Guid? Id)
{
    public const string UserType = "user";

    public const string SystemType = "system";

    /// <summary>Trekky itself, e.g. after it saw something happen on GitHub (TREK-131).</summary>
    public static EventActor System { get; } = new(SystemType, null);

    public static EventActor User(Guid userId) => new(UserType, userId);
}
