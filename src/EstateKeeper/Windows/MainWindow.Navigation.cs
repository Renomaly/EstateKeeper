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

    /// <summary>Opens the Plots tab's Compare page with this watched plot first in it.</summary>
    internal void OpenCompare(Guid watchId)
    {
        Navigate(NavTarget.Open(MainTab.Plots));
        pendingPlotsSection = 2;
        var config = plugin.Configuration;
        var chosen = config.ComparePlots ?? plugin.Store.Watchlist.All.Take(CompareSlots).Select(p => p.Id).ToList();
        if (!chosen.Contains(watchId))
        {
            config.ComparePlots = [watchId, .. chosen.Take(CompareSlots - 1)];
            plugin.SaveConfiguration();
        }
    }

    /// <summary>Opens the window at a target: its tab, and the item to bring into view.</summary>
    internal void Navigate(NavTarget target)
    {
        IsOpen = true;
        if (target.Tab == MainTab.Schedule && tab != (int)MainTab.Schedule)
        {
            tabBeforeSchedule = tab;
        }

        tab = (int)target.Tab;
        focus = target.Focus is null ? null : target;
        focusAt = DateTimeOffset.UtcNow;

        // The tab's content size is only known a frame or two after switching, so scrolling is retried briefly.
        focusScrollFrames = 3;

        if (target.GoalId is { } goal)
        {
            selectedGoal = goal;
            goalSection = (int)target.Section;
        }

        if (target.Tab == MainTab.Plots)
        {
            pendingPlotsSection = 0;
        }

        if (target.FocusesPlot)
        {
            // A watched plot is found on the Watchlist page; any other plot on Browse.
            var watched = plugin.Store.Watchlist.All.FirstOrDefault(p => target.Matches(NavTarget.PlotKey(p.World, p.District, p.Ward, p.Plot)));
            pendingPlotsSection = watched is null ? 0 : 1;

            // A watched plot's card opens straight away. Waiting for its row let Browse, still drawn for the frame
            // before the Watchlist page shows, take the request (and put it in its hidden Split panel).
            if (watched is not null && plugin.Store.FindLive(watched.World, watched.District, watched.Ward, watched.Plot) is { IsLottery: true } live)
            {
                pendingDetails = null;
                Details.Open(live);
            }
            else
            {
                pendingDetails = target.Focus;
            }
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

    /// <summary>
    /// Makes an area clickable without covering the buttons inside it: shows a hand cursor, a light hover tint and a
    /// tooltip, and returns true when it was clicked.
    /// </summary>
    private static bool ClickArea(Vector2 min, Vector2 max, string tooltip)
    {
        if (!ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows)
            || !ImGui.IsMouseHoveringRect(min, max)
            || ImGui.IsAnyItemHovered()
            || ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId))
        {
            return false;
        }

        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.06f)), 6 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        Widgets.Tooltip(tooltip);
        return RowClick();
    }

    /// <summary>Makes the last item (such as a card or tile) clickable. Returns true when it was clicked.</summary>
    private static bool ClickLastItem(string tooltip) => ClickArea(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), tooltip);

    /// <summary>Starts a clickable row: remembers where it begins and how wide it is.</summary>
    private static (Vector2 Start, float Width) RowStart() => (ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);

    /// <summary>Ends a clickable row started with <see cref="RowStart"/>. Returns true when it was clicked.</summary>
    /// <remarks>
    /// The area runs from the row's first line to the bottom of its last item (whichever is lower: the cursor or the
    /// last item drawn), with even padding all round, so every line of a multi-line row is covered.
    /// </remarks>
    private static bool RowClicked((Vector2 Start, float Width) row, string tooltip)
    {
        // Half the gap between rows above and below, so neighbouring rows never overlap; a little more at the sides.
        var spacing = ImGui.GetStyle().ItemSpacing.Y;
        var vertical = Math.Min(RowPadding, spacing / 2);
        var bottom = Math.Max(ImGui.GetCursorScreenPos().Y - spacing, ImGui.GetItemRectMax().Y);
        var min = new Vector2(row.Start.X - RowPadding, row.Start.Y - vertical);
        var max = new Vector2(row.Start.X + row.Width + RowPadding, bottom + vertical);
        return ClickArea(min, max, tooltip);
    }

    /// <summary>The padding at the sides of a clickable row's highlight (and at most this above and below).</summary>
    private static float RowPadding => 5 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
}
