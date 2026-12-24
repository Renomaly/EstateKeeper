namespace EstateKeeper.Core.Performance;

/// <summary>One part of the work that's done every frame.</summary>
/// <param name="Name">What the log calls it.</param>
/// <param name="From">The first frame it runs in, counted from when the plugin has started.</param>
/// <param name="Tick">Its work.</param>
public sealed record FramePart(string Name, int From, Action<DateTimeOffset> Tick);

/// <summary>
/// Does the work of every frame, part by part. A part that takes long has the frame to itself, and the next frame goes on with
/// the one after it: two of them together held the game up for 55 to 75 ms on every load (DalamudQA on PR 125). One that fails
/// doesn't stop the others.
/// </summary>
/// <param name="parts">The parts, in their order.</param>
/// <param name="failed">Told about a part that failed.</param>
/// <param name="tookLong">Told about a part that took long.</param>
/// <param name="time">The clock, for tests.</param>
public sealed class FrameParts(IReadOnlyList<FramePart> parts, Action<string, Exception> failed, Action<string, TimeSpan> tookLong, TimeProvider? time = null)
{
    /// <summary>From how long on a part has the frame to itself.</summary>
    public static readonly TimeSpan Long = TimeSpan.FromMilliseconds(8);

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private int first;

    /// <summary>Does one frame's work.</summary>
    /// <param name="frame">Which frame it is since the plugin has started. Parts that start later are left out.</param>
    /// <param name="now">The time the parts work with.</param>
    public void Run(int frame, DateTimeOffset now)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var at = (first + i) % parts.Count;
            var part = parts[at];
            if (frame < part.From)
            {
                continue;
            }

            var started = time.GetTimestamp();
            try
            {
                part.Tick(now);
            }
            catch (Exception ex)
            {
                failed(part.Name, ex);
            }

            var took = time.GetElapsedTime(started);
            if (took >= Long)
            {
                tookLong(part.Name, took);
                first = (at + 1) % parts.Count;
                return;
            }
        }

        first = 0;
    }
}
