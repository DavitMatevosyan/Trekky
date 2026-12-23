using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using ModelContextProtocol;

namespace Trekky.Mcp.Auth;

/// <summary>
/// At most <see cref="WritesPerToken"/> write attempts per bearer token (TREK-64, ADR-0045). The desktop app gets a new
/// token for every assistant turn, so this bounds one turn's bulk changes even if a model loops; the next message starts
/// afresh. Bots (client credentials) are not limited here: they are not a chat turn, and their role bounds them. Counted
/// per token alone (whatever origin it came through), in this instance's memory: one instance on the home host; with
/// several (Azure) the limit applies per instance.
/// </summary>
/// <remarks>
/// The counts have their own cache, without the size limit of the shared one that <see cref="CallerTokens"/> uses: a
/// full shared cache would not store a new count, so every write would start again from zero. An entry is a few dozen
/// bytes and lives <see cref="CountLifetime"/>, so even a caller minting tokens as fast as the token endpoint answers
/// keeps this small.
/// </remarks>
internal sealed class WriteBudget : IDisposable
{
    public const int WritesPerToken = 10;

    /// <summary>
    /// Longer than an assistant token lives (10 minutes), so its count is never forgotten while it works. Judged by the
    /// cache's own clock, so no <see cref="TimeProvider"/> here: a fake one would not reach it.
    /// </summary>
    internal static readonly TimeSpan CountLifetime = TimeSpan.FromMinutes(20);

    private readonly MemoryCache counts = new(new MemoryCacheOptions());
    private readonly Lock gate = new();

    /// <summary>Counts one write attempt for the caller.</summary>
    /// <exception cref="McpException">The caller's token already used its writes, or its count could not be kept.</exception>
    public void Spend(TrekkyCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.Renewable)
        {
            return;
        }

        // A hash of the token, never the token itself, as the key.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(caller.AccessToken)));
        lock (gate)
        {
            // Created on the first write with a fixed expiry, so later writes never stretch the window.
            var used = counts.GetOrCreate(key, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CountLifetime;
                return new StrongBox<int>(0);
            })!;

            // A count that was not stored would start from zero again on the next write: refuse rather than not count.
            if (!counts.TryGetValue(key, out StrongBox<int>? stored) || !ReferenceEquals(stored, used))
            {
                throw new McpException("Trekky could not count this turn's changes. Ask the user to try again in a minute.");
            }

            if (used.Value >= WritesPerToken)
            {
                throw new McpException(
                    $"This turn already tried {WritesPerToken} changes, the most one message may make. Tell the user what was done and ask them to send another message to continue.");
            }

            used.Value++;
        }
    }

    public void Dispose() => counts.Dispose();
}
