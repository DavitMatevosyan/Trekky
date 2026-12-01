using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Repositories;

namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>A draft with its row version, which the API sends as the ETag and expects back in <c>If-Match</c>.</summary>
internal sealed record VersionedDocDraft(DocDraftView Draft, uint Version)
{
    public string ETag => VersionedProjectRepositoryLink.ETagFor(Version);
}
