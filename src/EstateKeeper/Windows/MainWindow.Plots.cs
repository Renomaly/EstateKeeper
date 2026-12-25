using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Travel;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The Plots page (Renomaly approved the Daylight mock-ups, 2026-12-23): the plots for sale and the ones the player watches,
/// under one row of tabs. In a wide window the open plot's details stand beside the list, in a smaller one they take its
/// place. Also what happens as the window opens and closes.
/// </summary>
internal sealed partial class MainWindow
{
    // The line at the page's foot.
    private const float PlotsFootTall = 26;

    // Whether the list shows the plots being watched. Each session starts on the ones for sale (Renomaly, 2026-12-12).
    private bool plotsWatching;

    // Whether the watched plots are being compared, in place of the list.
    private bool plotsComparing;

    // The plot whose details the player opened: beside the list in a wide window, in its place in a smaller one.
    private PlotSpot? openPlot;

    // Whether the list also shows plots none of the player's characters can buy.
    private bool showUnbuyable;
    private string plotSearchText = string.Empty;

    /// <summary>Where a plot is.</summary>
    private readonly record struct PlotSpot(string World, ResidentialDistrict District, int Ward, int Plot)
    {
        /// <summary>Gets the key that navigation and the caches know the plot by.</summary>
        public string Key => NavTarget.PlotKey(World, District, Ward, Plot);

        /// <summary>Gets the key it has among the plots the characters enter for.</summary>
        public string HuntKey => new HuntPlot(World, District, Ward, Plot, null, 0, null).Key;

        public static PlotSpot Of(LivePlot live) => new(live.World, live.District, live.Ward, live.Plot);

        public static PlotSpot Of(WatchedPlot watched) => new(watched.World, watched.District, watched.Ward, watched.Plot);

        public bool Is(PlotSpot other) =>
            District == other.District && Ward == other.Ward && Plot == other.Plot && string.Equals(World, other.World, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A row of the list: a plot that's for sale, one the player watches, or both.</summary>
    /// <param name="At">Where it is.</param>
    /// <param name="Offer">What is known about it while it's for sale.</param>
    /// <param name="Watched">The player's own notes, on the list of watched plots.</param>
    private readonly record struct PlotLine(PlotSpot At, Opportunity? Offer, WatchedPlot? Watched)
    {
        public LivePlot? Live => Offer?.Plot;

        public PlotSize Size => Offer?.Plot.Size ?? Watched!.Size;

        public long Price => Offer?.Plot.Price ?? Watched!.LastPrice;
    }

    /// <summary>What the list shows, worked out each frame from the tab and the filters.</summary>
    private sealed class PlotsList
    {
        /// <summary>Gets the world whose plots are for sale here.</summary>
        public required string World { get; init; }

        /// <summary>Gets what PaissaDB says about that world, once it has answered.</summary>
        public LiveWorld? Data { get; init; }

        /// <summary>Gets what the player searches for.</summary>
        public required PlotSearch Search { get; init; }

        public required List<PlotLine> Rows { get; init; }

        /// <summary>Gets how many plots none of the player's characters can buy, which are hidden unless asked for.</summary>
        public int CantBuy { get; init; }

        /// <summary>Gets how many plots cost more than the player has, hidden while the list is sorted by the best chance within budget.</summary>
        public int OverBudget { get; init; }
    }

    /// <summary>Gets the world whose plots the page shows, or null while none is watched.</summary>
    private string? PlotsWorld
    {
        get
        {
            var worlds = plugin.Configuration.WatchedWorlds;
            return worlds.FirstOrDefault(w => w.Equals(plugin.Configuration.PlotsWorld, StringComparison.OrdinalIgnoreCase)) ?? worlds.FirstOrDefault();
        }
    }

    /// <summary>Gets the plot whose details fill the page, because the window is too small to show them beside the list.</summary>
    private PlotSpot? PlotOnItsOwn => page == MainTab.Plots && !plotsComparing && mainWindow.X < BesideFrom ? openPlot : null;

    /// <summary>
    /// Gets how the list is laid out. Players who never chose see a plot's details beside it, as in the approved mock-ups;
    /// older settings that chose Cards keep them.
    /// </summary>
    private PlotsView CurrentPlotsView =>
        plugin.Configuration.PlotsView ?? (plugin.Configuration.PlotsAsCards ? PlotsView.Comfortable : PlotsView.Split);

    public override void OnOpen()
    {
        base.OnOpen();
        plugin.ShowWhatsNewIfUnseen();

        // Opening EstateKeeper is like reopening the PaissaDB website: reconnect if the live connection was closed.
        plugin.Live.Resume(DateTimeOffset.UtcNow);
    }

    public override void OnClose()
    {
        // A question still waiting for an answer is dropped, not asked again next time.
        (deletePending, deletingGoal, removingHome, craftItem) = (null, null, null, null);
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

    /// <summary>Draws the page. Its parts reach the window's edges, and each scrolls by itself.</summary>
    private void DrawPlots()
    {
        var now = DateTimeOffset.UtcNow;
        var scale = ImGuiHelpers.GlobalScale;
        var window = ImGui.GetWindowSize();
        var top = ImGui.GetCursorPosY() <= ImGui.GetCursorStartPos().Y + 1 ? 0 : ImGui.GetCursorPosY();
        var at = ImGui.GetWindowPos() + new Vector2(0, top);
        var room = new Vector2(window.X, window.Y - top);
        ImGui.PushClipRect(at, at + room, false);
        if (plotsComparing)
        {
            DrawCompare(at, room, now);
        }
        else if (PlotOnItsOwn is { } own)
        {
            DrawPlotPage(own, at, room, now);
        }
        else if (PlotsWorld is null && !plotsWatching)
        {
            DrawNoPlots(at, room.X / scale, "No worlds watched", "Add one in Settings to see its plots here.", ("Add a world", plugin.OpenWorldSettings));
        }
        else
        {
            DrawPlotLists(at, room, now);
        }

        ImGui.PopClipRect();
    }

    /// <summary>The list with its toolbar, and beside it the open plot's details when there's room for both.</summary>
    private void DrawPlotLists(Vector2 at, Vector2 room, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = room.X / scale;
        if (bringUpPlot && openPlot is { } asked)
        {
            BringUpPlot(asked, now);
        }

#if DEV_BUILD || QA_BUILD
        // With the tab total ([perf] tab 2), splits a first-open hitch on Plots: the list, the toolbar, then the results.
        var perfStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var list = ListPlots(now);
#if DEV_BUILD || QA_BUILD
        PerfNote("plots list", perfStarted);
        perfStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif

        // Without a single plot there are no details to keep a column for. It stays while only a search or a filter leaves
        // nothing, so the toolbar doesn't jump while the player types.
        var any = plotsWatching ? plugin.Store.Watchlist.All.Count > 0 : list.Data is { Plots.Count: > 0 };
        var side = width >= BesideFrom && (openPlot is not null || (any && CurrentPlotsView == PlotsView.Split)) ? PlotPanelWide(width) : 0;
        var wide = width - side;
        var (tall, changed) = DrawPlotsToolbar(at, wide, list, now);
        if (changed)
        {
            plugin.Store.Save();
            list = ListPlots(now);
            if (openPlot is { } gone && !list.Rows.Any(r => r.At.Is(gone)))
            {
                // The player asked for other plots, so the open one goes with the ones before.
                openPlot = null;
            }
        }

#if DEV_BUILD || QA_BUILD
        PerfNote("plots toolbar", perfStarted);
#endif
        if (!GoesOn("plots"))
        {
            return;
        }

        var open = openPlot ?? (side > 0 && list.Rows.Count > 0 ? list.Rows[0].At : null);
        DrawPlotResults(at + new Vector2(0, tall * scale), new Vector2(wide * scale, room.Y - (tall * scale)), list, open, side > 0, now);
        if (side > 0)
        {
            DrawPlotPanel(at + new Vector2(wide * scale, 0), new Vector2(side * scale, room.Y), open, now);
        }
    }

    private static float PlotPanelWide(float width) =>
        Theme.Display == DisplayOption.Immersive ? Math.Clamp(width * 0.39f, 470, 560) : Math.Clamp(width * 0.342f, 410, 500);

    /// <summary>Works out what the list shows.</summary>
    /// <param name="now">The time.</param>
    /// <param name="other">Another filter than the player's own, or null.</param>
    private PlotsList ListPlots(DateTimeOffset now, PlotFilter? other = null)
    {
        var search = PlotSearch.Parse(plotSearchText);
        var world = PlotsWorld ?? string.Empty;
        var data = plugin.Store.LiveWorld(world);
        if (plotsWatching)
        {
            return new PlotsList { World = world, Data = data, Search = search, Rows = [.. WatchedShown(search, now)] };
        }

        var filter = other ?? plugin.Store.Data.PlotFilter;
        var matching = data is null ? [] : OpportunitiesOf(world, now).Where(o => filter.MatchesBrowse(o.Plot, plugin.Store.Clock, now) && search.Matches(o.Plot)).ToList();
        var budget = filter.Sort == PlotSort.BestOddsInBudget;
        var shown = Opportunities.Order(
                matching.Where(o => (showUnbuyable || o.Eligibility.Status != EligibilityStatus.Ineligible) && (!budget || o.Budget.Fits != false)),
                filter.Sort)

            // Plots the player checked and crossed on a must-have go below the rest (not when sorted by location).
            .OrderBy(o => filter.Sort != PlotSort.Location && RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot) ? 1 : 0);
        return new PlotsList
        {
            World = world,
            Data = data,
            Search = search,
            Rows = [.. shown.Select(o => new PlotLine(PlotSpot.Of(o.Plot), o, null))],
            CantBuy = matching.Count(o => o.Eligibility.Status == EligibilityStatus.Ineligible),
            OverBudget = budget ? matching.Count(o => o.Budget.Fits == false && o.Eligibility.Status != EligibilityStatus.Ineligible) : 0,
        };
    }

    // The list that was last shown: watched plots or not, the cycle and the world.
    private (bool Watching, PlotCycle Cycle, string World) plotsShown;

    /// <summary>The rows or cards under the toolbar, which scroll, over the line that says where they come from.</summary>
    private void DrawPlotResults(Vector2 at, Vector2 room, PlotsList list, PlotSpot? open, bool beside, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = room.X / scale;
        var cards = !plotsWatching && CurrentPlotsView == PlotsView.Comfortable;
        var shape = PlotRowShape.For(width, list.Rows.Any(r => AtClose(r.Offer) is not null), list.Rows.Any(r => IsRough(r.Offer)), plotsWatching && LifestreamTravel.IsAvailable, list.Rows.Any(r => r.Offer?.Outlook is not null));
        var top = cards || list.Rows.Count == 0 ? 0 : DrawPlotHeadings(at, width, shape) * scale;
        Widgets.Rule(at + new Vector2(0, top), room.X);
        ImGui.SetCursorScreenPos(at + new Vector2(0, top));
        ImGui.SetNextWindowContentSize(new Vector2(room.X - (18 * scale), 0));
        using (var results = ImRaii.Child("##plots-results", new Vector2(room.X, room.Y - top - (PlotsFootTall * scale)), false))
        {
            if (results)
            {
                // Another list starts at its top, not as far down as the one before it (DalamudQA on PR 129).
                var listed = (plotsWatching, plugin.Store.Data.PlotFilter.Cycle, plugin.Configuration.PlotsWorld ?? string.Empty);
                if (listed != plotsShown)
                {
                    plotsShown = listed;
                    (keptCard, seenCard, cardsOpen) = (null, null, null);
                    ImGui.SetScrollY(0);
                }

                var start = ImGui.GetCursorScreenPos();
                if (list.Rows.Count == 0)
                {
                    DrawNothingListed(start, width, list);
                }
                else if (cards)
                {
                    DrawOpportunityCards(list, shape, width, now);
                }
                else
                {
                    using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

                    // The plots nobody has seen in this lottery come last, under a heading of their own. The watched ones stay
                    // in the order the player chose.
                    var rows = plotsWatching ? list.Rows : [.. list.Rows.OrderBy(r => r.Offer is { } o && IsUnsure(o) ? 1 : 0)];
                    var from = plotsWatching ? -1 : rows.FindIndex(r => r.Offer is { } o && IsUnsure(o));
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var row = rows[i];
                        if (i == from)
                        {
                            var line = ImGui.GetCursorScreenPos();
                            Widgets.Rule(line, room.X);
                            ImGui.SetCursorScreenPos(line + (new Vector2(shape.Left, 4) * scale));
                            DrawUnconfirmedHeading(rows.Count - from, width - shape.Left - 24, first: from == 0);
                            ImGui.SetCursorScreenPos(line + new Vector2(0, (from == 0 ? 40 : 50) * scale));
                        }

                        if (DrawPlotRow(row, shape, width, i > 0, open is { } shown && row.At.Is(shown), now))
                        {
                            OpenOrClose(row.At, beside);
                        }
                    }

                    // With room under them, as many of the next lottery's as fit follow.
                    var fits = (int)((RoomBelow() - NextTall) / shape.Height);
                    var next = fits < 1 ? [] : NextAfter(list, now);
                    DrawNextHeading(shape, width, Math.Min(fits, next.Count), next.Count);
                    for (var i = 0; i < Math.Min(fits, next.Count); i++)
                    {
                        if (DrawPlotRow(next[i], shape, width, i > 0, open is { } shown && next[i].At.Is(shown), now))
                        {
                            OpenOrClose(next[i].At, beside);
                        }
                    }
                }

                DrawFootView();
            }
        }

        DrawPlotsFoot(at + new Vector2(0, room.Y - (PlotsFootTall * scale)), width, list, beside);
    }

    /// <summary>
    /// Gets the plots that may open in the next lottery, when only a few take entries now: there's room for them under the
    /// list, and they're what comes next.
    /// </summary>
    private List<PlotLine> NextAfter(PlotsList list, DateTimeOffset now)
    {
        const int Few = 5;
        var filter = plugin.Store.Data.PlotFilter;
        if (plotsWatching || filter.Cycle != PlotCycle.This || !list.Search.IsEmpty || list.Rows.Count > Few)
        {
            return [];
        }

        var later = filter.Clone();
        later.Cycle = PlotCycle.Next;
        return [.. ListPlots(now, later).Rows.Where(r => !list.Rows.Any(l => l.At.Is(r.At)))];
    }

    // How tall the heading over them is.
    private const float NextTall = 50;

    /// <summary>The heading over them. With more than fit a link opens them all.</summary>
    /// <param name="shape">The list's measures.</param>
    /// <param name="width">Its width.</param>
    /// <param name="fits">How many of them show. Without any there's no heading.</param>
    /// <param name="all">How many there are.</param>
    private void DrawNextHeading(in PlotRowShape shape, float width, int fits, int all)
    {
        if (fits < 1)
        {
            return;
        }

        const float Line = 26;
        const string All = "See all";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var at = start with { X = ImGui.GetWindowPos().X };
        Widgets.Rule(at, width * scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var count = $"{Figure(all)} plot{(all == 1 ? string.Empty : "s")}";
        var end = pen.Write(fonts.Lead, shape.Left, 14, Line, Theme.Pale, "May open next cycle");
        pen.Write(fonts.Note, end + 12, 15.5f, Line, Theme.Muted, all > fits ? $"{Figure(fits)} of {count}" : count);
        if (all > fits)
        {
            ImGui.SetCursorScreenPos(pen.At(width - (shape.Narrow ? 18 : 24) - (Widgets.LinkWidth(All) / scale), 14 + (Line / 2)) - new Vector2(0, ImGui.GetTextLineHeight() / 2));
            var clicked = Widgets.LinkText($"{All}##next-cycle");
#if TEST_COMMANDS
            Qa.TestHook.Press("plots.next-cycle", ref clicked);
#endif
            if (clicked)
            {
                OpenAllPlots(next: true);
            }
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, NextTall * scale));
    }

    // Beside the list another click on the open row closes it, unless a plot's details always show there.
    private void OpenOrClose(PlotSpot at, bool beside) =>
        openPlot = beside && CurrentPlotsView != PlotsView.Split && openPlot is { } already && already.Is(at) ? null : at;

    /// <summary>Says why the list is empty, and what to do about it.</summary>
    private void DrawNothingListed(Vector2 at, float width, PlotsList list)
    {
        if (plotsWatching)
        {
            if (plugin.Store.Watchlist.All.Count == 0)
            {
                DrawNoPlots(at, width, "Nothing on your watchlist yet", plugin.Configuration.AskToWatchPlacards
                    ? "Open a For Sale placard in the game, star a plot in the list, or add one by its address."
                    : "Star a plot in the list, or add one by its address. (Asking at placards is off in Settings.)", ("Add a plot", () => watchAddAsked = true));
            }
            else
            {
                DrawNoPlots(at, width, "No plots to show", !list.Search.IsEmpty ? $"None of your watched plots matches \"{list.Search.Text}\"."
                    : watchVisitedFilter == 1 ? "You haven't visited any watched plots yet. Visits are recorded when you open a plot's placard in person."
                    : "You've visited every plot on your watchlist.");
            }

            return;
        }

        var filter = plugin.Store.Data.PlotFilter;
        var (title, words) = list.Data is null ? ("Waiting for PaissaDB", $"The plots on {list.World} show here as soon as they arrive.")
            : !list.Search.IsEmpty ? ("No plots match", $"No open plots match \"{list.Search.Text}\". Try a ward or plot number, like 11 or W11 P26.")
            : PlotFilterText.Chips(filter, null).Count > 0 || list.CantBuy + list.OverBudget > 0 ? ("No plots match", "No open plots match your filters right now.")
            : filter.Cycle == PlotCycle.Next ? ("Nothing for the next lottery yet", "Plots show here as soon as somebody sees that they'll be for sale then.")
            : ("No plots right now", $"PaissaDB knows of no plot for sale on {list.World}.");
        DrawNoPlots(at, width, title, words);
    }

    /// <summary>A title with a few words under it and maybe a button, in place of a list.</summary>
    private void DrawNoPlots(Vector2 at, float width, string title, string words, (string Name, Action Do)? button = null)
    {
        var fonts = plugin.Fonts;
        var side = HuntSide(width);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        pen.Write(fonts.Heading, side, 18, 26.4f, Theme.Pale, title);
        var y = 18 + 26.4f + 5;
        foreach (var line in pen.Wrap(fonts.Body, words, Math.Min(560, width - (2 * side))))
        {
            pen.Write(fonts.Body, side, y, 21, Theme.Text, line);
            y += 21;
        }

        if (button is not { } next)
        {
            return;
        }

        using var shape = new Widgets.Buttons(tall: 36);
        ImGui.SetCursorScreenPos(pen.At(side, y + 14));
        if (Widgets.PrimaryButton($"{next.Name}##no-plots"))
        {
            next.Do();
        }
    }

    /// <summary>The line at the page's foot: how fresh the list is, and the plots it leaves out.</summary>
    private void DrawPlotsFoot(Vector2 at, float width, PlotsList list, bool beside)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, at);
        var font = plugin.Fonts.Note;
        var (left, right) = (HuntSide(width), width < 700 ? 18 : 24);
        draw.AddRectFilled(at, at + (new Vector2(width, PlotsFootTall) * scale), ImGui.GetColorU32(Theme.Surface), 12 * scale, beside ? ImDrawFlags.RoundCornersBottomLeft : ImDrawFlags.RoundCornersBottom);

