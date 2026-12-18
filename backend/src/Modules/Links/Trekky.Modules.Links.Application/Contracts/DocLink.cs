namespace Trekky.Modules.Links.Application.Contracts;

/// <summary>A doc linked to a work item (TREK-78).</summary>
/// <param name="Id">The link's id; <c>DELETE …/doc-links/{id}</c> removes it.</param>
/// <param name="Path">The doc's path inside the project's docs folder.</param>
/// <param name="Title">The doc's title now; <c>null</c> unless <paramref name="State"/> is <c>ok</c>.</param>
/// <param name="HtmlUrl">The file on GitHub; <c>null</c> when the doc is missing.</param>
/// <param name="State">
/// <c>ok</c>: the doc is on the branch; <c>missing</c>: it is not (deleted or renamed on GitHub), a broken link;
/// <c>unknown</c>: the docs could not be checked (no repository linked, or GitHub unreachable with nothing cached).
/// </param>
public sealed record DocLink(Guid Id, string Path, string? Title, string? HtmlUrl, string State, DateTimeOffset CreatedAt);
