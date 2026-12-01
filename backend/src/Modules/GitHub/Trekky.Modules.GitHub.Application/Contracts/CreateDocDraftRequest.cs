namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/docs/drafts</c>: start a draft of a doc, or of a new one.</summary>
/// <param name="Path">The doc's path inside the docs folder, ending in <c>.md</c> or <c>.markdown</c>.</param>
/// <param name="BaseBlobSha">The blob SHA of the doc as opened (its ETag); <c>null</c> for a new doc.</param>
public sealed record CreateDocDraftRequest(string? Path, string? Content, string? BaseBlobSha);
