namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>
/// Body of <c>PUT /api/v1/projects/{projectId}/docs/drafts/{draftId}</c>: the draft's whole text, and the version it now
/// builds on (after merging a conflicting change, the SHA of that change).
/// </summary>
public sealed record SaveDocDraftRequest(string? Content, string? BaseBlobSha);
