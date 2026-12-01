namespace Trekky.Modules.Identity.Application.Contracts;

/// <summary>Body of <c>POST /api/v1/bots</c> (TREK-49): the bot's name and role (admin, member or viewer; member if omitted).</summary>
public sealed record CreateBotRequest(string? DisplayName, string? Role);
