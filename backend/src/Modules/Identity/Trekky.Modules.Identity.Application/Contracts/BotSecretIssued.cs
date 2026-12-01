namespace Trekky.Modules.Identity.Application.Contracts;

/// <summary>
/// A bot's client credentials (TREK-49, ADR-0036). The secret is returned only here, once: Trekky keeps just a hash, so a
/// lost secret is replaced with a new one, never shown again.
/// </summary>
public sealed record BotSecretIssued(string ClientId, string ClientSecret);
