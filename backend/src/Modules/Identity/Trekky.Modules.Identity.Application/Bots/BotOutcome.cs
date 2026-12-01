namespace Trekky.Modules.Identity.Application.Bots;

/// <summary>The result of adding a bot or changing its secret (TREK-49).</summary>
internal enum BotOutcome
{
    Done,

    /// <summary>No such bot in the caller's organization (never was, removed, or a person).</summary>
    NotFound,

    /// <summary>The caller's role may not: only an Owner adds Admin bots or manages their secrets.</summary>
    RoleNotAllowed,
}
