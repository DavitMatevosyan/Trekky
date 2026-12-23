namespace Trekky.Modules.WorkItems.Application.Contracts;

/// <summary>
/// How far the code for a work item has come on GitHub (TREK-79, ADR-0045); <see cref="IWorkItemStatusSync"/> moves the
/// item's status to follow it.
/// </summary>
public enum DevelopmentStage
{
    /// <summary>A branch for the item was pushed, or its pull request opened as a draft: In Progress.</summary>
    Started,

    /// <summary>Its pull request was opened, reopened or marked ready for review: In Review.</summary>
    InReview,

    /// <summary>Its pull request was merged into the project's done branch: Done.</summary>
    Merged,

    /// <summary>Its pull request was closed without merging: back to In Progress, but only from In Review.</summary>
    Closed,
}
