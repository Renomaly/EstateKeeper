#if DEV_BUILD || QA_BUILD
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Tracing;

namespace EstateKeeper;

/// <summary>
/// Dev and QA builds only: says in the log when the game stood still in the first seconds after loading, how much of that was
/// .NET cleaning memory up, and what EstateKeeper was doing in the background (DalamudQA on PR 130: 220 to 490 ms, once or
/// twice after every load, and nothing in the log to tell why).
/// </summary>
internal sealed class LoadWatch : IDisposable
{
    private static readonly ConcurrentDictionary<string, byte> Doing = new();
    private static readonly TimeSpan Watched = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Still = TimeSpan.FromMilliseconds(100);

    private readonly long loaded = Stopwatch.GetTimestamp();
    private long last;
    private TimeSpan cleaned = GC.GetTotalPauseDuration();
    private (int First, int Second, int Third) times = Times();
    private string before = string.Empty;
    private Reasons? reasons = new();

    // A build that was refused at loading gets no frames, and would listen for as long as the game runs (DalamudQA, 2026-12-30).
    private readonly Timer end;

    /// <summary>Initializes a new instance of the <see cref="LoadWatch"/> class.</summary>
    /// <param name="until">How long it watches, or null for as long as it always does.</param>
    public LoadWatch(TimeSpan? until = null)
    {
        end = new Timer(_ => Dispose(), null, until ?? Watched, Timeout.InfiniteTimeSpan);
        Plugin.Log.Information($"[perf] memory clean-up: {System.Runtime.GCSettings.LatencyMode}, {string.Join(", ", GC.GetConfigurationVariables().Where(v => v.Value is not string).OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key} {v.Value}"))}");
    }

    /// <summary>Gets a value indicating whether it still hears when .NET cleans memory up.</summary>
    internal bool Listens => reasons is not null;

    /// <summary>Notes one of the things EstateKeeper does in the background, and logs what it took when it's done.</summary>
    /// <param name="name">What the log calls it. It has to stay on one thread.</param>
    /// <returns>What ends it.</returns>
    public static IDisposable Part(string name) => new Work(name);

    /// <summary>Looks at the time since the last frame. Called once a frame, before anything else.</summary>
    public void Frame()
    {
        if (Stopwatch.GetElapsedTime(loaded) > Watched)
        {
            Dispose();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var (pauses, counts, doing) = (GC.GetTotalPauseDuration(), Times(), string.Join(", ", Doing.Keys.Order(StringComparer.Ordinal)));
        if (last != 0 && Stopwatch.GetElapsedTime(last, now) is var gap && gap >= Still)
        {
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            var kind = counts == times ? "none ran" : $"{counts.First - times.First}, {counts.Second - times.Second} and {counts.Third - times.Third} of generation 0, 1 and 2, the last of generation {info.Generation}{(info.Concurrent ? ", in the background" : string.Empty)}{(info.Compacted ? ", compacting" : string.Empty)}";
            Plugin.Log.Information($"[perf] the game stood still for {gap.TotalMilliseconds:F0} ms, {Stopwatch.GetElapsedTime(loaded, now).TotalSeconds:F1} s after loading. Memory clean-up took {(pauses - cleaned).TotalMilliseconds:F0} ms of it ({kind}). In use: {info.HeapSizeBytes >> 20} MB, memory load {100 * info.MemoryLoadBytes / Math.Max(1, info.TotalAvailableMemoryBytes)}%. At work before: {Or(before)}; after: {Or(doing)}.");
        }

        (last, cleaned, times, before) = (Stopwatch.GetTimestamp(), pauses, counts, doing);
    }

    /// <summary>Stops listening. A plugin that still listens can't be unloaded.</summary>
    public void Dispose()
    {
        end.Dispose();
        Interlocked.Exchange(ref reasons, null)?.Dispose();
    }

    private static string Or(string doing) => doing.Length > 0 ? doing : "nothing";

    // How often each generation was cleaned on its own: the counts of the lower ones include the higher ones.
    private static (int First, int Second, int Third) Times() =>
        (GC.CollectionCount(0) - GC.CollectionCount(1), GC.CollectionCount(1) - GC.CollectionCount(2), GC.CollectionCount(2));

    // Hears from .NET why each clean-up began. It says so a moment later, so these lines come after the one about the frame.
    private sealed class Reasons : EventListener
    {
        private const EventKeywords CleanUps = (EventKeywords)1;
        private readonly DateTime loaded = DateTime.UtcNow;

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "Microsoft-Windows-DotNETRuntime")
            {
                EnableEvents(eventSource, EventLevel.Informational, CleanUps);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventName?.StartsWith("GCStart", StringComparison.Ordinal) == true && eventData.Payload is { Count: > 3 } said)
            {
                Plugin.Log.Information($"[perf] memory clean-up {said[0]}, {(eventData.TimeStamp.ToUniversalTime() - loaded).TotalSeconds:F2} s after loading: generation {said[1]}, {(said[3] is 1u ? "in the background" : "with everything stopped")}, because of {Reason(said[2])}");
            }
        }

        // The names in .NET's own list of reasons.
        private static string Reason(object? number) => number switch
        {
            0u => "small objects",
            1u => "a request",
            2u => "low memory",
            4u => "large objects",
            5u => "no room for small objects",
            6u => "no room for large objects",
            7u => "a request that can wait",
            _ => $"reason {number}",
        };
    }

    private sealed class Work : IDisposable
    {
        private readonly string name;
        private readonly long started = Stopwatch.GetTimestamp();
        private readonly long allocated = GC.GetAllocatedBytesForCurrentThread();

        public Work(string name)
        {
            this.name = name;
            Doing[name] = 0;
        }

        public void Dispose()
        {
            Doing.TryRemove(name, out _);
            Plugin.Log.Information($"[perf] {name}: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms, {(GC.GetAllocatedBytesForCurrentThread() - allocated) >> 20} MB of memory asked for");
        }
    }
}
#endif
