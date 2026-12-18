namespace Trekky.Modules.Links.Domain;

/// <summary>The kinds of entity a link end can be (ADR-0043).</summary>
internal static class LinkEntityTypes
{
    /// <summary>A work item: id = its id, key = its key (<c>TREK-78</c>).</summary>
    public const string WorkItem = "work_item";

    /// <summary>A doc in a project's docs repository: id = the project, key = the path inside the docs folder.</summary>
    public const string Doc = "doc";
}
