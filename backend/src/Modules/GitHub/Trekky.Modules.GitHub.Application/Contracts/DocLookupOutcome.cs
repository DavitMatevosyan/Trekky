namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Whether a project's docs could be checked.</summary>
public enum DocLookupOutcome
{
    /// <summary>The docs folder was read (from the cache when GitHub cannot be reached just now).</summary>
    Ok,

    /// <summary>The project has no docs repository linked, or the GitHub App is not set up or was uninstalled.</summary>
    NotLinked,

    /// <summary>GitHub cannot be reached and nothing is cached yet.</summary>
    Unavailable,
}
