namespace Trekky.SharedKernel.Events;

/// <summary>Who caused an event: <c>user</c>, <c>agent</c>, <c>system</c> or <c>github</c> (the last two with no id).</summary>
public sealed record EventActor(string Type, Guid? Id)
{
    public const string UserType = "user";

    public const string SystemType = "system";

    public const string GitHubType = "github";

    /// <summary>Trekky itself, e.g. after it saw something happen on GitHub (TREK-131).</summary>
    public static EventActor System { get; } = new(SystemType, null);

    /// <summary>
    /// GitHub, when a webhook from it changed something (TREK-79, ADR-0045). The event's payload names what on GitHub
    /// did it, in <c>"via"</c>.
    /// </summary>
    public static EventActor GitHub { get; } = new(GitHubType, null);

    public static EventActor User(Guid userId) => new(UserType, userId);
}
