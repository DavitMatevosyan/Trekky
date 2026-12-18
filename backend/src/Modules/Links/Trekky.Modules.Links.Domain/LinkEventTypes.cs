namespace Trekky.Modules.Links.Domain;

/// <summary>Activity events the Links module emits (docs/tech/activity-events.md).</summary>
internal static class LinkEventTypes
{
    /// <summary>
    /// Entity: the work item, so the link shows in its history. Payload:
    /// <c>{ "linkId": "…", "path": "guide/setup.md", "title": "Setup", "url": "https://github.com/…" }</c>.
    /// </summary>
    public const string WorkItemDocLinked = "WorkItemDocLinked";

    /// <summary>Entity: the work item. Payload: <c>{ "linkId": "…", "path": "guide/setup.md" }</c>.</summary>
    public const string WorkItemDocUnlinked = "WorkItemDocUnlinked";
}