        var end = width - right;
        if (!plotsWatching && list.CantBuy > 0)
        {
            var link = showUnbuyable ? "Hide" : "Show";
            end -= pen.Width(plugin.Fonts.NoteMedium, link);
            if (FootLink(pen, "unbuyable", link, end, showUnbuyable ? "Leave out the plots your characters can't enter for" : "Show the plots your characters can't enter for too"))
            {
                showUnbuyable = !showUnbuyable;
            }

            var words = width < 700 ? $"{list.CantBuy} you can't enter" : $"{list.CantBuy} {(showUnbuyable ? string.Empty : "hidden ")}{(list.CantBuy == 1 ? "plot" : "plots")} your characters can't enter";
            end = pen.Right(font, end - 8, 3, 19, Theme.Muted, words) - 18;
        }

        if (!plotsWatching && list.OverBudget > 0)
        {
            var words = width < 700 ? $"{list.OverBudget} cost too much" : $"{list.OverBudget} hidden {(list.OverBudget == 1 ? "plot needs" : "plots need")} more gil";
            var from = pen.Right(font, end, 3, 19, Theme.Muted, words);
            if (OnRow(pen.At(from, 0), pen.At(end, PlotsFootTall)))
            {
                Widgets.Tooltip("Pick another sort to see them.");
            }

            end = from - 18;
        }

