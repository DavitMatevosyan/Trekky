namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Body of <c>POST /api/v1/projects/{projectId}/docs/moves</c>: rename or move a doc inside the docs folder (TREK-131).</summary>
/// <param name="Path">The doc's current path inside the docs folder.</param>
/// <param name="NewPath">Where it moves to, inside the docs folder, ending in <c>.md</c> or <c>.markdown</c>.</param>
/// <param name="BaseBlobSha">The blob SHA of the doc as opened (its ETag); the move is refused when it changed since.</param>
/// <param name="Summary">Why it moves. Its first line becomes the pull request's title.</param>
public sealed record MoveDocRequest(string? Path, string? NewPath, string? BaseBlobSha, string? Summary);
