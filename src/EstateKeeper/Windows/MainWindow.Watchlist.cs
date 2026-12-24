using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The plots being watched, on the list's last tab (Renomaly approved the Daylight mock-ups, 2026-12-23): how they're sorted,
/// the ones visited, comparing them, and adding one by its address. The filters for the plots for sale never affect them, and
/// those that aren't for sale right now stay on the list.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] WatchlistSortNames = ["Your rating", "Winning chance", "Price", "Competition"];
    private static readonly string[] WatchVisitedNames = ["Visited or not", "Visited", "Not visited yet"];

    // Which of them show, as an index into WatchVisitedNames.
    private int watchVisitedFilter;

    // The "Add a plot" form, for watching a plot that isn't open right now.
    private int addWorld;
    private int addDistrict;
    private int addWard = 1;
    private int addPlot = 1;
    private int addSize;

    /// <summary>The toolbar's second line while the watched plots show: which of them, Compare, Add a plot and the sort.</summary>
    private void DrawWatchBar(Vector2 at, BarShape bar, float from, float width, DateTimeOffset now)
    {
        const string Compare = "Compare";
        const string Add = "Add a plot";
        const string SortBy = "Sort by";
        const string CompareTip = "Put up to three of them side by side";
        const string AddTip = "Watch a plot by its address, even if it isn't for sale right now";
        var scale = ImGuiHelpers.GlobalScale;
        var config = plugin.Configuration;
        var many = plugin.Store.Watchlist.All.Count;
        var visited = WatchVisitedNames[watchVisitedFilter];
        var sort = WatchlistSortNames[(int)config.WatchlistSort];
        var find = bar.Narrow || bar.OneRow;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var end = width - bar.Right;
        (bool Links, bool SortBy) fit = Needs(true, true) <= end - from ? (true, true) : (Needs(true, false) <= end - from, false);
        var x = bar.OneRow ? end - Needs(fit.Links, fit.SortBy) : from;
        if (many > 0)
        {
            if (find)
            {
                if (DrawBarIcon("plots.find", FontAwesomeIcon.Search, pen.At(x + (BarIconWide / 2), bar.Filters), "Search by address, or by a word in your note", plotSearchText.Length > 0))
                {
                    (plotSearchOpen, plotSearchFocus) = (true, true);
                }

                x += BarIconWide + 6;
            }

            Place(x);
            using (var combo = Widgets.PlainCombo("##watch-visited", visited))
            {
#if QA_BUILD
                Qa.QaProbe.MarkItem("plots.visited", watchVisitedFilter > 0 ? visited : null);
#endif
                for (var i = 0; combo && i < WatchVisitedNames.Length; i++)
                {
                    if (ImGui.Selectable(WatchVisitedNames[i], i == watchVisitedFilter))
                    {
                        watchVisitedFilter = i;
                    }
                }
            }

            x += Wide(visited) + bar.Gap;
        }

        if (many > 1)
        {
            if (Link("plots.compare", FontAwesomeIcon.BalanceScale, Compare, CompareTip))
            {
                plotsComparing = true;
            }
        }

        var add = Link("plots.add", FontAwesomeIcon.Plus, Add, AddTip) || watchAddAsked;
        ImGui.SetNextWindowPos(new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + (4 * scale)), ImGuiCond.Appearing);
        if (add)
        {
            watchAddAsked = false;
            ImGui.OpenPopup(AddWatchPopup);
        }

        DrawAddWatchPopup(now);
        if (many < 2)
        {
            return;
        }

        if (fit.SortBy)
        {
            pen.Right(plugin.Fonts.Body, end - Wide(sort) - 7, bar.Filters - 10.5f, 21, Theme.Muted, SortBy);
        }

        Place(end - Wide(sort));
        using (var combo = Widgets.PlainCombo("##watch-sort", sort))
        {
#if QA_BUILD
            Qa.QaProbe.MarkItem("plots.sort", sort);
#endif
            for (var i = 0; combo && i < WatchlistSortNames.Length; i++)
            {
                if (ImGui.Selectable(WatchlistSortNames[i], i == (int)config.WatchlistSort))
                {
                    config.WatchlistSort = (WatchlistSort)i;
                    plugin.SaveConfiguration();
                }
            }
        }

        void Place(float left) => ImGui.SetCursorScreenPos(pen.At(left, bar.Filters - 14));

        float Wide(string words) => Widgets.PlainComboWidth(words) / scale;

        float LinkWide(string words, bool inWords) => inWords ? (Widgets.LinkWidth(words) / scale) + bar.Gap : BarIconWide;

        float Needs(bool links, bool sortBy) =>
            (many == 0 ? 0 : (find ? BarIconWide + 6 : 0) + Wide(visited) + bar.Gap)
            + (many > 1 ? LinkWide(Compare, links) : 0) + LinkWide(Add, links)
            + (many > 1 ? 8 + Wide(sort) + (sortBy ? 7 + pen.Width(plugin.Fonts.Body, SortBy) : 0) : 0);

        // Yellow words, or the icon that stands for them in a small window.
        bool Link(string id, FontAwesomeIcon icon, string words, string tip)
        {
            bool clicked;
            if (fit.Links)
            {
                ImGui.SetCursorScreenPos(pen.At(x, bar.Filters) - new Vector2(0, ImGui.GetTextLineHeight() / 2));
                clicked = Widgets.LinkText(words, tip);
#if TEST_COMMANDS
                Qa.TestHook.Press(id, ref clicked);
#endif
            }
            else
            {
                clicked = DrawBarIcon(id, icon, pen.At(x + (BarIconWide / 2), bar.Filters), $"{words}\n{tip}", on: true);
            }

            x += LinkWide(words, fit.Links);
            return clicked;
        }
    }

    /// <summary>Gets the watched plots that show, in the order the player chose.</summary>
    private IEnumerable<PlotLine> WatchedShown(PlotSearch search, DateTimeOffset now)
    {
        var shown = plugin.Store.Watchlist.All
            .Where(p => watchVisitedFilter switch { 1 => p.VisitedAt is not null, 2 => p.VisitedAt is null, _ => true })
            .Where(p => search.Text.Length == 0 || search.Matches(p.District, p.Ward, p.Plot) || p.Note.Contains(search.Text, StringComparison.OrdinalIgnoreCase))
            .Select(p => new PlotLine(PlotSpot.Of(p), plugin.Store.FindLive(p.World, p.District, p.Ward, p.Plot) is { } live ? OpportunityOf(live, now) : null, p));
        var ordered = plugin.Configuration.WatchlistSort switch
        {
            WatchlistSort.WinningChance => shown.OrderByDescending(r => ChanceOf(r) ?? -1),
            WatchlistSort.Price => shown.OrderBy(r => r.Price > 0 ? r.Price : long.MaxValue),
            WatchlistSort.Competition => shown.OrderBy(r => r.Offer?.Outlook?.OthersAtClose?.Likely ?? r.Offer?.Outlook?.Count.Reported ?? int.MaxValue),
            _ => shown.OrderBy(r => r.Watched!.Want switch { PlotWant.Favourite => 0, PlotWant.Normal => 1, _ => 2 }),
        };
        return ordered.ThenBy(r => r.Watched!.Label, StringComparer.Ordinal);

        static double? ChanceOf(PlotLine row) => row.Offer?.Outlook?.ProjectedChance ?? row.Offer?.Outlook?.CurrentChance;
    }

    /// <summary>A right-click on a row: the player's rating and note for a watched plot, then the map, travel and lottery history.</summary>
    private void DrawRowMenu(PlotLine row)
    {
        var (world, district, ward, plot) = row.At;
        using var menu = Widgets.ContextMenu($"##plotmenu-{row.At.Key}");
        if (!menu)
        {
            return;
        }

        var address = AddressOf(row.At, shortForm: false);
        ImGui.TextColored(Theme.Muted, $"{address}, {world}");
        if (row.Watched is { } watched)
        {
            Widgets.Divider();
            foreach (var want in new[] { PlotWant.Favourite, PlotWant.Normal, PlotWant.Backup })
            {
                if (ImGui.MenuItem(WatchedPlot.NameOf(want), string.Empty, watched.Want == want) && watched.Want != want)
                {
                    watched.Want = want;
                    plugin.Store.Save();
                }
            }

            Widgets.Divider();
            if (plugin.Store.Watchlist.All.Count > 1 && ImGui.MenuItem("Compare"))
            {
                OpenCompare(watched.Id);
            }

            if (ImGui.MenuItem(watched.Note.Length > 0 ? "Edit note" : "Add a note"))
            {
                StartWatchNote(watched);
            }
        }

        PlotMenuItems(world, district, ward, plot, address, header: false);
    }

    /// <summary>A drop-down over <paramref name="names"/>. Returns true when the choice changed.</summary>
    private static bool Choice(string label, ref int index, string[] names)
    {
        var changed = false;
        index = Math.Clamp(index, 0, names.Length - 1);
        using var combo = Widgets.Combo(label, names[index]);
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
        using var popup = Widgets.Popup(AddWatchPopup);
        if (!popup)
        {
            return;
        }

        var worlds = plugin.Configuration.WatchedWorlds;
        if (worlds.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "Add a world in Settings › Housing › Worlds first.");
            return;
        }

        var width = 180 * ImGuiHelpers.GlobalScale;
        Widgets.Heading("Watch a plot");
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

        Number("Ward", ref addWard, HousingInfo.Wards);
        Number("Plot", ref addPlot, HousingInfo.PlotsPerWard);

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

        // Its name stands where the names of the drop-downs are.
        void Number(string name, ref int value, int max)
        {
            var left = ImGui.GetCursorPosX();
            Widgets.Stepper($"add-{name}", ref value, 1, max, inForm: true);
            ImGui.SameLine(left + width + ImGui.GetStyle().ItemInnerSpacing.X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(name);
        }
    }
}
