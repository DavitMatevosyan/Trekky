using System.ComponentModel;
using ModelContextProtocol.Server;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp.Tools;

/// <summary>Projects and people of the caller's organization.</summary>
[McpServerToolType]
internal sealed class OrganizationTools(TrekkyApiClient api)
{
    [McpServerTool(Name = "list_projects", Title = "List projects", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the organization's Trekky projects by name, with each project's key (the prefix of its work item keys, e.g. TREK) and item count.")]
    public async Task<string> ListProjectsAsync(
        [Description("At most this many projects, 1 to 100 (default 50).")] int? limit = null,
        [Description("nextCursor from the previous page, to read the next one.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var query = new Query().Add("limit", limit).Add("cursor", cursor);
        return (await api.GetAsync($"api/v1/projects{query}", cancellationToken)).RequiredBody.ToJsonString();
    }

    [McpServerTool(Name = "list_members", Title = "List members", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the organization's members (people and bots) with their user id, display name, email and role. Use it to find who to assign work to.")]
    public async Task<string> ListMembersAsync(CancellationToken cancellationToken = default)
        => (await api.GetAsync("api/v1/members", cancellationToken)).RequiredBody.ToJsonString();
}
