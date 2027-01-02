namespace EstateKeeper.Core.Live;

/// <summary>
/// Decides when the plugin connects to PaissaDB again by itself, and which worlds it then loads again. PaissaDB's
/// maintainer agreed to exactly this (2027-01-02): one reconnect after PaissaDB's daily close, after a random delay, and
/// one reload of each watched world after a reconnect, always waiting out a 429. Nothing here ever asks on a timer.
/// </summary>
public sealed class LiveReconnect
{
    /// <summary>Quick tries after a connection that was lost, like the PaissaDB website.</summary>
    public const int MaxTries = 5;

    /// <summary>
    /// PaissaDB closes every anonymous connection after 24 hours. A clean close of a connection this old is that one; an
    /// earlier one was on purpose, and isn't answered with a reconnect.
    /// </summary>
    public static readonly TimeSpan DailyCloseAfter = TimeSpan.FromHours(23);

    /// <summary>
    /// The shortest wait after the daily close. It's random, because a restart of PaissaDB connects everyone at once, so
    /// it closes them all at once a day later. The longest still ends before "Live data paused" would show.
    /// </summary>
    public static readonly TimeSpan DailyDelayMin = TimeSpan.FromSeconds(5);

    /// <summary>The longest wait after the daily close.</summary>
    public static readonly TimeSpan DailyDelayMax = TimeSpan.FromSeconds(45);

    /// <summary>
    /// A world isn't loaded again by itself sooner than this after its last load, so a connection that keeps dropping
    /// asks for it once, not at every drop.
    /// </summary>
    public static readonly TimeSpan ReloadSpacing = TimeSpan.FromMinutes(30);

    private readonly Dictionary<string, bool> owed = new(StringComparer.OrdinalIgnoreCase); // world, and whether the player asked
    private DateTimeOffset? connectedAt;
    private int tries;
    private bool dailyTry;

    /// <summary>The connection is up.</summary>
    public void Connected(DateTimeOffset now)
    {
        connectedAt = now;
        tries = 0;
        dailyTry = false;
    }

    /// <summary>The player asked to connect, or live data was turned off: whatever came before no longer counts.</summary>
    public void Reset()
    {
        connectedAt = null;
        tries = 0;
        dailyTry = false;
    }

    /// <summary>The connection ended, or couldn't be made. Gets when to try again, or null to stop until the player comes back.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="closedCleanly">Whether PaissaDB closed it on purpose, other than for a restart.</param>
    /// <param name="rateLimitEnds">When the wait PaissaDB asked for ends, or null when it asked for none.</param>
    /// <param name="random">A random number from 0 to 1.</param>
    public DateTimeOffset? Ended(DateTimeOffset now, bool closedCleanly, DateTimeOffset? rateLimitEnds, double random)
    {
        var lasted = now - connectedAt;
        connectedAt = null;
        if (closedCleanly)
        {
            dailyTry = lasted >= DailyCloseAfter;
            if (!dailyTry)
            {
                return null;
            }

            var at = now + DailyDelayMin + ((DailyDelayMax - DailyDelayMin) * Math.Clamp(random, 0, 1));
            return rateLimitEnds > at ? rateLimitEnds : at;
        }

        // After the daily close there is one try. Only a 429 puts it off, until the wait is over.
        if ((dailyTry && rateLimitEnds is null) || ++tries > MaxTries)
        {
            return null;
        }

        return rateLimitEnds ?? now + TimeSpan.FromSeconds(tries + Math.Clamp(random, 0, 1));
    }

    /// <summary>These worlds were loaded before the connection was gone, so changes were missed: each is loaded once more.</summary>
    /// <param name="worlds">The worlds loaded so far.</param>
    /// <param name="asked">Whether the player asked for it, which doesn't wait for <see cref="ReloadSpacing"/>.</param>
    public void OweReload(IEnumerable<string> worlds, bool asked)
    {
        ArgumentNullException.ThrowIfNull(worlds);
        foreach (var world in worlds)
        {
            owed[world] = asked || owed.GetValueOrDefault(world);
        }
    }

    /// <summary>Gets a value indicating whether a world last loaded at <paramref name="loadedAt"/> is to be loaded again now.</summary>
    public bool ReloadDue(string world, DateTimeOffset loadedAt, DateTimeOffset now) =>
        owed.TryGetValue(world, out var asked) && (asked || now - loadedAt >= ReloadSpacing);

    /// <summary>A load of this world started, so nothing is owed for it any more.</summary>
    public void Loading(string world) => owed.Remove(world);
}
