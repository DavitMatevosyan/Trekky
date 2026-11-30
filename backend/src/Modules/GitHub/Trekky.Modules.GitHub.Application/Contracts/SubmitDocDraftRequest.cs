namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/docs/drafts/{draftId}/submit</c>: the edit summary.</summary>
/// <param name="Summary">What changed and why. Its first line becomes the pull request's title.</param>
public sealed record SubmitDocDraftRequest(string? Summary);
