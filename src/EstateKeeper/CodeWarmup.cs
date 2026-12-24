using EstateKeeper.Core.Performance;

namespace EstateKeeper;

/// <summary>
/// Compiles the plugin's code on a low-priority background thread a little while after loading, so the first open of a
/// window or page doesn't compile it on the game thread (QA on PR 49: Plots took about 150 ms and Overview about 120 ms
/// on first open). It waits past the loading burst (the 2-3 s freeze in PR 49 came from extra work landing then).
/// </summary>
internal sealed class CodeWarmup : IDisposable
{
    // Short enough that a window opened soon after loading finds its code compiled (DalamudQA saw ~200 ms first opens
    // within 15 s, PR 55), long enough to let the plugin's own start-up work go first. The thread runs at the lowest
    // priority and only compiles, so it doesn't hold the game thread up (QA on PR 52: no stall while it ran).
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(3);

    // A window opened before that waits for its code instead, which then goes first and faster: drawing it at once held
    // the game up for 591 ms (DalamudQA on PR 119). It never waits longer than this.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource stop = new();
    private readonly ManualResetEventSlim wanted = new();
    private readonly Thread thread;
    private volatile bool windowsReady;
    private long? askedAt;

    public CodeWarmup()
    {
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "EstateKeeper code warm-up" };
        thread.Start();
    }

    /// <summary>Asks whether a window that is open can be drawn now. Until it can, its code is compiled without waiting.</summary>
    public bool WindowsReady()
    {
        if (windowsReady)
        {
            return true;
        }

        if (askedAt is not { } at)
        {
            askedAt = Environment.TickCount64;
            wanted.Set();
            try
            {
                thread.Priority = ThreadPriority.Normal;
            }
            catch (ThreadStateException)
            {
                // It has just finished.
            }

            return false;
        }

        return Environment.TickCount64 - at >= LongestWait.TotalMilliseconds;
    }

    public void Dispose()
    {
        stop.Cancel();
        thread.Join(TimeSpan.FromSeconds(2));
        stop.Dispose();
        wanted.Dispose();
    }

    private void Run()
    {
        try
        {
            if (WaitHandle.WaitAny([stop.Token.WaitHandle, wanted.WaitHandle], Delay) == 0)
            {
                return;
            }

            // The main window, its widgets and colours first: the first open draws them whichever page it opens on.
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var core = typeof(Core.Planning.Opportunities).Assembly;
            var count = CodeWarmer.Prepare(
                CodeWarmer.TypesIn(typeof(CodeWarmup).Assembly, "EstateKeeper.Windows")
                    .OrderBy(t => (t.FullName ?? string.Empty).StartsWith("EstateKeeper.Windows.MainWindow", StringComparison.Ordinal) || t.Name is "Widgets" or "Theme" ? 0 : 1)
                    .Concat(CodeWarmer.TypesIn(core, "EstateKeeper.Core.Dashboard", "EstateKeeper.Core.Hunt", "EstateKeeper.Core.Look")),
                stop.Token);
            var windows = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            windowsReady = true;
            Thread.CurrentThread.Priority = ThreadPriority.Lowest;

            // Then the rest of what the pages work with. The tools for the predictions' own tests aren't used in the game.
            count += CodeWarmer.Prepare(
                CodeWarmer.TypesIn(core, "EstateKeeper.Core")
                    .Where(t => t.Namespace is not ("EstateKeeper.Core.Dashboard" or "EstateKeeper.Core.Hunt" or "EstateKeeper.Core.Look" or "EstateKeeper.Core.Evaluation" or "EstateKeeper.Core.Collector"))
                    .Concat([typeof(ProjectPlans), typeof(ShoppingPlanner), typeof(EstateStore)]),
                stop.Token);
#if DEV_BUILD || QA_BUILD
            var verb = stop.IsCancellationRequested ? "stopped after" : "compiled";
            Plugin.Log.Information($"[perf] code warm-up {verb} {count} methods in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms, the windows' in {windows.TotalMilliseconds:F0} ms");
#else
            _ = count;
            _ = windows;
#endif
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "The code warm-up stopped early; pages compile on first open instead.");
        }
        finally
        {
            windowsReady = true;
        }
    }
}
