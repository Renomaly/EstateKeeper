using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>The Plots page (watchlist, browser and odds), and what happens as the window opens and closes.</summary>
internal sealed partial class MainWindow
{
    public override void OnOpen()
    {
        plugin.ShowWhatsNewIfUnseen();

        // Opening EstateKeeper is like reopening the PaissaDB website: reconnect if the live connection was closed.
        plugin.Live.Resume(DateTimeOffset.UtcNow);
    }

    public override void OnClose()
    {
        // An import or update still waiting for an answer is dropped, not shown again next time.
        layoutImport = null;
        layoutUpdate = null;
        celebrating = null;
        var now = DateTimeOffset.UtcNow;
        foreach (var world in plugin.Store.Data.LiveWorlds)
        {
            world.LastViewedAt = now;
        }

        plugin.Store.Save();
    }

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

        if (pendingPlotsSection is { } pending)
        {
            plotsSection = pending;
            pendingPlotsSection = null;
        }

        Widgets.UnderlineTabs("plots-sections", ["Browse", "Watchlist", "Compare"], ref plotsSection, [open.ToString(System.Globalization.CultureInfo.InvariantCulture), watched.ToString(System.Globalization.CultureInfo.InvariantCulture), null]);
        var section = plotsSection;
        ImGuiHelpers.ScaledDummy(4f);
        switch (section)
        {
            case 1: DrawWatchlist(now); break;
            case 2: DrawCompare(now); break;
            default: DrawOpportunities(now); break;
        }
    }

    /// <summary>
    /// "Scanned 3 hours ago" when PaissaDB's count is more than half an hour old, or null. Counts only change when
    /// someone running PaissaHouse opens the placard, so an old count can be lower than the real one.
    /// </summary>
    private static string? CountAge(LivePlot live)
    {
        var age = DateTimeOffset.UtcNow - live.LastUpdated;
        return live.LastUpdated == default || age < TimeSpan.FromMinutes(30) || age > TimeSpan.FromDays(30)
            ? null
            : age > TimeSpan.FromDays(1)
                ? $"Scanned {OddsFormat.Ago(age)}, may be out of date."
                : $"Scanned {OddsFormat.Ago(age)}.";
    }

    /// <summary>Right-click menu on a plot row: show it on the map, travel there with Lifestream, or see its lottery history.</summary>
    private void PlotMenu(string id, string world, ResidentialDistrict district, int ward, int plot, string label, bool clickable = true)
    {
        if (clickable && ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        using var menu = Widgets.ContextMenu($"##plotmenu-{id}");
        if (!menu)
        {
            return;
        }

        PlotMenuItems(world, district, ward, plot, label);
    }

    /// <summary>The plot menu's items: map, travel, lottery history (the address is copied by clicking it on the plot). Shared by the right-click and ••• menus.</summary>
    private void PlotMenuItems(string world, ResidentialDistrict district, int ward, int plot, string label, bool travel = true, bool header = true)
    {
        if (header)
        {
            ImGui.TextColored(Theme.Muted, $"{label}, {world}");
        }

        Widgets.Divider();
        if (ImGui.MenuItem("Show on map"))
        {
            PlotMap.Open(district, plot);
        }

        // Otherwise the row has its own Travel button.
        if (travel)
        {
            TravelMenuItem(new TravelPlace(world, district, ward, plot));
        }

        if (ImGui.MenuItem("Lottery history"))
        {
            historyPlot = (world, district, ward, plot, label);
            openHistory = true;
        }
    }

    /// <summary>Gets an address as a name, the shorter way when there isn't room for all of it.</summary>
    private static string AddressIn(float room, ResidentialDistrict district, int ward, int plot) =>
        HousingInfo.Address(district, ward, plot) is { } address && Widgets.NameWidth(address) <= room ? address : HousingInfo.ShortAddress(district, ward, plot);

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
        if (!Widgets.Chip(label, selected.Contains(value)))
        {
            return false;
        }

        if (!selected.Remove(value))
        {
            selected.Add(value);
        }

        return true;
    }
}
