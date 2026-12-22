namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>How a draft or submit request ended (TREK-76); each maps to one HTTP answer.</summary>
internal enum DocEditOutcome
{
    Ok,
    Created,
    NotConfigured,
    NotLinked,
    InstallationGone,
    NotFound,

    /// <summary>The user already has a draft of this doc.</summary>
    DraftExists,
    IfMatchRequired,
    Stale,

    /// <summary>The doc changed on GitHub since the draft's base version.</summary>
    Conflict,

    /// <summary>The draft's text is the doc's current text.</summary>
    NoChanges,

    /// <summary>The configured branch no longer exists on GitHub.</summary>
    BranchMissing,

    /// <summary>Another submit of the same draft is under way.</summary>
    Submitting,

    /// <summary>A move's new path is taken on GitHub (TREK-131).</summary>
    TargetExists,

    /// <summary>The same move already has an open pull request (TREK-131).</summary>
    MoveOpen,
}
