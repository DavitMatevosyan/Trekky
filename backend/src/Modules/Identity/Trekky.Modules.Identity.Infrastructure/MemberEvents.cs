using System.Text.Json.Nodes;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Identity.Domain;
using Trekky.SharedKernel.Events;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>Member and bot activity events (TREK-48, TREK-49): entity <c>member</c>, id = the member's user id.</summary>
internal static class MemberEvents
{
    /// <summary>
    /// An event about <paramref name="user"/> caused by <paramref name="actorId"/>; adds the member's id, email, name and
    /// kind to <paramref name="payload"/>, as they are now.
    /// </summary>
    public static ActivityEnvelope Create(
        string eventType, DateTimeOffset occurredAt, Guid orgId, User user, Guid actorId, JsonObject payload)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(payload);

        payload["userId"] = user.Id;
        payload["email"] = user.Email;
        payload["displayName"] = user.DisplayName;
        payload["kind"] = user.IsBot ? MemberKinds.Bot : MemberKinds.Person;
        return ActivityEnvelope.Create(
            eventType,
            occurredAt,
            orgId,
            EventActor.User(actorId),
            new EventEntity(Membership.EntityType, user.Id, null),
            null,
            payload);
    }
}