        var live = plugin.Live;
        var about = $"PaissaDB {live.Status.Words.ToLowerInvariant()}{(live.IsConnected && list.Data is { } data ? $", last change {OddsFormat.Ago(DateTimeOffset.UtcNow - data.FetchedAt)}" : string.Empty)}";
        var ink = live.IsConnected ? Theme.Muted : Theme.Quiet(live.Status.Tone);
        var after = pen.Write(font, left, 3, 19, ink, pen.Fit(font, about, end - left));
        if (OnRow(at, pen.At(after, PlotsFootTall)))
        {
            Widgets.Tooltip(live.IsConnected
                ? "New plots and entry counts arrive as players see them in the game."
                : "Settings › Integrations can reconnect.");
        }
    }

    /// <summary>Draws a link in the line at the page's foot. Returns true when it's clicked.</summary>
    private bool FootLink(Lettering pen, string id, string words, float left, string tip)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var font = plugin.Fonts.NoteMedium;
        var wide = pen.Width(font, words);
        ImGui.SetCursorScreenPos(pen.At(left - 4, 1));
        var clicked = ImGui.InvisibleButton($"##foot-{id}", new Vector2(wide + 8, PlotsFootTall - 3) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"plots.{id}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        Widgets.Outline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 4 * scale);
        pen.Link(font, left, 3, 19, words, hovered);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(tip);
        }

        return clicked;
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
    /// <param name="shown">The words, when they may be a shorter way to say it.</param>
    private static void CopyAddressOnClick(ResidentialDistrict district, int ward, int plot, string? shown = null)
    {
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            CopyTip(district, ward, plot, shown);
        }

        if (ImGui.IsItemClicked())
        {
            CopyAddress(district, ward, plot);
        }
    }

    /// <summary>The same for words drawn between two places on the screen.</summary>
    private static void CopyAddressAt(Vector2 from, Vector2 to, LivePlot plot)
    {
        if (!OnRow(from, to))
        {
            return;
        }

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        CopyTip(plot.District, plot.Ward, plot.Plot);
        if (RowClick())
        {
            CopyAddress(plot.District, plot.Ward, plot.Plot);
        }
    }

    // What a click on an address does, under the whole address when it's shortened, such as "Goblet, W9 P12".
    private static void CopyTip(ResidentialDistrict district, int ward, int plot, string? shown = null)
    {
        const string Copies = "Click to copy the address.";
        var whole = HousingInfo.Address(district, ward, plot);
        Widgets.Tooltip(shown is null || shown == whole ? Copies : $"{whole}\n{Copies}");
    }

    /// <summary>Says an address in full while its short form between two places on the screen is pointed at.</summary>
    private static void AddressTip(Vector2 from, Vector2 to, ResidentialDistrict district, int ward, int plot)
    {
        if (OnRow(from, to))
        {
            Widgets.Tooltip(HousingInfo.Address(district, ward, plot));
        }
    }

    /// <summary>Says a plot's price in full while the short one between two places on the screen is pointed at.</summary>
    private static void PriceTip(Vector2 from, Vector2 to, long price)
    {
        if (OnRow(from, to))
        {
            Widgets.Tooltip(Gil.Full(price));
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
}
