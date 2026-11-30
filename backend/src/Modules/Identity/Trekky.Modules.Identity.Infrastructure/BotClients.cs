using OpenIddict.Abstractions;
using Trekky.Modules.Identity.Domain;

namespace Trekky.Modules.Identity.Infrastructure;

/// <summary>
/// Creates, re-keys and deletes bots' OpenIddict clients (TREK-49). OpenIddict shares the identity DbContext, so these
/// writes join the caller's open transaction.
/// </summary>
internal sealed class BotClients(IOpenIddictApplicationManager applications, SessionRevoker sessions)
{
    /// <summary>
    /// Gives the bot a new secret: creates its client, or replaces the secret of the one it has and revokes the bot's tokens.
    /// Returns the secret, to show once, and whether it replaced one.
    /// </summary>
    public async Task<(string Secret, bool Replaced)> IssueSecretAsync(User bot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bot);
        var secret = BotSecret.New();
        var existing = await applications.FindByClientIdAsync(BotClient.ClientIdFor(bot.Id), cancellationToken);
        if (existing is null)
        {
            await applications.CreateAsync(BotClient.CreateDescriptor(bot, secret), cancellationToken);
            return (secret, false);
        }

        await sessions.RevokeTokensAsync(bot, cancellationToken);
        await applications.UpdateAsync(existing, secret, cancellationToken);
        return (secret, true);
    }

    /// <summary>
    /// Deletes the bot's client with its authorizations and tokens, so its secret and every token it holds stop working.
    /// Returns whether it had one.
    /// </summary>
    public async Task<bool> DeleteAsync(User bot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bot);
        var existing = await applications.FindByClientIdAsync(BotClient.ClientIdFor(bot.Id), cancellationToken);
        if (existing is null)
        {
            return false;
        }

        await applications.DeleteAsync(existing, cancellationToken);
        return true;
    }

    public async Task<bool> HasSecretAsync(User bot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return await applications.FindByClientIdAsync(BotClient.ClientIdFor(bot.Id), cancellationToken) is not null;
    }
}
