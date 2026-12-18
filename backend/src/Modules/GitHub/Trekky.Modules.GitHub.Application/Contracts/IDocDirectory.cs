namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>
/// Finds docs of a project's linked repository for other modules (ADR-0009: they use only these public contracts), from
/// the same cache as the docs viewer and with its refresh rules (ADR-0033). Another organization's project is
/// invisible under RLS, so its docs look unlinked.
/// </summary>
public interface IDocDirectory
{
    /// <summary>
    /// Which of <paramref name="paths"/> (paths inside the docs folder) are Markdown files on the project's branch now.
    /// A path that is not there is left out of <see cref="DocLookup.Docs"/>; when the outcome is not
    /// <see cref="DocLookupOutcome.Ok"/>, nothing could be checked. <paramref name="mode"/> says whether the answer may
    /// come from the cache however old (to show links) or must be current (to make one).
    /// </summary>
    Task<DocLookup> LookUpAsync(
        Guid projectId, IReadOnlyCollection<string> paths, DocLookupMode mode, CancellationToken cancellationToken);
}
