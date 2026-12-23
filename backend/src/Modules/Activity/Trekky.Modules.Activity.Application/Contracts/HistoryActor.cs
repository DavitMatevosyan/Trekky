namespace Trekky.Modules.Activity.Application.Contracts;

/// <summary>Who caused an event: <c>user</c>, <c>agent</c> or <c>system</c>.</summary>
/// <param name="DisplayName">The user's name now; <c>null</c> for <c>system</c> or someone no longer in the organization.</param>
/// <param name="Via">
/// What the user acted through, if not Trekky itself: <c>assistant</c> for the desktop assistant (ADR-0045), shown as
/// "Davit (via Assistant)"; otherwise <c>null</c>.
/// </param>
public sealed record HistoryActor(string Type, Guid? Id, string? DisplayName, string? Via);
