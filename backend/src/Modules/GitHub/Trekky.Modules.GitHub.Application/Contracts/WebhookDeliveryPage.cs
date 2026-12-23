namespace Trekky.Modules.GitHub.Application.Contracts;

/// <summary>Body of <c>GET /api/v1/github/webhook-deliveries</c>: newest first; <c>NextCursor</c> reads the older ones.</summary>
public sealed record WebhookDeliveryPage(IReadOnlyList<WebhookDeliveryView> Items, string? NextCursor);
