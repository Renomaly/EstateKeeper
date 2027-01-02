using System.Reflection;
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

    // A window opened before all of it is compiled waits for the rest, which then goes faster: drawing it at once held the
    // game up for 591 ms (DalamudQA on PR 119), and with only the windows' own code compiled for 107 ms (on PR 123). It never
    // waits longer than this.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(2);

    // Then other threads help too, on cores that have nothing else to do: alone, one took 4.9 s with the game running
    // (DalamudQA on PR 125).
    private static readonly int Helpers = Math.Clamp(Environment.ProcessorCount - 2, 0, 3);

    // What compiled code is followed into. The table of the game's own windows is so large that naming it for the first time
    // takes 20 ms.
    private static readonly string[] Followed = ["EstateKeeper.", "Renomaly.Caretaker.", "Dalamud.Bindings.ImGui.", "Dalamud.Interface.Utility.", "FFXIVClientStructs.FFXIV.Client.UI.Agent."];

    private readonly CancellationTokenSource stop = new();
    private readonly ManualResetEventSlim wanted = new();
    private readonly CodeWarmer warmer;
    private readonly Thread thread;
    private readonly List<Thread> helpers = [];
    private volatile bool ready;
    private volatile bool firstReady;
    private long? askedAt;

    public CodeWarmup()
    {
        warmer = new CodeWarmer(Followed, stop.Token);
        thread = Start(Run, ThreadPriority.Lowest);
    }

    /// <summary>Gets a value indicating whether the code is compiled, or won't be.</summary>
    public bool Done => ready;

    /// <summary>Gets a value indicating whether the code that is needed first is compiled, or won't be: homes, furnishings and live plots.</summary>
    public bool FirstReady => firstReady || ready;

    /// <summary>Asks whether a window that is open can be drawn now. Until it can, the code is compiled without waiting.</summary>
    public bool WindowsReady()
    {
        if (ready)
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

            for (var i = 0; i < Helpers; i++)
            {
                helpers.Add(Start(Help, ThreadPriority.BelowNormal));
            }

            return false;
        }

        return Environment.TickCount64 - at >= LongestWait.TotalMilliseconds;
    }

    public void Dispose()
    {
        stop.Cancel();
        foreach (var one in helpers.Append(thread))
        {
            one.Join(TimeSpan.FromSeconds(2));
        }

        stop.Dispose();
        wanted.Dispose();
    }

    private static Thread Start(ThreadStart run, ThreadPriority priority)
    {
        var thread = new Thread(run) { IsBackground = true, Priority = priority, Name = "EstateKeeper code warm-up" };
        thread.Start();
        return thread;
    }

    private void Help()
    {
        try
        {
            warmer.Help();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Part of the code warm-up stopped early; the rest goes on.");
        }
    }

    private void Run()
    {
        try
        {
            if (WaitHandle.WaitAny([stop.Token.WaitHandle, wanted.WaitHandle], Delay) == 0)
            {
                return;
            }

#if DEV_BUILD || QA_BUILD
            using var watched = LoadWatch.Part("code warm-up");
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            // First what looks at a home: a short visit right after loading would be over before the rest is compiled, and its
            // furnishings weren't counted (DalamudQA on PR 155).
            var first = new CodeWarmer(Followed, stop.Token);
            first.Prepare(First());
            firstReady = true;
#if DEV_BUILD || QA_BUILD
            Plugin.Log.Information($"[perf] code for homes, furnishings and live plots: {first.Count} methods in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms");
#endif
            warmer.Prepare(Wanted());
#if DEV_BUILD || QA_BUILD
            var verb = stop.IsCancellationRequested ? "stopped after" : "compiled";
            var on = wanted.IsSet && Helpers > 0 ? $"{Helpers + 1} threads" : "one thread";
            Plugin.Log.Information($"[perf] code warm-up {verb} {warmer.Count} methods in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms on {on}");
#endif

            // The windows needn't wait for this. The first question held the game up for 334 to 388 ms (DalamudQA on PR 205):
            // what Caretaker needs to understand one is only made when it's first used, which compiling doesn't do.
            ready = true;
            if (!stop.IsCancellationRequested)
            {
                Core.Asking.QuestionReader.Practise();
#if DEV_BUILD || QA_BUILD
                Plugin.Log.Information($"[perf] questions practised, {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms after the warm-up began");
#endif
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "The code warm-up stopped early; pages compile on first open instead.");
        }
        finally
        {
            ready = true;
        }
    }

    // The two that look at a home with what they read the game through, and what takes in the first download of a world, with the types .NET makes for the queries in them.
    private static IEnumerable<Type> First() =>
        new[] { typeof(EstateTracker), typeof(FurnishingWatcher), typeof(LivePlotService), typeof(Reading.PlaceReader), typeof(Reading.BelongingsReader), typeof(Reading.DayReader), typeof(Reading.GameTimerReader) }.SelectMany(t => t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Prepend(t));

    /// <summary>
    /// Gets what is compiled. The main window, its widgets and colours first: the first open draws them whichever page it
    /// opens on. Then Caretaker, whose shared code has a namespace of its own, and the rest of what the pages work with. The
    /// tools for the predictions' own tests aren't used in the game.
    /// </summary>
    internal static IEnumerable<Type> Wanted()
    {
        var core = typeof(Core.Planning.Opportunities).Assembly;
        return CodeWarmer.TypesIn(typeof(CodeWarmup).Assembly, "EstateKeeper.Windows")
            .OrderBy(t => (t.FullName ?? string.Empty).StartsWith("EstateKeeper.Windows.MainWindow", StringComparison.Ordinal) || t.Name is "Widgets" or "Theme" or "SetupWindow" ? 0 : 1)
            .Concat(CodeWarmer.TypesIn(typeof(CodeWarmup).Assembly, "Renomaly.Caretaker"))
            .Concat(CodeWarmer.TypesIn(core, "Renomaly.Caretaker"))
            .Concat(CodeWarmer.TypesIn(core, "EstateKeeper.Core.Dashboard", "EstateKeeper.Core.Hunt", "EstateKeeper.Core.Look"))
            .Concat(CodeWarmer.TypesIn(core, "EstateKeeper.Core").Where(t => t.Namespace is not ("EstateKeeper.Core.Evaluation" or "EstateKeeper.Core.Collector")))
            .Concat([typeof(ProjectPlans), typeof(ShoppingPlanner), typeof(EstateStore), typeof(DeadlineNotifier)])
#if !QA_BUILD
            .Concat(Features.AutomaticGardening ? [typeof(GameBeds), typeof(PlantingWindow)] : Type.EmptyTypes)
#endif
            .Concat(Features.Gardening ? [typeof(GardenWatcher), typeof(Reading.GardenReader), typeof(GardenWork)] : Type.EmptyTypes);
    }
}
