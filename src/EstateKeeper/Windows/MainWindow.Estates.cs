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

    private void DrawEstates() => DrawEstatesPages(DateTimeOffset.UtcNow);

    private bool plotsShown;

    private void DrawPlots()
    {
        var now = DateTimeOffset.UtcNow;

        // Finding plots and keeping track of the ones you like are separate jobs, so each has its own page.
        var open = plugin.Configuration.WatchedWorlds.Sum(w => plugin.Store.LiveWorld(w)?.Plots.Count ?? 0);
        var watched = plugin.Store.Watchlist.All.Count;
        // The first time the Plots tab shows in a session it opens on Browse (Renomaly, 2026-12-12), unless something
        // asked for a particular page.
        if (!plotsShown)
        {
            plotsShown = true;
            pendingPlotsSection ??= 0;
            plotsSection = pendingPlotsSection.Value;
        }

        var section = plotsSection;
        using (var bar = ImRaii.TabBar("##plots-sections"))
        {
            if (bar)
            {
                string[] labels = [$"Browse ({open})###plots-browse", $"Watchlist ({watched})###plots-watchlist", "Compare###plots-compare"];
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
    /// A pill when the plot's history clearly stands out (High demand, Popular, Quiet, Very quiet). Average and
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

    /// <summary>Right-click menu on a plot row: show it on the map, travel there with Lifestream, or see its lottery history.</summary>
    private void PlotMenu(string id, string world, ResidentialDistrict district, int ward, int plot, string label, bool clickable = true)
    {
        if (clickable && ImGui.IsItemHovered())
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

    /// <summary>The plot menu's items: map, travel, lottery history (the address is copied by clicking it on the plot). Shared by the right-click and ••• menus.</summary>
    private void PlotMenuItems(string world, ResidentialDistrict district, int ward, int plot, string label)
    {
        ImGui.TextColored(Theme.Muted, $"{label}, {world}");
        ImGui.Separator();
        if (ImGui.MenuItem("Show on map"))
        {
            PlotMap.Open(district, plot);
        }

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
                Widgets.Tooltip("Install Lifestream to travel to plots in one click.");
            }
        }

        if (ImGui.MenuItem("Lottery history"))
        {
            historyPlot = (world, district, ward, plot, label);
            openHistory = true;
        }
    }

    /// <summary>
    /// Makes the text just drawn a copy-the-address link (Renomaly, 2026-12-11): a hand cursor on hover, and a click copies
    /// "District · W11 P26" with a small "Copied" notice, the same as clicking the address on a placard.
    /// </summary>
    private static void CopyAddressOnClick(ResidentialDistrict district, int ward, int plot)
    {
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Click to copy the address.");
        }

        if (ImGui.IsItemClicked())
        {
            CopyAddress(district, ward, plot);
        }
    }

    /// <summary>Copies "District · W11 P26" and shows a small "Copied" notice.</summary>
    private static void CopyAddress(ResidentialDistrict district, int ward, int plot)
    {
        var address = TravelAddress.Copyable(district, ward, plot);
        ImGui.SetClipboardText(address);
        Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title = "EstateKeeper",
            Content = $"Copied {address}",
            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Success,
        });
    }

    private static PlacardInfo ToPlacard(LivePlot plot) =>
        new(plot.District, plot.Ward, plot.Plot, plot.Size, plot.Price, plot.AllowsFreeCompany, plot.AllowsPersonal);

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
