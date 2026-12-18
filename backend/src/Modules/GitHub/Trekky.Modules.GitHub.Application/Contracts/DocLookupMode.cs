namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>How fresh a <see cref="IDocDirectory.LookUpAsync"/> answer must be.</summary>
public enum DocLookupMode
{
    /// <summary>
    /// For showing links: the cached docs folder however old, so a page never waits on GitHub; GitHub is asked only when
    /// nothing is cached yet. The cache is refreshed when the docs are opened (ADR-0033).
    /// </summary>
    Cached,

    /// <summary>
    /// For making a link: the docs folder refreshed when older than the viewer's 5 minutes, and a doc the cache does not
    /// list (a folder cut short at 1,000 files) checked on GitHub itself.
    /// </summary>
    Current,
}
