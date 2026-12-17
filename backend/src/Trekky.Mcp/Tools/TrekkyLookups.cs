using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using Trekky.Mcp.TrekkyApi;

namespace Trekky.Mcp.Tools;

/// <summary>
/// The names a model uses (project keys, item keys, people) turned into the ids the API takes, each through the API
/// itself, so a lookup sees only what the caller may see.
/// </summary>
internal static partial class TrekkyLookups
{
    /// <summary>The value that clears a parent or an assignee.</summary>
    public const string None = "none";

    /// <summary>The value for the account this server acts as.</summary>
    public const string Me = "me";

    public static async Task<string> ProjectIdAsync(this TrekkyApiClient api, string projectKey, CancellationToken cancellationToken)
    {
        var project = await api.GetAsync($"api/v1/projects/by-key/{ProjectKey(projectKey)}", cancellationToken);
        return Id(project.RequiredBody);
    }

    /// <summary>The item and its current ETag, read right before an edit.</summary>
    public static Task<ApiResult> WorkItemAsync(this TrekkyApiClient api, string key, CancellationToken cancellationToken)
        => api.GetAsync($"api/v1/work-items/by-key/{ItemKey(key)}", cancellationToken);

    public static async Task<string> WorkItemIdAsync(this TrekkyApiClient api, string key, CancellationToken cancellationToken)
        => Id((await api.WorkItemAsync(key, cancellationToken)).RequiredBody);

    /// <summary>
    /// A member's user id from <see cref="Me"/>, a user id, an email or a display name (case-insensitive); an unknown
    /// or ambiguous name is a tool error that lists who would match.
    /// </summary>
    public static async Task<string> MemberIdAsync(this TrekkyApiClient api, string person, CancellationToken cancellationToken)
    {
        person = Required(person, "assignee").Trim();
        if (string.Equals(person, Me, StringComparison.OrdinalIgnoreCase))
        {
            var me = await api.GetAsync("api/v1/me", cancellationToken);
            return Id(me.RequiredBody["user"]!);
        }

        var members = (await api.GetAsync("api/v1/members", cancellationToken)).RequiredBody["items"]?.AsArray() ?? [];
        var users = members.Select(m => m?["user"]).OfType<JsonNode>().ToList();
        var matches = users.Where(u => Matches(u["id"], person)).ToList();
        if (matches.Count == 0)
        {
            matches = users.Where(u => Matches(u["email"], person)).ToList();
        }

        if (matches.Count == 0)
        {
            matches = users.Where(u => Matches(u["displayName"], person)).ToList();
        }

        return matches.Count switch
        {
            1 => Id(matches[0]),
            0 => throw new McpException(
                $"No member of this organization is \"{person}\". Members: {string.Join(", ", users.Select(Describe))}."),
            _ => throw new McpException(
                $"More than one member is \"{person}\": {string.Join(", ", matches.Select(Describe))}. Use the email or the id."),
        };
    }

    /// <summary>A project key such as TREK, in any case; anything else is a tool error before it reaches a URL.</summary>
    public static string ProjectKey(string? value)
    {
        var key = Required(value, "projectKey").Trim().ToUpperInvariant();
        return ProjectKeyRegex().IsMatch(key) ? key : throw new McpException($"\"{value}\" is not a project key (like TREK).");
    }

    /// <summary>A work item key such as TREK-42, in any case; anything else is a tool error before it reaches a URL.</summary>
    public static string ItemKey(string? value)
    {
        var key = Required(value, "key").Trim().ToUpperInvariant();
        return ItemKeyRegex().IsMatch(key) ? key : throw new McpException($"\"{value}\" is not a work item key (like TREK-42).");
    }

    public static string Required(string? value, string name)
        => string.IsNullOrWhiteSpace(value) ? throw new McpException($"{name} is required.") : value;

    // The API's key formats (Project.KeyRegex, WorkItemKey).
    [GeneratedRegex(@"\A[A-Z][A-Z0-9]{1,9}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectKeyRegex();

    [GeneratedRegex(@"\A[A-Z][A-Z0-9]{1,9}-[1-9][0-9]{0,9}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ItemKeyRegex();

    private static string Id(JsonNode node)
        => node["id"]?.GetValue<string>() ?? throw new InvalidOperationException("The Trekky API answered without an id.");

    private static bool Matches(JsonNode? field, string value)
        => field is JsonValue text && text.TryGetValue(out string? s) && string.Equals(s, value, StringComparison.OrdinalIgnoreCase);

    private static string Describe(JsonNode user)
    {
        var email = user["email"] is JsonValue value && value.TryGetValue(out string? e) ? $" <{e}>" : string.Empty;
        return $"{user["displayName"]}{email}";
    }
}
