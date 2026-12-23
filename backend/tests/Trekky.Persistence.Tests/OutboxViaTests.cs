using System.Text.Json.Nodes;
using Trekky.Persistence.Outbox;
using Trekky.Persistence.Tenancy;
using Trekky.SharedKernel.Events;

namespace Trekky.Persistence.Tests;

/// <summary>TREK-64 (ADR-0045): what the request's user acted through goes on their own events only.</summary>
public sealed class OutboxViaTests
{
    private static readonly Guid Org = Guid.CreateVersion7();
    private static readonly Guid Davit = Guid.CreateVersion7();

    [Fact]
    public void The_users_own_event_gets_via()
    {
        var message = OutboxMessage.From(Envelope(EventActor.User(Davit)));

        message.StampVia(Davit, "assistant");

        Assert.Equal(new EventActor("user", Davit, "assistant"), OutboxMessage.Deserialize(message.Envelope).Actor);
    }

    [Fact]
    public void Another_users_event_and_a_system_event_stay_as_they_were()
    {
        var other = OutboxMessage.From(Envelope(EventActor.User(Guid.CreateVersion7())));
        var system = OutboxMessage.From(Envelope(EventActor.System));
        var (otherBefore, systemBefore) = (other.Envelope, system.Envelope);

        other.StampVia(Davit, "assistant");
        system.StampVia(Davit, "assistant");

        Assert.Equal(otherBefore, other.Envelope);
        Assert.Equal(systemBefore, system.Envelope);
    }

    [Fact]
    public void An_envelope_written_before_via_existed_reads_with_none()
    {
        var old = OutboxMessage.Deserialize(
            $$$"""{"eventId":"{{{Guid.CreateVersion7()}}}","eventType":"WorkItemCreated","schemaVersion":1,"occurredAt":"2026-12-01T00:00:00Z","orgId":"{{{Org}}}","actor":{"type":"user","id":"{{{Davit}}}"},"entity":{"type":"work_item","id":"{{{Guid.CreateVersion7()}}}","key":"T-1"},"projectId":null,"payload":{}}""");

        Assert.Null(old.Actor.Via);
    }

    [Fact]
    public void The_request_actor_is_set_once()
    {
        var actor = new RequestActor();
        actor.Set(Davit, "assistant");
        actor.Set(Davit, "assistant");

        Assert.Throws<InvalidOperationException>(() => actor.Set(Guid.CreateVersion7(), "assistant"));
        Assert.Throws<ArgumentException>(() => actor.Set(Guid.Empty, "assistant"));
        Assert.Equal(Davit, actor.UserId);
    }

    private static ActivityEnvelope Envelope(EventActor actor)
        => ActivityEnvelope.Create(
            "WorkItemCreated", DateTimeOffset.UtcNow, Org, actor, new EventEntity("work_item", Guid.CreateVersion7(), "T-1"), null, new JsonObject());
}
