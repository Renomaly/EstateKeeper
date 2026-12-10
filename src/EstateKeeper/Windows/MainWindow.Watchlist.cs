using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The Watchlist at the top of the Plots tab: a collapsible section of compact cards, one per watched plot, sortable,
/// and never affected by the search filters below it. Plots that aren't open right now stay on it.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] WatchlistSortNames = ["Preference", "Winning chance", "Price", "Competition"];

    // The "Add a plot" form, for watching a plot that isn't open right now.
    private int addWorld;
    private int addDistrict;
    private int addWard = 1;
    private int addPlot = 1;
    private int addSize;

    private void DrawWatchlist(DateTimeOffset now)
    {
        var config = plugin.Configuration;
        var plots = plugin.Store.Watchlist.All;
        var open = !config.WatchlistCollapsed;
        var scale = ImGuiHelpers.GlobalScale;

        // Header: chevron, "Watchlist", count. Clicking it folds the section; the choice is remembered.
        var start = ImGui.GetCursorScreenPos();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Muted, (open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString());
        }

        ImGui.SameLine();
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "Watchlist");
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, plots.Count == 1 ? "1 plot" : $"{plots.Count} plots");
        var headerEnd = ImGui.GetItemRectMax();
        if (ImGui.IsMouseHoveringRect(start, headerEnd) && ImGui.IsWindowHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                config.WatchlistCollapsed = open;
                plugin.SaveConfiguration();
                open = !open;
            }
        }

        // Sort and Add on the right.
        if (open)
        {
            var sortWidth = 130 * scale;
            var addLabel = "Add a plot";
            var addWidth = ImGui.CalcTextSize(addLabel).X + (ImGui.GetStyle().FramePadding.X * 2);
            Widgets.SameLineRight(sortWidth + addWidth + ImGui.GetStyle().ItemSpacing.X);
            var sort = (int)config.WatchlistSort;
            ImGui.SetNextItemWidth(sortWidth);
            if (Choice("##watch-sort", ref sort, WatchlistSortNames))
            {
                config.WatchlistSort = (WatchlistSort)sort;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Sort the Watchlist.");
            }

            ImGui.SameLine();
            if (ImGui.Button(addLabel))
            {
                ImGui.OpenPopup("##watch-add");
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Watch a plot by its address, even if it isn't for sale right now.");
            }

            DrawAddWatchPopup(now);
        }

        if (!open)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        if (plots.Count == 0)
        {
            Widgets.Hint(plugin.Configuration.AskToWatchPlacards
                ? "Open a For Sale placard in game, star an open plot below, or use Add a plot to watch one."
                : "Star an open plot below, or use Add a plot to watch one. (Asking at placards is off in settings.)");
            return;
        }

        WatchedPlot? remove = null;
        foreach (var plot in SortWatchlist(plots, config.WatchlistSort, now))
        {
            var focused = BeginFocus(NavTarget.PlotKey(plot.World, plot.District, plot.Ward, plot.Plot));
            if (DrawWatchCard(plot, now))
            {
                remove = plot;
            }

            EndFocus(focused);
            ImGuiHelpers.ScaledDummy(2f);
        }

        if (remove is not null)
        {
            plugin.Store.Watchlist.Remove(remove.Id);
            plugin.Store.Save();
        }
    }

    private IEnumerable<WatchedPlot> SortWatchlist(IReadOnlyList<WatchedPlot> plots, WatchlistSort sort, DateTimeOffset now)
    {
        var rows = plots.Select(p =>
        {
            var live = plugin.Store.FindLive(p.World, p.District, p.Ward, p.Plot);
            return (Plot: p, Live: live, Outlook: live is null ? null : OutlookOf(live, now));
        }).ToList();

        static int Preference(PlotWant want) => want switch
        {
            PlotWant.Favourite => 0,
            PlotWant.Normal => 1,
            _ => 2,
        };

        var ordered = sort switch
        {
            WatchlistSort.WinningChance => rows.OrderBy(r => (r.Outlook?.ProjectedChance ?? r.Outlook?.CurrentChance) is null ? 1 : 0)
                .ThenByDescending(r => r.Outlook?.ProjectedChance ?? r.Outlook?.CurrentChance ?? 0),
            WatchlistSort.Price => rows.OrderBy(r => (r.Live?.Price ?? r.Plot.LastPrice) > 0 ? 0 : 1)
                .ThenBy(r => r.Live?.Price ?? r.Plot.LastPrice),
            WatchlistSort.Competition => rows.OrderBy(r => r.Outlook?.OthersAtClose is null && r.Outlook?.Count.Reported is null ? 1 : 0)
                .ThenBy(r => r.Outlook?.OthersAtClose?.Likely ?? r.Outlook?.Count.Reported ?? 0),
            _ => rows.OrderBy(r => Preference(r.Plot.Want)),
        };

        return ordered.ThenBy(r => r.Plot.Label, StringComparer.Ordinal).Select(r => r.Plot);
    }

    /// <summary>
    /// One watched plot as a compact card: name, address and price, the three key numbers, then when it was scanned,
    /// whether you've entered, how much you want it and a ••• menu. Returns true when the star was clicked to unwatch.
    /// </summary>
    private bool DrawWatchCard(WatchedPlot plot, DateTimeOffset now)
    {
        var live = plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
        var fetched = plugin.Store.LiveWorld(plot.World);
        var outlook = live is null ? null : OutlookOf(live, now);
        var entered = plugin.Store.Entries.InCycle(now).Any(e => plot.IsAt(e.World, e.District, e.Ward, e.Plot) && e.Outcome == EntryOutcome.Entered);
        var unwatch = false;
        var scale = ImGuiHelpers.GlobalScale;

        AutoCard($"##watchcard-{plot.Id}", Theme.Surface, () =>
        {
            // Header: district tile, name, "Ward 9 · Plot 33 · Large · 47.5M gil", star on the right.
            Widgets.DistrictTile(plot.District);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, HousingInfo.Name(plot.District));
            var price = live?.Price ?? plot.LastPrice;
            var parts = new List<string> { $"Ward {plot.Ward}", $"Plot {plot.Plot}", plot.Size.ToString() };
            if (price > 0)
            {
                parts.Add($"{Gil.Short(price)} gil");
            }

            if (plugin.Configuration.WatchedWorlds.Count > 1)
            {
                parts.Add(plot.World);
            }

            ImGui.TextColored(Theme.Muted, string.Join(" · ", parts));
            ImGui.EndGroup();
            PlotMenu($"watchcard-{plot.Id}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);

            Widgets.SameLineRight(ImGui.GetFrameHeight());
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
            unwatch = Widgets.IconButton($"##unwatch-{plot.Id}", FontAwesomeIcon.Star);
            ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("On your watchlist. Click to stop watching.");
            }

            ImGuiHelpers.ScaledDummy(4f);

            // The three numbers, in thirds. Clicking them opens the plot's details window.
            if (live is { IsLottery: true } && outlook is not null)
            {
                var third = (ImGui.GetContentRegionAvail().X - (ImGui.GetStyle().ItemSpacing.X * 2)) / 3;
                var x = ImGui.GetCursorPosX();
                ImGui.BeginGroup();
                void Figure(int column, string label, string value, Vector4 colour)
                {
                    if (column > 0)
                    {
                        ImGui.SameLine(x + ((third + ImGui.GetStyle().ItemSpacing.X) * column));
                    }

                    ImGui.BeginGroup();
                    ImGui.TextColored(Theme.Muted, label);
                    using (plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(colour, value);
                    }

                    ImGui.EndGroup();
                }

                var reported = outlook.Count.Reported?.ToString(CultureInfo.InvariantCulture) ?? "—";
                if (outlook.Count.EntriesOpen)
                {
                    Figure(0, "Estimated chance", outlook.ProjectedOddsText, outlook.ProjectedChance is null ? Theme.Text : Theme.Prediction);
                    Figure(1, "Reported entries", reported, Theme.Text);
                    Figure(2, "Expected entries", outlook.OthersAtClose is null ? "—" : outlook.CompetingText, Theme.Text);
                }
                else
                {
                    Figure(0, "Your chance in the draw", outlook.CurrentOddsText, Theme.Text);
                    Figure(1, "Final entries", reported, Theme.Text);
                }

                ImGui.EndGroup();
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    Widgets.Tooltip(Details.Shows(live) ? "Click to close the details window." : "Click to open this plot's details.");
                }

                if (ImGui.IsItemClicked())
                {
                    Details.Toggle(live);
                }
            }
            else if (live is not null)
            {
                ImGui.TextColored(Theme.Muted, "For sale first come, first served (not a lottery).");
            }
            else
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Muted, fetched is not null && plot.LastSeenAt != default && fetched.FetchedAt > plot.LastSeenAt
                    ? "Not for sale right now: it may have sold. It stays here, and shows up again if it opens."
                    : "Not for sale right now. It stays here, and shows up again if it opens.");
                ImGui.PopTextWrapPos();
            }

            ImGuiHelpers.ScaledDummy(4f);

            // Footer: when it was scanned (amber when old), then Entry submitted, how much you want it, and •••.
            ImGui.AlignTextToFramePadding();
            if (outlook?.CountAge is { } age && outlook.Count.EntriesOpen)
            {
                var stale = outlook.Freshness == CountFreshness.Stale;
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(stale ? Theme.Caution : Theme.Faint, (stale ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Clock).ToIconString());
                }

                ImGui.SameLine();
                ImGui.TextColored(stale ? Theme.Caution : Theme.Faint, $"scanned {OddsFormat.Ago(age)}");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(stale
                        ? "This count is old, so the real count is probably higher."
                        : "When the entry count was last scanned. It only changes when a PaissaHouse user opens the placard.");
                }
            }
            else if (live is null && plot.LastSeenAt != default)
            {
                ImGui.TextColored(Theme.Faint, $"Placard last seen {AlertMessages.Ago(now - plot.LastSeenAt)}");
            }
            else
            {
                ImGui.TextColored(Theme.Faint, string.Empty);
            }

            var wantWidth = 110 * scale;
            var badge = "Entry submitted";
            float badgeWidth = 0;
            if (entered)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    badgeWidth = ImGui.CalcTextSize(FontAwesomeIcon.CheckCircle.ToIconString()).X;
                }

                badgeWidth += ImGui.CalcTextSize(badge).X + (ImGui.GetStyle().ItemSpacing.X * 2);
            }

            Widgets.SameLineRight(badgeWidth + wantWidth + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
            if (entered)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Good, FontAwesomeIcon.CheckCircle.ToIconString());
                }

                ImGui.SameLine();
                ImGui.TextColored(Theme.Good, badge);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("You have an entry on this plot this lottery, from your Lottery tab.");
                }

                ImGui.SameLine();
            }

            DrawWantCombo(plot, wantWidth);
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##watchmore-{plot.Id}", FontAwesomeIcon.EllipsisH))
            {
                ImGui.OpenPopup($"##watchmenu-{plot.Id}");
            }

            ImGui.PopStyleColor();
            using var menu = ImRaii.Popup($"##watchmenu-{plot.Id}");
            if (menu)
            {
                ImGui.TextColored(Theme.Muted, $"{plot.Label}, {plot.World}");
                ImGui.Separator();
                if (live is { IsLottery: true } && outlook is not null && ImGui.MenuItem(Details.Shows(live) ? "Close details" : "Open details"))
                {
                    Details.Toggle(live);
                }

                PlotMenuItems(plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
                ImGui.Separator();
                if (ImGui.MenuItem("Stop watching"))
                {
                    unwatch = true;
                }
            }
        }, estimate: 130 * scale);

        return unwatch;
    }

    /// <summary>A drop-down over <paramref name="names"/>. Returns true when the choice changed.</summary>
    private static bool Choice(string label, ref int index, string[] names)
    {
        var changed = false;
        index = Math.Clamp(index, 0, names.Length - 1);
        using var combo = ImRaii.Combo(label, names[index]);
        if (combo)
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (ImGui.Selectable(names[i], i == index))
                {
                    index = i;
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>The "Add a plot" popup: world, district, ward, plot and size, for a plot that isn't open right now.</summary>
    private void DrawAddWatchPopup(DateTimeOffset now)
    {
        using var popup = ImRaii.Popup("##watch-add");
        if (!popup)
        {
            return;
        }

        var worlds = plugin.Configuration.WatchedWorlds;
        if (worlds.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "Add a world in Settings > Live data first.");
            return;
        }

        var width = 180 * ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Text, "Watch a plot");
        ImGui.TextColored(Theme.Faint, "Even if it isn't for sale right now.");
        ImGuiHelpers.ScaledDummy(2f);

        addWorld = Math.Clamp(addWorld, 0, worlds.Count - 1);
        var worldNames = worlds.ToArray();
        ImGui.SetNextItemWidth(width);
        Choice("World##add-world", ref addWorld, worldNames);

        var districts = Enum.GetValues<ResidentialDistrict>();
        var districtNames = districts.Select(d => HousingInfo.Name(d)).ToArray();
        ImGui.SetNextItemWidth(width);
        Choice("District##add-district", ref addDistrict, districtNames);

        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt("Ward##add-ward", ref addWard, 1))
        {
            addWard = Math.Clamp(addWard, 1, 30);
        }

        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt("Plot##add-plot", ref addPlot, 1))
        {
            addPlot = Math.Clamp(addPlot, 1, 60);
        }

        var sizes = Enum.GetValues<PlotSize>();
        var sizeNames = sizes.Select(s => s.ToString()).ToArray();
        ImGui.SetNextItemWidth(width);
        Choice("Size##add-size", ref addSize, sizeNames);

        ImGuiHelpers.ScaledDummy(2f);
        var world = worlds[addWorld];
        var district = districts[Math.Clamp(addDistrict, 0, districts.Length - 1)];
        var already = plugin.Store.Watchlist.All.Any(p => p.IsAt(world, district, addWard, addPlot));
        using (ImRaii.Disabled(already))
        {
            if (Widgets.PrimaryButton(already ? "Already watched" : "Watch this plot"))
            {
                plugin.Store.Watchlist.AddAddress(world, district, addWard, addPlot, sizes[Math.Clamp(addSize, 0, sizes.Length - 1)], now);
                plugin.Store.Save();
                ImGui.CloseCurrentPopup();
            }
        }
    }
}
