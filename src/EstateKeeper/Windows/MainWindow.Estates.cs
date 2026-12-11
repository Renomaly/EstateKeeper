using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>Plots tab (watchlist, browser and odds) and the Estates tab (homes you own).</summary>
internal sealed partial class MainWindow
{
    // "New" flags compare against when each world was last viewed before this window opened.
    private readonly Dictionary<string, DateTimeOffset?> viewedBaseline = new(StringComparer.OrdinalIgnoreCase);

    public override void OnOpen()
    {
        plugin.ShowWhatsNewIfUnseen();

        // Opening EstateKeeper is like reopening the PaissaDB website: reconnect if the live connection was closed.
        plugin.Live.Resume(DateTimeOffset.UtcNow);
        viewedBaseline.Clear();
        foreach (var world in plugin.Store.Data.LiveWorlds)
        {
            viewedBaseline[world.World] = world.LastViewedAt;
        }
    }

    public override void OnClose()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var world in plugin.Store.Data.LiveWorlds)
        {
            world.LastViewedAt = now;
        }

        plugin.Store.Save();
    }

    private void DrawEstates() => DrawYourEstates(DateTimeOffset.UtcNow);

    private void DrawPlots()
    {
        var now = DateTimeOffset.UtcNow;

        // Finding plots and keeping track of the ones you like are separate jobs, so each has its own page.
        var open = plugin.Configuration.WatchedWorlds.Sum(w => plugin.Store.LiveWorld(w)?.Plots.Count ?? 0);
        var watched = plugin.Store.Watchlist.All.Count;
        var section = plotsSection;
        using (var bar = ImRaii.TabBar("##plots-sections"))
        {
            if (bar)
            {
                string[] labels = [$"Browse plots ({open})###plots-browse", $"Watchlist ({watched})###plots-watchlist", "Compare###plots-compare"];
                for (var i = 0; i < labels.Length; i++)
                {
                    var flags = pendingPlotsSection == i ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                    if (ImGui.BeginTabItem(labels[i], flags))
                    {
                        section = i;
                        ImGui.EndTabItem();
                    }
                }

                pendingPlotsSection = null;
            }
        }

        plotsSection = section;
        ImGuiHelpers.ScaledDummy(4f);
        switch (section)
        {
            case 1: DrawWatchlist(now); break;
            case 2: DrawCompare(now); break;
            default: DrawOpportunities(now); break;
        }
    }

    /// <summary>Entry count and odds, such as "11 entries · 1 in 12 (8%)", or the plot's sale type.</summary>
    /// <summary>
    /// " · scanned 3 hours ago" when PaissaDB's count is more than half an hour old. Counts only change when
    /// someone running PaissaHouse opens the placard, so an old count can be lower than the real one.
    /// </summary>
    private static string CountAge(LivePlot live)
    {
        var age = DateTimeOffset.UtcNow - live.LastUpdated;
        return live.LastUpdated == default || age < TimeSpan.FromMinutes(30) || age > TimeSpan.FromDays(30)
            ? string.Empty
            : age > TimeSpan.FromDays(1)
                ? $" · scanned {OddsFormat.Ago(age)} (may be out of date)"
                : $" · scanned {OddsFormat.Ago(age)}";
    }

    private static string LiveSummary(LivePlot live, bool includesYou)
    {
        if (!live.IsLottery)
        {
            return "First come, first served";
        }

        return live.Phase switch
        {
            LottoPhase.Entry when live.Entries is { } n => $"{n} {(n == 1 ? "entry" : "entries")}{CountAge(live)} · {OddsFormat.OneIn(n, includesYou)}",
            LottoPhase.Results => live.Entries is { } n ? $"Results period · {n} entries" : "Results period",
            LottoPhase.Unavailable => "Not available until the next entry period",
            _ => "Entry count not known yet",
        };
    }

    /// <summary>
    /// A pill when the plot's history clearly stands out (Highly sought-after, Popular, Quiet, Very quiet). Average and
    /// Unknown show nothing, to keep rows uncluttered; the details panel always shows it.
    /// </summary>
    private static void DemandPill(PlotOutlook? outlook)
    {
        if (outlook is null || outlook.Popularity is Popularity.Unknown or Popularity.Average)
        {
            return;
        }

        var busy = outlook.Popularity is Popularity.HighlySought or Popularity.Popular;
        ImGui.SameLine();
        Widgets.Pill(PlotOutlook.Label(outlook.Popularity), busy ? Theme.Results : Theme.Entry);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Historical popularity: how busy this plot has been in past lotteries compared with plots of the same size and buyers."
                + "\nThis is its history, not how busy the current lottery is.");
        }
    }

    /// <summary>A pill when this lottery's bidding is clearly off its usual pace, or a late surge is expected. Steady shows nothing.</summary>
    private static void TrendPill(PlotOutlook? outlook)
    {
        if (outlook is null || !outlook.Count.EntriesOpen || outlook.Trend is not (BiddingTrend.Accelerating or BiddingTrend.SlowerThanExpected or BiddingTrend.LateSurgeExpected))
        {
            return;
        }

        ImGui.SameLine();
        Widgets.Pill(PlotOutlook.Label(outlook.Trend), outlook.Trend == BiddingTrend.SlowerThanExpected ? Theme.Entry : Theme.Results);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Bidding trend this lottery: " + TrendMeaning(outlook.Trend));
        }
    }

    /// <summary>Right-click menu on a plot row: travel there with Lifestream, or copy its address.</summary>
    private void PlotMenu(string id, string world, ResidentialDistrict district, int ward, int plot, string label)
    {
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        using var menu = ImRaii.ContextPopupItem($"##plotmenu-{id}");
        if (!menu)
        {
            return;
        }

        PlotMenuItems(world, district, ward, plot, label);
    }

    /// <summary>The plot menu's items: travel, lottery history, copy address. Shared by the right-click and ••• menus.</summary>
    private void PlotMenuItems(string world, ResidentialDistrict district, int ward, int plot, string label)
    {
        ImGui.TextColored(Theme.Muted, $"{label}, {world}");
        ImGui.Separator();
        if (LifestreamTravel.IsAvailable)
        {
            if (LifestreamTravel.IsBusy)
            {
                if (ImGui.MenuItem("Stop travelling"))
                {
                    LifestreamTravel.Abort();
                }
            }
            else if (ImGui.MenuItem("Travel to this plot"))
            {
                if (LifestreamTravel.GoTo(world, district, ward, plot))
                {
                    Plugin.ChatGui.Print($"Travelling to {label}, {world} with Lifestream.", "EstateKeeper");
                }
            }
        }
        else
        {
            using (ImRaii.Disabled())
            {
                ImGui.MenuItem("Travel to this plot");
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                Widgets.Tooltip("Install Lifestream (and vnavmesh) to travel to plots in one click.");
            }
        }

        if (ImGui.MenuItem("Lottery history"))
        {
            historyPlot = (world, district, ward, plot, label);
            openHistory = true;
        }

        if (ImGui.MenuItem("Copy address"))
        {
            ImGui.SetClipboardText(TravelAddress.Copyable(world, district, ward, plot));
        }
    }

    private static PlacardInfo ToPlacard(LivePlot plot) =>
        new(plot.District, plot.Ward, plot.Plot, plot.Size, plot.Price, plot.AllowsFreeCompany, plot.AllowsPersonal);

    /// <summary>Draws the filter controls. Returns true when something changed.</summary>
    /// <summary>
    /// The always-visible quick filters: sizes, buyers and districts as one-click chips, wrapping onto a new line when
    /// the window is narrow. The rest (price, sorting) stays behind the filter icon.
    /// </summary>
    private static bool DrawQuickFilters(PlotFilter filter)
    {
        var changed = false;
        var right = ImGui.GetWindowContentRegionMax().X;
        void Next(string nextLabel)
        {
            var nextWidth = ImGui.CalcTextSize(nextLabel).X + (ImGui.GetStyle().FramePadding.X * 2);
            ImGui.SameLine();
            if (ImGui.GetCursorPosX() + nextWidth > right)
            {
                ImGui.NewLine();
            }
        }

        var first = true;
        void Place(string label)
        {
            if (!first)
            {
                Next(label.Split("##")[0]);
            }

            first = false;
        }

        foreach (var size in Enum.GetValues<PlotSize>())
        {
            var label = $"{size}##s{size}";
            Place(label);
            changed |= ToggleChip(label, filter.Sizes, size);
        }

        foreach (var buyer in new[] { BuyerFilter.Personal, BuyerFilter.FreeCompany })
        {
            var label = buyer == BuyerFilter.Personal ? "Personal##bP" : "FC##bF";
            Place(label);
            if (Chip(label, filter.Buyer == buyer))
            {
                filter.Buyer = filter.Buyer == buyer ? BuyerFilter.Any : buyer;
                changed = true;
            }
        }

        foreach (var district in Enum.GetValues<ResidentialDistrict>())
        {
            var label = $"{HousingInfo.Name(district).Replace("The ", string.Empty, StringComparison.Ordinal)}##d{district}";
            Place(label);
            changed |= ToggleChip(label, filter.Districts, district);
        }

        return changed;
    }

    private static bool DrawPlotFilter(PlotFilter filter)
    {
        var changed = false;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Max price");
        ImGui.SameLine();
        var maxPrice = filter.MaxPrice;
        if (Widgets.GilInput("gil##maxprice", ref maxPrice, 130 * ImGuiHelpers.GlobalScale))
        {
            filter.MaxPrice = maxPrice;
            changed = true;
        }

        ImGui.SameLine();
        var enterable = filter.EnterableOnly;
        if (ImGui.Checkbox("Accepting entries only", ref enterable))
        {
            filter.EnterableOnly = enterable;
            changed = true;
        }

        if (filter.MaxPrice == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "(0 = any)");
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Sort by");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo("##plotsort", Opportunities.SortName(filter.Sort)))
        {
            if (combo)
            {
                foreach (var sort in Enum.GetValues<PlotSort>())
                {
                    if (ImGui.Selectable(Opportunities.SortName(sort), filter.Sort == sort))
                    {
                        filter.Sort = sort;
                        changed = true;
                    }

                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(Opportunities.SortHelp(sort));
                    }
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        return changed;
    }

    private static bool ToggleChip<T>(string label, List<T> selected, T value)
    {
        if (!Chip(label, selected.Contains(value)))
        {
            return false;
        }

        if (!selected.Remove(value))
        {
            selected.Add(value);
        }

        return true;
    }

    private static bool Chip(string label, bool active)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, active ? Theme.Accent : Theme.Surface2);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, active ? Theme.AccentHover : Theme.Surface3);
        ImGui.PushStyleColor(ImGuiCol.Text, active ? Theme.OnAccent : Theme.Muted);
        var clicked = ImGui.SmallButton(label);
        ImGui.PopStyleColor(3);
        return clicked;
    }
}
