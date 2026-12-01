namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>The signed-in user's drafts in a project, most recently saved first.</summary>
public sealed record DocDraftList(IReadOnlyList<DocDraftSummary> Items);
