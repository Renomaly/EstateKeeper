using System.Numerics;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// Task-oriented navigation: anything actionable can be clicked to open the tab it belongs to, scrolled to and
/// briefly highlighted, so the player goes straight to the entry, estate, plot or goal they clicked.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly TimeSpan HighlightFor = TimeSpan.FromSeconds(2.5);

    private NavTarget? focus;
    private DateTimeOffset focusAt;
    private int focusScrollFrames;

    /// <summary>Puts this watched plot beside others, as the first of them.</summary>
    internal void OpenCompare(Guid watchId)
    {
        Navigate(NavTarget.Open(MainTab.Plots));
        plotsWatching = true;
        StartCompare(watchId);
    }

    /// <summary>Opens the window at a target: its tab, and the item to bring into view.</summary>
    internal void Navigate(NavTarget target)
    {
        OpenWhole();
        page = target.Tab;
        focus = target.Focus is null ? null : target;
        focusAt = DateTimeOffset.UtcNow;

        // The tab's content size is only known a frame or two after switching, so scrolling is retried briefly.
        focusScrollFrames = 3;

        if (target.GoalId is { } goal)
        {
            openGoal = goal;
        }

        if (target is { Tab: MainTab.Garden, HomeId: { } garden })
        {
            (gardenHome, openBed) = (garden, null);
        }
        else if (target.HomeId is { } home)
        {
            // Its visit timer: what an alert about a home is for.
            OpenHome(home);
            homeView = HomeView.Upkeep;
        }

        if (target.Focus == NavTarget.ChoresKey)
        {
            // They stand at the top of the page, so there's nothing to scroll to.
            FoldChores(false);
            focus = null;
        }

        if (target.Tab == MainTab.Plots)
        {
            plotsComparing = false;
            if (target.PlotAt is { } plot)
            {
                // On the tab that's open when the plot is on it, else on one that has it.
                openPlot = new PlotSpot(plot.World, plot.District, plot.Ward, plot.Plot);
                bringUpPlot = true;
            }
            else
            {
                (plotsWatching, openPlot) = (false, null);
            }
        }
    }

    // Whether the tab still has to be found that lists the plot the player asked for.
    private bool bringUpPlot;

    /// <summary>Opens the tab that lists the open plot: the one that's open if it can, else the watched plots or the plot's lottery.</summary>
    private void BringUpPlot(PlotSpot plot, DateTimeOffset now)
    {
        bringUpPlot = false;
        if (ListPlots(now).Rows.Any(r => r.At.Is(plot)))
        {
            return;
        }

        plotsWatching = WatchedAt(plot) is not null;
        if (plotsWatching || plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot) is not { } live)
        {
            return;
        }

        if (plugin.Configuration.WatchedWorlds.FirstOrDefault(w => w.Equals(live.World, StringComparison.OrdinalIgnoreCase)) is { } world)
        {
            plugin.Configuration.PlotsWorld = world;
            plugin.SaveConfiguration();
        }

        // The other filters stay as the player set them: the plot's details open whether they hide it or not.
        if (plugin.Store.Status(live, now).Cycle(includeUnconfirmed: true) is { } cycle)
        {
            plugin.Store.Data.PlotFilter.Cycle = cycle;
            plugin.Store.Save();
        }
    }

    /// <summary>
    /// Call just before drawing an item that can be navigated to. When it is the target, scrolls it into view and
    /// returns where it starts, for <see cref="EndFocus"/> to highlight.
    /// </summary>
    private (Vector2 Start, float Width)? BeginFocus(string key)
    {
        if (focus is null || !focus.Matches(key))
        {
            return null;
        }

        if (focusScrollFrames > 0)
        {
            ImGui.SetScrollHereY(0.12f);
            focusScrollFrames--;
        }

        return (ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
    }

    /// <summary>Draws a fading outline around the item that was navigated to.</summary>
    private void EndFocus((Vector2 Start, float Width)? begun)
    {
        if (begun is not { } b)
        {
            return;
        }

        var age = DateTimeOffset.UtcNow - focusAt;
        if (age > HighlightFor)
        {
            focus = null;
            return;
        }

        var alpha = 1f - (float)(age / HighlightFor);
        var pad = new Vector2(4, 3) * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var end = new Vector2(b.Start.X + b.Width, ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y);
        ImGui.GetWindowDrawList().AddRect(b.Start - pad, end + pad, ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, alpha)), 8 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, ImDrawFlags.None, 2f);
    }

    /// <summary>Forgets a target whose item was never drawn (for example a plot no longer listed).</summary>
    private void ExpireFocus()
    {
        if (focus is not null && DateTimeOffset.UtcNow - focusAt > HighlightFor)
        {
            focus = null;
        }
    }
}
