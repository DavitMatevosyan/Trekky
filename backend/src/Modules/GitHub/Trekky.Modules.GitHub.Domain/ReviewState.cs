namespace Trekky.Modules.GitHub.Domain;

/// <summary>What a pull request review concluded; comments are <see cref="Other"/>.</summary>
internal enum ReviewState
{
    Other,
    Approved,
    ChangesRequested,

    /// <summary>A review a maintainer dismissed: the reviewer's earlier verdicts no longer count.</summary>
    Dismissed,
}
