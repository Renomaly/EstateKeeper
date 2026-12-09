using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>Estates tab: the plot watchlist, open plots from PaissaDB, and owned estates later.</summary>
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

    private void DrawEstates()
    {
        var now = DateTimeOffset.UtcNow;
        DrawYourEstates(now);
        ImGuiHelpers.ScaledDummy(8f);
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

        Widgets.IconTile(FontAwesomeIcon.Eye, Theme.Accent);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, plot.Label);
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
            ImGui.TextColored(Theme.Faint, $"{Gil.Full(live.Price)} · {LiveSummary(live, includesYou: false)}");
        }
        else if (plugin.Configuration.LivePlotData && fetched is not null && fetched.FetchedAt > plot.LastSeenAt)
        {
            ImGui.TextColored(Theme.Results, "Not listed as open on PaissaDB, so it may have sold");
        }
        else
        {
            ImGui.TextColored(Theme.Faint, $"{Gil.Full(plot.LastPrice)} when seen {AlertMessages.Ago(now - plot.LastSeenAt)}");
        }

        ImGui.EndGroup();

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

    private void DrawOpenPlots(DateTimeOffset now)
    {
        var config = plugin.Configuration;
        var worlds = config.WatchedWorlds;
        Widgets.Eyebrow("Open plots");
        if (!config.LivePlotData)
        {
            Widgets.Hint("Turn on live plot data in settings → Live data to see open plots and entry counts on your worlds.");
            if (ImGui.Button("Open settings##live"))
            {
                plugin.ToggleConfigUi();
            }

            return;
        }

        var filter = plugin.Store.Data.PlotFilter;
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
            var matches = data.Plots
                .Where(filter.Matches)
                .OrderBy(p => p.IsLottery && p.Phase == LottoPhase.Entry ? p.Entries ?? int.MaxValue : int.MaxValue)
                .ThenBy(p => p.Price)
                .ToList();

            ImGui.TextColored(Theme.Muted, $"{world} · {matches.Count} of {data.Plots.Count} open plots · updated {AlertMessages.Ago(now - data.FetchedAt)}");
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
        Widgets.IconTile(FontAwesomeIcon.MapMarkerAlt, plot.IsLottery ? Theme.Entry : Theme.Results);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, plot.Label);
        if (isNew)
        {
            ImGui.SameLine();
            Widgets.Pill("New", Theme.Accent);
        }

        var buyers = (plot.AllowsPersonal, plot.AllowsFreeCompany) switch
        {
            (true, true) => "Personal or FC",
            (true, false) => "Personal only",
            (false, true) => "FC only",
            _ => string.Empty,
        };
        ImGui.TextColored(Theme.Muted, $"{plot.Size} · {Gil.Short(plot.Price)} · {buyers}");
        ImGui.TextColored(Theme.Faint, LiveSummary(plot, includesYou: false));
        ImGui.EndGroup();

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
