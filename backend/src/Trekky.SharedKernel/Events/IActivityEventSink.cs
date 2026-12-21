namespace Trekky.SharedKernel.Events;

/// <summary>
/// Receives events from the outbox dispatcher, inside a scope whose tenant is the event's organization. Delivery is
/// at least once, so implementations must be safe to run twice: ignore an <see cref="ActivityEnvelope.EventId"/> they
/// have already stored, or, like a reaction to another module's event, change state so that a second run finds nothing
/// left to do (ADR-0044).
/// The activity module implements it to keep the log; other modules implement it to react to another module's events,
/// read through that module's public contract (ADR-0044; first: Links on GitHub's DocMoved). Notifications and webhooks
/// will later.
/// </summary>
public interface IActivityEventSink
{
    Task WriteAsync(ActivityEnvelope envelope, CancellationToken cancellationToken);
}
