namespace Trekky.Modules.GitHub.Domain;

/// <summary>Where a submitted doc edit's pull request stands (TREK-76), as <see cref="PullRequestStatuses.Of"/> reads it.</summary>
internal enum PullRequestStatus
{
    /// <summary>Open, with nothing pending or failing that Trekky can see.</summary>
    Open,

    /// <summary>Open, with checks still running on its head commit.</summary>
    ChecksRunning,

    /// <summary>Open, with a check that failed.</summary>
    ChecksFailed,

    /// <summary>Open, and a reviewer's latest review asks for changes.</summary>
    ChangesRequested,

    /// <summary>Open, and approved with no review asking for changes.</summary>
    Approved,

    Merged,

    /// <summary>Closed without merging.</summary>
    Closed,
}
