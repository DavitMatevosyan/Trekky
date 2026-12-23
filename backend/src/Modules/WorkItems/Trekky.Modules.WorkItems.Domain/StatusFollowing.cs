namespace Trekky.Modules.WorkItems.Domain;

/// <summary>
/// Where an item's status goes when it follows its code on GitHub (TREK-79): forward through every status between the
/// current one and the target, never out of Done, and nothing when it is already at or past the target. The one move
/// back is a closed pull request taking an item in review back to In Progress.
/// </summary>
internal static class StatusFollowing
{
    /// <summary>A forward move to <paramref name="target"/>: the statuses to pass through, in order.</summary>
    public static IReadOnlyList<string> Forward(string current, string target)
    {
        var from = IndexOf(current);
        var to = IndexOf(target);
        if (from < 0 || to < 0 || current == WorkItemStatuses.Done || from >= to)
        {
            return [];
        }

        return WorkItemStatuses.All.Skip(from + 1).Take(to - from).ToList();
    }

    /// <summary>A pull request closed without merging: In Review goes back to In Progress; any other status stays.</summary>
    public static IReadOnlyList<string> Closed(string current)
        => current == WorkItemStatuses.InReview ? [WorkItemStatuses.InProgress] : [];

    private static int IndexOf(string status)
    {
        for (var i = 0; i < WorkItemStatuses.All.Count; i++)
        {
            if (WorkItemStatuses.All[i] == status)
            {
                return i;
            }
        }

        return -1;
    }
}
