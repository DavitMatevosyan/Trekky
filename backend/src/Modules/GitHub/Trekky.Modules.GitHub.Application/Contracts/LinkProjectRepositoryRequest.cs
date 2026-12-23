namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Body of <c>PUT /api/v1/projects/{projectId}/github</c>.</summary>
/// <param name="InstallationId">The connection (<see cref="GitHubConnection.Id"/>) that reaches the repository.</param>
/// <param name="Repository"><c>owner/name</c>.</param>
/// <param name="DocsPath">The docs folder; <c>docs/</c> when omitted, <c>""</c> or <c>/</c> for the repository root.</param>
/// <param name="Branch">The branch; <c>dev</c> when omitted.</param>
/// <param name="DoneBranch">
/// The branch whose merged pull requests move their work items to Done (TREK-79); when omitted, the current one is kept,
/// or <c>dev</c> for a new link. It need not exist yet.
/// </param>
public sealed record LinkProjectRepositoryRequest(
    Guid? InstallationId, string? Repository, string? DocsPath, string? Branch, string? DoneBranch = null);
