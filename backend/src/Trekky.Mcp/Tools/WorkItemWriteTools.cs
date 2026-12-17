using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp.Tools;

/// <summary>
/// Creating and changing work items. There is deliberately no delete tool (TREK-50). Each edit reads the item first
/// and sends its ETag, so a change someone made in between is refused (412) rather than overwritten.
/// </summary>
[McpServerToolType]
internal sealed class WorkItemWriteTools(TrekkyApiClient api)
{
    [McpServerTool(Name = "create_work_item", Title = "Create a work item", Destructive = false, OpenWorld = false)]
    [Description("Creates a work item in To Do with the project's next key and returns it. Parents follow the hierarchy: epic > story, task, bug or tech_debt > subtask.")]
    public async Task<string> CreateWorkItemAsync(
        [Description("The project's key, e.g. TREK.")] string projectKey,
        [Description("epic, story, task, subtask, bug or tech_debt.")] string type,
        [Description("A short title.")] string title,
        [Description("The description, in Markdown.")] string? description = null,
        [Description("The parent item's key, e.g. TREK-41.")] string? parentKey = null,
        CancellationToken cancellationToken = default)
    {
        var projectId = await api.ProjectIdAsync(projectKey, cancellationToken);
        var body = new JsonObject
        {
            ["type"] = type,
            ["title"] = title,
            ["descriptionMd"] = string.IsNullOrWhiteSpace(description) ? null : description,
            ["parentId"] = string.IsNullOrWhiteSpace(parentKey) ? null : await api.WorkItemIdAsync(parentKey, cancellationToken),
        };
        var created = await api.PostAsync($"api/v1/projects/{projectId}/work-items", body, ifMatch: null, cancellationToken);
        return created.RequiredBody.ToJsonString();
    }

    // Destructive: it can overwrite or clear a title, description, parent or assignee, so clients may ask first.
    [McpServerTool(Name = "update_work_item", Title = "Update a work item", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes a work item's title, description, type, parent or assignee; fields left out stay as they are. To change its status use change_status. Returns the updated item.")]
    public async Task<string> UpdateWorkItemAsync(
        [Description("The item's key, e.g. TREK-42.")] string key,
        [Description("A new title.")] string? title = null,
        [Description("A new description in Markdown; an empty string removes it.")] string? description = null,
        [Description("A new type: epic, story, task, subtask, bug or tech_debt.")] string? type = null,
        [Description("The new parent's key, or \"none\" to remove the parent.")] string? parentKey = null,
        [Description("\"me\", a member's name, email or user id, or \"none\" to unassign.")] string? assignee = null,
        CancellationToken cancellationToken = default)
    {
        var patch = new JsonObject();
        if (title is not null)
        {
            patch["title"] = title;
        }

        if (description is not null)
        {
            patch["descriptionMd"] = description.Length == 0 ? null : description;
        }

        if (type is not null)
        {
            patch["type"] = type;
        }

        if (parentKey is not null)
        {
            patch["parentId"] = IsNone(parentKey) ? null : await api.WorkItemIdAsync(parentKey, cancellationToken);
        }

        if (assignee is not null)
        {
            patch["assigneeId"] = IsNone(assignee) ? null : await api.MemberIdAsync(assignee, cancellationToken);
        }

        if (patch.Count == 0)
        {
            throw new McpException("Nothing to change: give at least one of title, description, type, parentKey or assignee.");
        }

        var current = await api.WorkItemAsync(key, cancellationToken);
        var updated = await api.PatchAsync(WorkItemPath(current), patch, ETag(current), cancellationToken);
        return updated.RequiredBody.ToJsonString();
    }

    [McpServerTool(Name = "change_status", Title = "Change a work item's status", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Moves a work item through the workflow: todo, in_progress, in_review, done. Only the moves the workflow allows succeed; otherwise the error lists the allowed next statuses (also in get_work_item's allowedTransitions). Returns the updated item.")]
    public async Task<string> ChangeStatusAsync(
        [Description("The item's key, e.g. TREK-42.")] string key,
        [Description("The new status: todo, in_progress, in_review or done.")] string status,
        CancellationToken cancellationToken = default)
    {
        var current = await api.WorkItemAsync(key, cancellationToken);
        var updated = await api.PostAsync($"{WorkItemPath(current)}/status", new JsonObject { ["to"] = status }, ETag(current), cancellationToken);
        return updated.RequiredBody.ToJsonString();
    }

    [McpServerTool(Name = "add_comment", Title = "Comment on a work item", Destructive = false, OpenWorld = false)]
    [Description("Adds a comment, in Markdown, to a work item, signed by the account this server acts as. Returns the comment.")]
    public async Task<string> AddCommentAsync(
        [Description("The item's key, e.g. TREK-42.")] string key,
        [Description("The comment, in Markdown.")] string body,
        CancellationToken cancellationToken = default)
    {
        var id = await api.WorkItemIdAsync(key, cancellationToken);
        var comment = await api.PostAsync($"api/v1/work-items/{id}/comments", new JsonObject { ["bodyMd"] = body }, ifMatch: null, cancellationToken);
        return comment.RequiredBody.ToJsonString();
    }

    private static bool IsNone(string value) => string.Equals(value.Trim(), TrekkyLookups.None, StringComparison.OrdinalIgnoreCase);

    private static string WorkItemPath(ApiResult item) => $"api/v1/work-items/{item.RequiredBody["id"]!.GetValue<string>()}";

    private static string ETag(ApiResult item)
        => item.ETag ?? throw new InvalidOperationException("The Trekky API sent a work item without an ETag.");
}
