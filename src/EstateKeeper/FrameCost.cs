#if DEV_BUILD || QA_BUILD
namespace EstateKeeper;

/// <summary>
/// Dev and QA builds only: logs once a minute what something done every frame takes on average. The game's own warnings only
/// name slow frames, so they can't show a small cost that's there all the time (DalamudQA on PR 155).
/// </summary>
/// <param name="name">What the log calls it.</param>
internal sealed class FrameCost(string name)
{
    private const long EveryMs = 60_000;

    private long since = Environment.TickCount64;
    private TimeSpan total;
    private TimeSpan longest;
    private int frames;
    private int open;

    /// <summary>Counts one frame's work.</summary>
    /// <param name="took">How long it took.</param>
    /// <param name="windowOpen">Whether the main window was open in that frame.</param>
    public void Add(TimeSpan took, bool windowOpen)
    {
        total += took;
        longest = took > longest ? took : longest;
        frames++;
        open += windowOpen ? 1 : 0;
        if (Environment.TickCount64 - since < EveryMs)
        {
            return;
        }

        Plugin.Log.Information($"[perf] {name}: {total.TotalMicroseconds / frames:F1} microseconds a frame on average, longest {longest.TotalMilliseconds:F2} ms, in {frames} frames, {open} of them with the main window open");
        (since, total, longest, frames, open) = (Environment.TickCount64, TimeSpan.Zero, TimeSpan.Zero, 0, 0);
    }
}
#endif
