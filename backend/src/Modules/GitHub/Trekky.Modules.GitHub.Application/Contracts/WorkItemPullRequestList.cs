namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Body of <c>GET /api/v1/work-items/{workItemId}/pull-requests</c>: newest first.</summary>
public sealed record WorkItemPullRequestList(IReadOnlyList<WorkItemPullRequest> Items);
