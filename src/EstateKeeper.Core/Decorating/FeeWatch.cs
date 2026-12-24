namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Counts what a run's teleports really cost, from the character's gil: a trip that is called off or takes the aethernet
/// costs nothing, and Lifestream takes its own teleports, so the fee asked for before a trip isn't always paid
/// (DalamudQA, 2026-12-24: a report said "312 spent" and left out a teleport of 70).
/// </summary>
public sealed class FeeWatch
{
    // More than any teleport costs. While the character logs in on another data centre their gil can read as nothing.
    private const long Most = 3_000;

    private long? before;

    /// <summary>Notes the gil a trip starts with.</summary>
    /// <param name="gil">The character's gil.</param>
    public void Leave(long gil) => before = gil;

    /// <summary>Looks for the fee of the trip under way. A trip pays one fee at most.</summary>
    /// <param name="gil">The character's gil now.</param>
    /// <returns>The fee that was just paid, or 0.</returns>
    public long Look(long gil)
    {
        if (before is not { } had || gil <= 0 || had - gil > Most)
        {
            return 0;
        }

        // Gil that came in on the way doesn't hide the fee that follows.
        before = gil < had ? null : gil;
        return Math.Max(0, had - gil);
    }

    /// <summary>Stops looking: gil that leaves from here on isn't a teleport's.</summary>
    public void Stop() => before = null;
}
