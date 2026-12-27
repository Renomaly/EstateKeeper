using System.Globalization;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// What is expected of each plot's lottery, kept for a few seconds. Every page draws a plot from the same
/// <see cref="PlotOutlook"/>, so the numbers always agree.
/// </summary>
internal sealed partial class MainWindow
{
    private readonly Dictionary<string, (DateTimeOffset At, EntryProjection Model, string Signature, PlotOutlook? Outlook)> outlookCache = new(StringComparer.OrdinalIgnoreCase);

    private const int OutlookBudgetPerFrame = 12;
    private int outlookFrame = -1;
    private int outlookBudget;

    private static string PlotKey(LivePlot plot) => $"{plot.World}|{plot.District}|{plot.Ward}|{plot.Plot}";

    /// <summary>Gets the outlook for a live plot, reusing it for a few seconds while nothing it depends on changes.</summary>
    private PlotOutlook? OutlookOf(LivePlot live, DateTimeOffset now)
    {
        if (plugin.Store.Projection(now) is not { } model)
        {
            return null; // Still building the first projection; the loading note explains.
        }

        var key = PlotKey(live);
        var assumption = plugin.Store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now);
        var mine = plugin.Store.Entries.InCycle(now).Count(e => live.IsAt(e.World, e.District, e.Ward, e.Plot));
        var signature = string.Create(CultureInfo.InvariantCulture, $"{live.Entries}|{live.LastUpdated.UtcTicks}|{live.Phase}|{live.PhaseUntil?.UtcTicks}|{plugin.Store.Status(live, now).Status}|{mine}|{plugin.Store.PickedFor(live.World, live.District, live.Ward, live.Plot, now)}|{assumption?.Submitted}|{assumption?.Planned}|{assumption?.Counted}");
        var found = outlookCache.TryGetValue(key, out var cached);
        if (found && ReferenceEquals(cached.Model, model) && cached.Signature == signature && now - cached.At < TimeSpan.FromSeconds(60))
        {
            return cached.Outlook;
        }

        // Spread recalculation over frames: a long list never rebuilds every plot in one frame. A plot whose count or
        // model changed is refreshed first time round; ones that only aged a minute can wait a frame or two.
        var frame = ImGui.GetFrameCount();
        if (frame != outlookFrame)
        {
            outlookFrame = frame;
            outlookBudget = OutlookBudgetPerFrame;
        }

        if (found && cached.Signature == signature && outlookBudget <= 0)
        {
            return cached.Outlook;
        }

        outlookBudget--;
        if (outlookCache.Count > 3000)
        {
            outlookCache.Clear();
        }

        var outlook = plugin.Store.Outlook(live, now);
        outlookCache[key] = (now, model, signature, outlook);
        return outlook;
    }

    /// <summary>How long after the first predictions are ready the warm-up waits, so it stays clear of the loading burst.</summary>
    private static readonly TimeSpan WarmDelay = TimeSpan.FromSeconds(20);

    /// <summary>How long the warm-up rests once every plot has an outlook, instead of looking through them all every frame.</summary>
    private static readonly TimeSpan WarmRest = TimeSpan.FromSeconds(2);

    /// <summary>A single warm-up outlook slower than this stops the warm-up for the session.</summary>
    private static readonly TimeSpan WarmTooSlow = TimeSpan.FromMilliseconds(20);

    private DateTimeOffset? warmFrom;
    private bool warmStopped;

    /// <summary>
    /// Runs every frame, even while the window is closed: builds the outlook of one watched-world lottery plot per frame
    /// that doesn't have one yet, and once they all have one looks for new plots only every <see cref="WarmRest"/>.
    /// An outlook takes about a millisecond, and the first draw of Plots used to build every
    /// plot's at once (QA on PR 49: a 180 ms hitch when the window opened on Plots). Once a plot has a cached outlook,
    /// later refreshes are already spread over frames by <see cref="OutlookBudgetPerFrame"/>.
    /// </summary>
    /// <remarks>
    /// QA on PR 49 then found a 2-3 s freeze about 3 s after loading, when the first warm-up outlook landed during the
    /// shopping catalog load. The first outlook is now built in the background with the projection
    /// (EstateStore.Prime), the warm-up waits <see cref="WarmDelay"/> after predictions are ready, builds
    /// one outlook per frame, and gives up for the session if one ever takes longer than <see cref="WarmTooSlow"/>.
    /// </remarks>
    public override void PreOpenCheck()
    {
        base.PreOpenCheck();
#if DEV_BUILD || QA_BUILD
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        WarmOutlooks();
        warmCost.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started), IsOpen);
#else
        WarmOutlooks();
#endif
    }

    private void WarmOutlooks()
    {
        if (warmStopped || !plugin.Store.PredictionsReady)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        warmFrom ??= now + WarmDelay;
        if (now < warmFrom)
        {
            return;
        }

        foreach (var world in plugin.Configuration.WatchedWorlds)
        {
            if (plugin.Store.LiveWorld(world) is not { } data)
            {
                continue;
            }

            foreach (var plot in data.Plots)
            {
                if (!plot.IsLottery || outlookCache.ContainsKey(PlotKey(plot)))
                {
                    continue;
                }

                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                OutlookOf(plot, now);
                var took = System.Diagnostics.Stopwatch.GetElapsedTime(started);
                if (took > WarmTooSlow)
                {
                    warmStopped = true;
#if DEV_BUILD || QA_BUILD
                    Plugin.Log.Information($"[perf] stopped warming plot outlooks: one took {took.TotalMilliseconds:F0} ms");
#else
                    Plugin.Log.Debug($"Stopped warming plot outlooks: one took {took.TotalMilliseconds:F0} ms.");
#endif
                }

                warmed++;
                return; // One per frame.
            }
        }

#if DEV_BUILD || QA_BUILD
        if (warmed > 0)
        {
            Plugin.Log.Information($"[perf] plot outlooks warmed: {warmed}");
        }
#endif
        warmed = 0;
        warmFrom = now + WarmRest;
    }

#if DEV_BUILD || QA_BUILD
    private readonly FrameCost warmCost = new("looking for plots to prepare");

#endif
    // Outlooks the warm-up has built since it last found nothing to do; Dev and QA builds log the total once it's done.
    private int warmed;
}
