namespace Trekky.Modules.WorkItems.Application.Contracts;

/// <summary>What <see cref="IWorkItemStatusSync"/> did to an item.</summary>
/// <param name="Key">The item's key.</param>
/// <param name="From">Its status before.</param>
/// <param name="Steps">The statuses it moved through, in order; empty when it was left alone.</param>
public sealed record StatusSyncResult(string Key, string From, IReadOnlyList<string> Steps)
{
    /// <summary>Its status now.</summary>
    public string To => Steps.Count > 0 ? Steps[^1] : From;
}
