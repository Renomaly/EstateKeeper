namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Step policy for a trip the run has sent (plan Phase 5): a trip counts as stalled once nothing has been casting,
/// loading or travelling for a while, for instance after the player cancelled a teleport by accident
/// (Renomaly's run, 2026-12-14). A stalled trip is sent again a few times, then given up.
/// </summary>
/// <param name="graceMs">How long nothing may happen before the trip counts as stalled.</param>
/// <param name="maxRetries">How often a stalled trip is sent again.</param>
public sealed class StallWatch(long graceMs = 10_000, int maxRetries = 3)
{
    private long idleSince = -1;

    /// <summary>Gets how often the trip has been sent again.</summary>
    public int Retries { get; private set; }

    /// <summary>Gets how often a stalled trip is sent again at most.</summary>
    public int MaxRetries => maxRetries;

    /// <summary>A new trip: forgets earlier retries.</summary>
    public void Reset()
    {
        Retries = 0;
        idleSince = -1;
    }

    /// <summary>The trip was just sent (or sent again): the wait starts over.</summary>
    public void Sent() => idleSince = -1;

    /// <summary>Looks at whether anything is happening. True once nothing has for the whole grace period.</summary>
    /// <param name="busy">Whether the game is casting, loading or travelling.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <returns>True when the trip stalled; the wait then starts over.</returns>
    public bool Stalled(bool busy, long now)
    {
        if (busy)
        {
            idleSince = -1;
            return false;
        }

        if (idleSince < 0)
        {
            idleSince = now;
            return false;
        }

        if (now - idleSince < graceMs)
        {
            return false;
        }

        idleSince = -1;
        return true;
    }

    /// <summary>Counts one more try. False when the trip has been retried enough and should be given up.</summary>
    /// <returns>True when the trip may be sent again.</returns>
    public bool Retry() => ++Retries <= maxRetries;
}
