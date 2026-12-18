using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp.Tools;

/// <summary>Finding and reading work items.</summary>
[McpServerToolType]
internal sealed class WorkItemReadTools(TrekkyApiClient api)
{
    // ADR-0042: an item's comments and history come capped and paginated, so one call stays small.
    private const int DetailPageSize = 20;

    [McpServerTool(Name = "search_work_items", Title = "Search work items", ReadOnly = true, OpenWorld = false)]
    [Description("Lists a project's work items, newest update first, with optional filters that combine with AND (several values of one filter combine with OR). By default an epic in Done and everything under it are left out. Returns items, totalCount and nextCursor.")]
    public async Task<string> SearchWorkItemsAsync(
        [Description("The project's key, e.g. TREK.")] string projectKey,
        [Description("Text to look for: a key prefix (TREK-4) or words in the title.")] string? query = null,
        [Description("Only these statuses: todo, in_progress, in_review, done.")] string[]? status = null,
        [Description("Only these types: epic, story, task, subtask, bug, tech_debt.")] string[]? type = null,
        [Description("Only items assigned to one of these: \"me\", \"none\" (unassigned), or a member's name, email or user id.")] string[]? assignee = null,
        [Description("Only items under this item at any depth (an epic's stories, tasks and subtasks): its key.")] string? parentKey = null,
        [Description("true: only items not in Done.")] bool? openOnly = null,
        [Description("true: keep epics in Done and everything under them.")] bool? includeCompletedEpics = null,
        [Description("At most this many items, 1 to 100 (default 50).")] int? limit = null,
        [Description("nextCursor from the previous page, to read the next one.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var projectId = await api.ProjectIdAsync(projectKey, cancellationToken);
        var assignees = new List<string>();
        foreach (var person in assignee ?? [])
        {
            // "me" and "none" are filter values the API knows; anyone else is looked up by name.
            assignees.Add(string.Equals(person.Trim(), TrekkyLookups.Me, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(person.Trim(), TrekkyLookups.None, StringComparison.OrdinalIgnoreCase)
                ? person.Trim().ToLowerInvariant()
                : await api.MemberIdAsync(person, cancellationToken));
        }

        var filters = new Query()
            .Add("q", query)
            .Add("status", status)
            .Add("type", type)
            .Add("assignee", assignees)
            .Add("parent", parentKey)
            .Add("open", openOnly == true ? "true" : null)
            .Add("completedEpics", includeCompletedEpics == true ? "show" : null)
            .Add("limit", limit)
            .Add("cursor", cursor);
        var page = await api.GetAsync($"api/v1/projects/{projectId}/work-items{filters}", cancellationToken);
        return page.RequiredBody.ToJsonString();
    }

    [McpServerTool(Name = "get_work_item", Title = "Get a work item", ReadOnly = true, OpenWorld = false)]
    [Description("Gets one work item by its key (e.g. TREK-42): its fields, description, parent, children, the statuses it may move to next (allowedTransitions), its comments (oldest first, 20 a page) and its linked docs (path, title, and state: ok; missing when the doc is gone from GitHub, a broken link; or unknown when it could not be checked, with docs saying not_linked or unavailable when the whole project could not; read one with read_doc). Its history of changes (newest first, 20 a page) comes only when asked for.")]
    public async Task<string> GetWorkItemAsync(
        [Description("The item's key, e.g. TREK-42.")] string key,
        [Description("Include the description (default true); false leaves the long text out.")] bool includeDescription = true,
        [Description("Include the comments (default true).")] bool includeComments = true,
        [Description("comments.nextCursor from the previous call, to read the next page of comments.")] string? commentsCursor = null,
        [Description("Include the linked docs (default true).")] bool includeDocs = true,
        [Description("Include the history of changes (default false).")] bool includeHistory = false,
        [Description("history.nextCursor from the previous call, to read the next page of history.")] string? historyCursor = null,
        CancellationToken cancellationToken = default)
    {
        var item = (await api.WorkItemAsync(key, cancellationToken)).RequiredBody.DeepClone().AsObject();
        var id = item["id"]!.GetValue<string>();
        if (!includeDescription)
        {
            item.Remove("descriptionMd");
        }

        var result = new JsonObject { ["item"] = item };
        if (includeComments)
        {
            var page = new Query().Add("limit", DetailPageSize).Add("cursor", commentsCursor);
            result["comments"] = (await api.GetAsync($"api/v1/work-items/{id}/comments{page}", cancellationToken)).RequiredBody.DeepClone();
        }

        if (includeDocs)
        {
            result["docs"] = (await api.GetAsync($"api/v1/work-items/{id}/doc-links", cancellationToken)).RequiredBody.DeepClone();
        }

        if (includeHistory)
        {
            var page = new Query().Add("limit", DetailPageSize).Add("cursor", historyCursor);
            result["history"] = (await api.GetAsync($"api/v1/work-items/{id}/history{page}", cancellationToken)).RequiredBody.DeepClone();
        }

        return result.ToJsonString();
    }
}
