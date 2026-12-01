namespace Trekky.Modules.Identity.Application.Contracts;

/// <summary>
/// A bot member's client (TREK-49, ADR-0036): the client id it requests tokens with at <c>/connect/token</c>
/// (client credentials), and whether it has a secret now (<c>false</c> after a revoke, until a new one is issued).
/// </summary>
public sealed record MemberBot(string ClientId, bool HasSecret);
