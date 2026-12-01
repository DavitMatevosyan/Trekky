namespace Trekky.Modules.Identity.Application.Contracts;

/// <summary>The answer to <c>POST /api/v1/bots</c> (TREK-49): the new bot member and its credentials, shown once.</summary>
public sealed record CreatedBot(Member Member, BotSecretIssued Credentials);
