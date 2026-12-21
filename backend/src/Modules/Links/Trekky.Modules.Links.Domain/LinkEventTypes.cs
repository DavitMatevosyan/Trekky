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

    /// <summary>
    /// Entity: the work item; actor: system. A linked doc was moved through Trekky and the link followed it (TREK-131).
    /// Payload: <c>{ "linkId": "…", "from": "guide/setup.md", "to": "guide/install.md", "pullRequest": 42,
    /// "pullRequestUrl": "https://github.com/…" }</c>, plus <c>"merged": true</c> when the item already linked to the new
    /// path, so this link was removed into that one.
    /// </summary>
    public const string WorkItemDocLinkMoved = "WorkItemDocLinkMoved";
}
