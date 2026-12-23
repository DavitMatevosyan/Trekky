namespace Trekky.Persistence.Tenancy;

/// <summary>
/// The request's user and what they act through (TREK-64, ADR-0045), from the access token's <c>sub</c> and <c>via</c>
/// claims. Set once per scope, like <see cref="TenantContext"/>; <see cref="OutboxViaInterceptor"/> copies it onto the
/// events the request writes. Empty outside requests (the outbox dispatcher, hosted services) and for tokens without
/// <c>via</c>.
/// </summary>
public sealed class RequestActor
{
    public Guid? UserId { get; private set; }

    public string? Via { get; private set; }

    public void Set(Guid userId, string via)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(via);
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("The user id must not be empty.", nameof(userId));
        }

        if (UserId is not null && (UserId != userId || Via != via))
        {
            throw new InvalidOperationException("The actor for this scope is already set.");
        }

        UserId = userId;
        Via = via;
    }
}
