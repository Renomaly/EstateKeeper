using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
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
        var plots = plugin.Store.Watchlist.All;
        Widgets.Eyebrow($"Watchlist · {plots.Count}");
        if (plots.Count == 0)
        {
            Widgets.Hint(plugin.Configuration.AskToWatchPlacards
                ? "Open a For Sale placard in game, or use the eye on an open plot below, to watch it."
                : "Asking at placards is off. Turn on \"Ask to watch plots\" in settings, or use the eye on an open plot below.");
        }

        WatchedPlot? remove = null;
        foreach (var plot in plots)
        {
            if (DrawWatchedPlot(plot, now))
            {
                remove = plot;
            }
        }

        if (remove is not null)
        {
            plugin.Store.Watchlist.Remove(remove.Id);
            plugin.Store.Save();
        }

        ImGuiHelpers.ScaledDummy(8f);
        DrawOpenPlots(now);
    }

    /// <summary>Draws one watched plot. Returns true when its remove button was clicked.</summary>
    private bool DrawWatchedPlot(WatchedPlot plot, DateTimeOffset now)
    {
        var live = plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
        var fetched = plugin.Store.LiveWorld(plot.World);

        Widgets.DistrictTile(plot.District);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, plot.Label);
        if (live is not null)
        {
            DemandPill(live);
            TrendPill(live);
        }

        var buyers = (plot.AllowsPersonal, plot.AllowsFreeCompany) switch
        {
            (true, true) => "Personal or Free Company",
            (true, false) => "Personal only",
            (false, true) => "Free Company only",
            _ => "Buyer type unknown",
        };
        ImGui.TextColored(Theme.Muted, $"{plot.World} · {plot.Size} · {buyers}");
        if (live is not null)
        {
            ImGui.TextColored(Theme.Faint, $"{Gil.Full(live.Price)} · {OddsLine(live)}");
        }
        else if (fetched is not null && fetched.FetchedAt > plot.LastSeenAt)
        {
            ImGui.TextColored(Theme.Results, "Not listed as open on PaissaDB, so it may have sold");
        }
        else
        {
            ImGui.TextColored(Theme.Faint, $"{Gil.Full(plot.LastPrice)} when seen {AlertMessages.Ago(now - plot.LastSeenAt)}");
        }

        ImGui.EndGroup();
        PlotMenu($"watched-{plot.Id}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);

        Widgets.SameLineRight(ImGui.GetFrameHeight());
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        var clicked = Widgets.IconButton($"##unwatch-{plot.Id}", FontAwesomeIcon.TrashAlt);
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Stop watching");
        }

        ImGuiHelpers.ScaledDummy(2f);
        return clicked;
    }

    /// <summary>Entry count and odds, such as "11 entries · 1 in 12 (8%)", or the plot's sale type.</summary>
    /// <summary>
    /// " (counted 3h ago)" when PaissaDB's count is more than half an hour old. Counts only change when
    /// someone running PaissaHouse walks past the plot, so an old count can be lower than the real one.
    /// </summary>
    private static string CountAge(LivePlot live)
    {
        var age = DateTimeOffset.UtcNow - live.LastUpdated;
        return live.LastUpdated == default || age < TimeSpan.FromMinutes(30) || age > TimeSpan.FromDays(30)
            ? string.Empty
            : age > TimeSpan.FromDays(1)
                ? $" (counted {AlertMessages.Ago(age)}, may be out of date)"
                : $" (counted {AlertMessages.Ago(age)})";
    }

    private static string LiveSummary(LivePlot live, bool includesYou)
    {
        if (!live.IsLottery)
        {
            return "First come, first served";
        }

        return live.Phase switch
        {
            LottoPhase.Entry when live.Entries is { } n => $"{n} {(n == 1 ? "entry" : "entries")}{CountAge(live)} · {WinOdds.Describe(n, includesYou)}",
            LottoPhase.Results => live.Entries is { } n ? $"Results period · {n} entries" : "Results period",
            LottoPhase.Unavailable => "Not available until the next entry period",
            _ => "Entry count not known yet",
        };
    }

    /// <summary>"Popular" or "Quiet" when past entry periods show plots like this one end with clearly more or fewer entries.</summary>
    private void DemandPill(LivePlot plot)
    {
        if (!plot.IsLottery)
        {
            return;
        }

        var traits = PlotTraits.Of(plot);
        var projection = plugin.Store.Projection(DateTimeOffset.UtcNow);
        var popularity = projection.PopularityOf(traits);
        var (label, colour, meaning) = popularity switch
        {
            Popularity.HighlySought => ("Highly sought", Theme.Results, "among the busiest tenth"),
            Popularity.Popular => ("Popular", Theme.Results, "busier than most"),
            Popularity.Quiet => ("Quiet", Theme.Entry, "quieter than most"),
            Popularity.VeryQuiet => ("Very quiet", Theme.Entry, "among the quietest tenth"),
            _ => (null, Theme.Muted, null),
        };
        if (label is null)
        {
            return;
        }

        ImGui.SameLine();
        Widgets.Pill(label, colour);
        if (ImGui.IsItemHovered())
        {
            var basis = projection.HistoryOf(traits)?.Basis;
            ImGui.SetTooltip($"In past lotteries this plot has been {meaning} compared with other {plot.Size.ToString().ToLowerInvariant()} plots for the same buyers"
                + (string.IsNullOrEmpty(basis) ? "." : $", judging from {basis}.")
                + "\nThis is its history, not how busy the current lottery is.");
        }
    }

    /// <summary>A small pill when this lottery's bidding is clearly off its usual pace, or a late rush is likely.</summary>
    private void TrendPill(LivePlot plot)
    {
        if (plot is not { IsLottery: true, Phase: LottoPhase.Entry })
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var (label, colour, meaning) = plugin.Store.Projection(now).TrendOf(PlotTraits.Of(plot), now) switch
        {
            BiddingTrend.Accelerating => ("Busier than usual", Theme.Results, "Entries are coming in faster than this plot's history expects at this point in the lottery."),
            BiddingTrend.SlowerThanExpected => ("Quieter than usual", Theme.Entry, "Entries are coming in slower than this plot's history expects at this point in the lottery."),
            BiddingTrend.LateSurgeExpected => ("Late rush likely", Theme.Results, "Plots like this have usually drawn a large share of their entries in the last day."),
            _ => ((string?)null, Theme.Muted, string.Empty),
        };
        if (label is null)
        {
            return;
        }

        ImGui.SameLine();
        Widgets.Pill(label, colour);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(meaning);
        }
    }

    /// <summary>The plot's current odds, plus the projected odds at the close while entries are open.</summary>
    private string OddsLine(LivePlot live)
    {
        // A count from an earlier period says nothing about this one: show it as unknown, never as a low count.
        if (live is { IsLottery: true, Phase: LottoPhase.Entry or LottoPhase.Results } && !ObservationCheck.CountIsCurrent(live, plugin.Store.Clock, DateTimeOffset.UtcNow))
        {
            return "Entry count not seen yet this period";
        }

        var line = LiveSummary(live, includesYou: false);
        return live is { IsLottery: true, Phase: LottoPhase.Entry, Entries: { } n } && ProjectedOddsText(n, includesYou: false, live) is { } projected
            ? $"{line} · {projected}"
            : line;
    }

    private void DrawOpenPlots(DateTimeOffset now)
    {
        var config = plugin.Configuration;
        var worlds = config.WatchedWorlds;
        Widgets.Eyebrow("Browse open plots");
        ImGui.TextColored(Theme.Faint, LifestreamTravel.IsAvailable
            ? "Right-click a plot to travel there with Lifestream."
            : "Right-click a plot to copy its address. With Lifestream installed you can travel there too.");
        var filter = plugin.Store.Data.PlotFilter;
        var goals = plugin.Store.Data.Budgets.Where(g => g.IsHouse).ToList();
        if (goals.Count > 0)
        {
            // Housing goals already say what the player is after, so the browser can reuse them.
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, "Show plots for:");
            foreach (var goal in goals)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"{goal.Name}##goal-filter-{goal.Id}"))
                {
                    HousingGoals.Apply(goal, filter);
                    plugin.Store.Save();
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip($"{goal.Size} · {HousingGoals.Describe(goal)} · up to {Gil.Short(goal.GoalGil)}");
                }
            }
        }

        if (DrawPlotFilter(filter))
        {
            plugin.Store.Save();
        }

        var any = false;
        foreach (var world in worlds)
        {
            var data = plugin.Store.LiveWorld(world);
            if (data is null)
            {
                Widgets.Hint($"{world}: waiting for PaissaDB…");
                continue;
            }

            viewedBaseline.TryGetValue(world, out var baseline);
            var matches = filter.Order(data.Plots.Where(filter.Matches)).ToList();

            ImGui.TextColored(Theme.Muted, $"{world} · {matches.Count} of {data.Plots.Count} open plots · last change {AlertMessages.Ago(now - data.FetchedAt)}");
            foreach (var plot in matches)
            {
                any = true;
                DrawOpenPlot(plot, baseline is { } seen && plot.FirstSeen > seen, now);
            }
        }

        if (!any && worlds.Count > 0)
        {
            Widgets.Hint("No open plots match your filter right now.");
        }
    }

    private void DrawOpenPlot(LivePlot plot, bool isNew, DateTimeOffset now)
    {
        Widgets.DistrictTile(plot.District);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, plot.Label);
        if (isNew)
        {
            ImGui.SameLine();
            Widgets.Pill("New", Theme.Accent);
        }

        DemandPill(plot);
        TrendPill(plot);

        var buyers = (plot.AllowsPersonal, plot.AllowsFreeCompany) switch
        {
            (true, true) => "Personal or FC",
            (true, false) => "Personal only",
            (false, true) => "FC only",
            _ => string.Empty,
        };
        ImGui.TextColored(Theme.Muted, $"{plot.Size} · {Gil.Short(plot.Price)} · {buyers}");
        ImGui.TextColored(Theme.Faint, OddsLine(plot));
        ImGui.EndGroup();
        PlotMenu($"open-{plot.World}-{plot.Label}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);

        var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot)) is not null;
        Widgets.SameLineRight(ImGui.GetFrameHeight());
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        using (ImRaii.Disabled(watched))
        {
            if (Widgets.IconButton($"##watch-{plot.Label}", watched ? FontAwesomeIcon.Check : FontAwesomeIcon.Eye))
            {
                plugin.Store.Watchlist.Add(plot.World, ToPlacard(plot), now);
                plugin.Store.Save();
            }
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(watched ? "On your watchlist" : "Add to watchlist");
        }

        ImGuiHelpers.ScaledDummy(2f);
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
                ImGui.SetTooltip("Install Lifestream (and vnavmesh) to travel to plots in one click.");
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
    private static bool DrawPlotFilter(PlotFilter filter)
    {
        var changed = false;

        foreach (var district in Enum.GetValues<ResidentialDistrict>())
        {
            changed |= ToggleChip($"{HousingInfo.Name(district).Replace("The ", string.Empty)}##d{district}", filter.Districts, district);
            ImGui.SameLine();
        }

        ImGui.NewLine();
        foreach (var size in Enum.GetValues<PlotSize>())
        {
            changed |= ToggleChip($"{size}##s{size}", filter.Sizes, size);
            ImGui.SameLine();
        }

        ImGui.TextColored(Theme.Faint, "·");
        ImGui.SameLine();
        foreach (var buyer in Enum.GetValues<BuyerFilter>())
        {
            var label = buyer switch { BuyerFilter.Personal => "Personal", BuyerFilter.FreeCompany => "FC", _ => "Anyone" };
            var active = filter.Buyer == buyer;
            if (Chip($"{label}##b{buyer}", active))
            {
                filter.Buyer = buyer;
                changed = true;
            }

            ImGui.SameLine();
        }

        ImGui.NewLine();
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
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo("##plotsort", SortName(filter.Sort)))
        {
            if (combo)
            {
                foreach (var sort in Enum.GetValues<PlotSort>())
                {
                    if (ImGui.Selectable(SortName(sort), filter.Sort == sort))
                    {
                        filter.Sort = sort;
                        changed = true;
                    }
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        return changed;
    }

    private static string SortName(PlotSort sort) => sort switch
    {
        PlotSort.Cheapest => "Cheapest",
        PlotSort.Newest => "Newest",
        PlotSort.Location => "Location",
        _ => "Best odds",
    };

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
