namespace Trekky.Modules.GitHub.Domain;

/// <summary>A <see cref="LinkedPullRequest"/>'s state as the item page shows it.</summary>
internal static class LinkedPullRequestStates
{
    public const string Open = "open";

    public const string Draft = "draft";

    public const string Merged = "merged";

    /// <summary>Closed without merging.</summary>
    public const string Closed = "closed";

    public static string Of(bool open, bool draft, bool merged)
        => merged ? Merged : !open ? Closed : draft ? Draft : Open;
}
