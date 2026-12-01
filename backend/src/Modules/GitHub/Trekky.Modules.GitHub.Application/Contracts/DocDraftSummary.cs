namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>One of the signed-in user's drafts in a list (TREK-76); <see cref="IsNew"/> for a doc that doesn't exist yet.</summary>
public sealed record DocDraftSummary(Guid Id, string Path, bool IsNew, DateTimeOffset UpdatedAt);
