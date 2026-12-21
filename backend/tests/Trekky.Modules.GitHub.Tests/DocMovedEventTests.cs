using System.Text.Json.Nodes;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.GitHub.Tests;

/// <summary>TREK-131: the public contract the Links module reads a merged doc move by.</summary>
public sealed class DocMovedEventTests
{
    private static readonly DocMovedEvent Moved = new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), "guide/setup.md", "start/install.md",
        "https://github.com/acme/handbook/blob/dev/docs/start/install.md", 42, "https://github.com/acme/handbook/pull/42");

    [Fact]
    public void A_move_reads_back_from_its_event()
    {
        Assert.Equal(Moved, DocMovedEvent.TryRead(Envelope(DocMovedEvent.EventType, Moved.ProjectId, Moved.ToPayload())));
    }

    [Fact]
    public void Other_events_and_payloads_that_are_not_a_moves_read_as_nothing()
    {
        Assert.Null(DocMovedEvent.TryRead(Envelope("DocEditSubmitted", Moved.ProjectId, Moved.ToPayload())));
        Assert.Null(DocMovedEvent.TryRead(Envelope(DocMovedEvent.EventType, null, Moved.ToPayload())));

        var noTarget = Moved.ToPayload();
        noTarget.Remove("to");
        Assert.Null(DocMovedEvent.TryRead(Envelope(DocMovedEvent.EventType, Moved.ProjectId, noTarget)));

        var wrongKind = Moved.ToPayload();
        wrongKind["pullRequest"] = "forty-two";
        Assert.Null(DocMovedEvent.TryRead(Envelope(DocMovedEvent.EventType, Moved.ProjectId, wrongKind)));
    }

    private static ActivityEnvelope Envelope(string type, Guid? projectId, JsonObject payload)
        => ActivityEnvelope.Create(
            type, DateTimeOffset.UtcNow, Guid.CreateVersion7(), EventActor.System, new EventEntity("project", Guid.CreateVersion7(), "DOC"), projectId, payload);
}
