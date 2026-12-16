using System.Text;
using System.Text.Json.Nodes;

namespace Trekky.Mcp.TrekkyApi;

/// <summary>
/// An API problem (RFC 9457) as one readable sentence for the model: what went wrong and what it can do instead,
/// such as the statuses the workflow allows next (TREK-50: 403 and 422 come back as readable tool errors).
/// </summary>
internal static class ApiProblemMessage
{
    public static string Describe(int status, JsonNode? problem)
    {
        var text = new StringBuilder($"Trekky answered {status}");
        var title = Text(problem?["title"]);
        text.Append(status switch
        {
            401 => ": the credentials are no longer accepted (expired, the bot's secret was rotated or revoked, or the bot was removed). Reconnect with current credentials.",
            403 => ": not allowed. The role of the Trekky account this server acts as cannot do this.",
            >= 500 => ": Trekky failed. Try again later.",
            _ => title is null ? "." : $": {title.TrimEnd('.')}.",
        });

        if (status is not (401 or >= 500))
        {
            Sentence(text, Text(problem?["detail"]));
            AppendErrors(text, problem?["errors"] as JsonObject);
            if (problem?["allowedTransitions"] is JsonArray transitions)
            {
                Sentence(text, transitions.Count == 0
                    ? "No status change is allowed from here."
                    : $"Allowed next statuses: {Join(transitions)}.");
            }

            if (problem?["allowedParentTypes"] is JsonArray { Count: > 0 } parentTypes)
            {
                Sentence(text, $"Allowed parent types: {Join(parentTypes)}.");
            }

            if (problem?["conflictingChildKeys"] is JsonArray { Count: > 0 } children)
            {
                Sentence(text, $"Children that do not fit: {Join(children)}.");
            }
        }

        return text.ToString();
    }

    private static void AppendErrors(StringBuilder text, JsonObject? errors)
    {
        foreach (var (field, messages) in errors ?? [])
        {
            Sentence(text, messages is JsonArray list ? $"{field}: {string.Join(" ", list.Select(Text))}" : field);
        }
    }

    private static void Sentence(StringBuilder text, string? sentence)
    {
        if (!string.IsNullOrWhiteSpace(sentence))
        {
            text.Append(' ').Append(sentence);
        }
    }

    private static string Join(JsonArray values) => string.Join(", ", values.Select(Text));

    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}
