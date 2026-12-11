using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// Extra prediction features in a plot's details: how much the player wants it, similar plots with a better chance,
/// and the entry simulator.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>For a watched plot, how much the player wants it. The entry planner weighs this against its chance.</summary>
    private void DrawWantRow(LivePlot live)
    {
        if (plugin.Store.Watchlist.Find(live.World, ToPlacard(live)) is not { } watched)
        {
            return;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "How much you want it");
        var width = 130 * ImGuiHelpers.GlobalScale;
        Widgets.SameLineRight(width);
        DrawWantCombo(watched, width);
    }

    private void DrawWantCombo(WatchedPlot watched, float width)
    {
        ImGui.SetNextItemWidth(width);
        using (var combo = ImRaii.Combo($"##want-{watched.Id}", WatchedPlot.NameOf(watched.Want)))
        {
            if (combo)
            {
                foreach (var want in new[] { PlotWant.Favourite, PlotWant.Normal, PlotWant.Backup })
                {
                    if (ImGui.Selectable(WatchedPlot.NameOf(want), want == watched.Want))
                    {
                        watched.Want = want;
                        plugin.Store.Save();
                    }
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("The entry planner weighs this against the chance: favourites count double, backups half.");
        }
    }

    /// <summary>The open plots this one is compared with, best estimated chance first, each clickable.</summary>
    private void DrawComparable(Opportunity target, IReadOnlyList<Opportunity> market, Core.Housing.BuyerType? buyer)
    {
        var comparable = PlotInsights.Comparable(target, market, buyer)
            .OrderByDescending(o => o.Outlook?.ProjectedChance ?? 0)
            .ToList();
        if (comparable.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No comparable open plots seen on this world right now.");
            return;
        }

        foreach (var other in comparable.Take(12))
        {
            var plot = other.Plot;
            var row = RowStart();
            ImGui.TextColored(Theme.Text, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · Ward {plot.Ward} · Plot {plot.Plot}");
            var chance = other.Outlook?.ProjectedOddsText ?? other.Odds;
            Widgets.SameLineRight(ImGui.CalcTextSize(chance).X);
            ImGui.TextColored(Theme.Prediction, chance);
            if (RowClicked(row, $"{Gil.Full(plot.Price)} · {other.Reason}\nClick to show this plot."))
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }

        if (comparable.Count > 12)
        {
            ImGui.TextColored(Theme.Faint, $"And {comparable.Count - 12} more in the Plots tab.");
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>Similar plots on the same world with a clearly better estimated final chance, each clickable.</summary>
    private void DrawAlternatives(Opportunity target, IReadOnlyList<Opportunity> market)
    {
        var better = PlotInsights.BetterAlternatives(target, market);
        if (better.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Text, "Similar plots with a better chance");
        foreach (var alternative in better)
        {
            var plot = alternative.Plot;
            var row = RowStart();
            ImGui.TextColored(Theme.Text, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · Ward {plot.Ward} · Plot {plot.Plot}");
            var chance = alternative.Outlook?.ProjectedOddsText ?? alternative.Odds;
            Widgets.SameLineRight(ImGui.CalcTextSize(chance).X);
            ImGui.TextColored(Theme.Prediction, chance);
            if (RowClicked(row, $"{Gil.Full(plot.Price)} · {alternative.Reason}\nClick to show this plot."))
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }
    }

    /// <summary>Opens the entry simulator filled in from a plot, in the details window in place of the card.</summary>
    private void OpenSimulator(LivePlot live, PlotOutlook o, Opportunity? opportunity, IReadOnlyList<Opportunity> market, bool inPanel = false)
    {
        var similar = opportunity is null
            ? []
            : PlotInsights.BetterAlternatives(opportunity, market, 8)
                .Select(a => a.Outlook?.OthersAtClose?.Likely ?? 0)
                .ToList();
        plugin.Simulator.Load(live, o, opportunity?.Budget.Available, similar);
        if (inPanel)
        {
            // The Plots tab's side panel swaps to the simulator in place.
            panelSimulating = true;
            return;
        }

        simulating = true;
        if (!Details.Shows(live))
        {
            Details.Open(live);
        }
    }
}
