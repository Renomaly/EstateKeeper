namespace EstateKeeper.Core.Performance;

/// <summary>
/// Spreads a refresh of many things over frames. Whoever keeps a list made of them asks <see cref="HeldBack"/> whether any
/// had to wait, and then looks again after <see cref="Retry"/> rather than after the usual time: by then the first ones are
/// old again and take the whole budget, so the last ones would never get their turn (DalamudQA, 2026-12-30: a count
/// "observed 17m ago" in the list was from 24 minutes ago on the plot's own page).
/// </summary>
/// <param name="perFrame">How many refreshes a frame has room for.</param>
public sealed class RefreshBudget(int perFrame)
{
    /// <summary>How soon to look again when something had to wait.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(250);

    private int frame = -1;
    private int left;

    /// <summary>Gets how many refreshes have had to wait so far. Compare it from before and after.</summary>
    public int HeldBack { get; private set; }

    /// <summary>Asks for a refresh. Returns false when it has to wait because the frame has no room left.</summary>
    /// <param name="now">The number of the frame.</param>
    /// <param name="canWait">Whether the old one will do for a moment. One that can't wait always goes ahead.</param>
    public bool Take(int now, bool canWait)
    {
        if (now != frame)
        {
            (frame, left) = (now, perFrame);
        }

        if (canWait && left <= 0)
        {
            HeldBack++;
            return false;
        }

        left--;
        return true;
    }
}
