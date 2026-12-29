// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Diagnostics;

namespace EstateKeeper.Dev;

/// <summary>
/// Waits out frames in which the game's collision can't be read. One such frame ended a walk by hand after 11 strides
/// (DalamudQA, 2026-12-29).
/// </summary>
internal sealed class Unreadable
{
    private const double MostSeconds = 5;

    private long since;

    /// <summary>Gets how many frames couldn't be read since it was started.</summary>
    public int Frames { get; private set; }

    /// <summary>Begins to count.</summary>
    public void Start() => (since, Frames) = (0, 0);

    /// <summary>Notes that it can be read.</summary>
    public void Read() => since = 0;

    /// <summary>Notes a frame that can't be read.</summary>
    /// <returns>True while it's worth waiting.</returns>
    public bool Wait()
    {
        Frames++;
        since = since == 0 ? Stopwatch.GetTimestamp() : since;
        return Stopwatch.GetElapsedTime(since).TotalSeconds < MostSeconds;
    }
}
#endif
