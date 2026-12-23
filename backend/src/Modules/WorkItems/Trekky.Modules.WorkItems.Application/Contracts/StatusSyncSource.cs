namespace Trekky.Modules.WorkItems.Application.Contracts;

/// <summary>
/// What on GitHub moved the item, as the status events carry it in <c>"via"</c> (TREK-79): its pull request, or the branch
/// when it was a push.
/// </summary>
/// <param name="PullRequest">The pull request's number, when a pull request moved it.</param>
/// <param name="Url">The pull request (or branch) on GitHub.</param>
/// <param name="Branch">The branch the key was read from.</param>
public sealed record StatusSyncSource(int? PullRequest, string? Url, string? Branch);
