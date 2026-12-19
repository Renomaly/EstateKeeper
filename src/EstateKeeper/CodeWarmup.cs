using EstateKeeper.Core.Performance;

namespace EstateKeeper;

/// <summary>
/// Compiles the window, plot, Decorate and Shopping code on a low-priority background thread a little while after loading, so the first open
/// of a tab doesn't compile it on the game thread (QA on PR 49: Plots took about 150 ms and Overview about 120 ms on first
/// open). It waits past the loading burst (the 2-3 s freeze in PR 49 came from extra work landing then).
/// </summary>
internal sealed class CodeWarmup : IDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(15);

    private readonly CancellationTokenSource stop = new();
    private readonly Thread thread;

    public CodeWarmup()
    {
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "EstateKeeper code warm-up" };
        thread.Start();
    }

    public void Dispose()
    {
        stop.Cancel();
        thread.Join(TimeSpan.FromSeconds(2));
        stop.Dispose();
    }

    private void Run()
    {
        try
        {
            if (stop.Token.WaitHandle.WaitOne(Delay))
            {
                return;
            }

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var types = CodeWarmer.TypesIn(typeof(CodeWarmup).Assembly, "EstateKeeper.Windows")
                .Concat(CodeWarmer.TypesIn(typeof(Core.Planning.Opportunities).Assembly, "EstateKeeper.Core.Planning", "EstateKeeper.Core.Live", "EstateKeeper.Core.Prediction", "EstateKeeper.Core.Housing", "EstateKeeper.Core.Dashboard"))
                // Decorate and Shopping: plan lines, the planner and their Core code (DalamudQA on PR 51: rail 59 ms and
                // planner 56 ms on Shopping's first open).
                .Concat(CodeWarmer.TypesIn(typeof(Core.Decorating.Availability).Assembly, "EstateKeeper.Core.Decorating", "EstateKeeper.Core.Shopping", "EstateKeeper.Core.Money"))
                .Concat([typeof(ProjectPlans), typeof(ShoppingPlanner)]);
            var count = CodeWarmer.Prepare(types, stop.Token);
#if DEV_BUILD || QA_BUILD
            var verb = stop.IsCancellationRequested ? "stopped after" : "compiled";
            Plugin.Log.Information($"[perf] code warm-up {verb} {count} methods in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms");
#else
            _ = count;
            _ = started;
#endif
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "The code warm-up stopped early; tabs compile on first open instead.");
        }
    }
}
