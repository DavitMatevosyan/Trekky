namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>The answer of <see cref="IDocDirectory.LookUpAsync"/>.</summary>
/// <param name="Docs">The paths that were found, by path; only when <paramref name="Outcome"/> is <see cref="DocLookupOutcome.Ok"/>.</param>
/// <param name="Complete">
/// Whether a path left out of <paramref name="Docs"/> is surely not on the branch. <c>false</c> when the cached folder
/// is cut short and the path could not be checked on its own: it may still exist.
/// </param>
public sealed record DocLookup(DocLookupOutcome Outcome, IReadOnlyDictionary<string, DocRef> Docs, bool Complete = true)
{
    public static DocLookup Failed(DocLookupOutcome outcome) => new(outcome, new Dictionary<string, DocRef>(), Complete: false);
}
