using System.Text.Json.Nodes;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>
/// The activity event the GitHub module writes when it sees a doc move's pull request merged (TREK-131, ADR-0043,
/// ADR-0044): the public contract other modules read it by, so the Links module can move a doc's links without knowing
/// GitHub internals. Entity: the project; actor: <c>system</c>. Moves of one doc in a chain are written in order.
/// </summary>
/// <param name="ProjectId">The project whose docs folder holds the doc.</param>
/// <param name="SubmissionId">The move's submission in the GitHub module.</param>
/// <param name="From">The doc's old path inside the docs folder.</param>
/// <param name="To">Its new path.</param>
/// <param name="Url">The file on GitHub at its new path.</param>
/// <param name="PullRequest">The move's pull request number.</param>
/// <param name="PullRequestUrl">The move's pull request on GitHub.</param>
public sealed record DocMovedEvent(
    Guid ProjectId, Guid SubmissionId, string From, string To, string Url, int PullRequest, string PullRequestUrl)
{
    public const string EventType = "DocMoved";

    public JsonObject ToPayload()
        => new()
        {
            ["submissionId"] = SubmissionId.ToString(),
            ["from"] = From,
            ["to"] = To,
            ["url"] = Url,
            ["pullRequest"] = PullRequest,
            ["pullRequestUrl"] = PullRequestUrl,
        };

    /// <summary>The move an event describes, or <c>null</c> when it is another event or its payload is not a move's.</summary>
    public static DocMovedEvent? TryRead(ActivityEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.EventType != EventType || envelope.ProjectId is not { } projectId)
        {
            return null;
        }

        var payload = envelope.Payload;
        try
        {
            return Guid.TryParse(payload["submissionId"]?.GetValue<string>(), out var submissionId)
                && payload["from"]?.GetValue<string>() is { Length: > 0 } from
                && payload["to"]?.GetValue<string>() is { Length: > 0 } to
                && payload["pullRequest"]?.GetValue<int>() is { } pullRequest
                    ? new DocMovedEvent(
                        projectId,
                        submissionId,
                        from,
                        to,
                        payload["url"]?.GetValue<string>() ?? string.Empty,
                        pullRequest,
                        payload["pullRequestUrl"]?.GetValue<string>() ?? string.Empty)
                    : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            // A value of another JSON kind than a move's.
            return null;
        }
    }
}
