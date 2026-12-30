using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The toolbar over the list of plots (Renomaly approved plots-toolbar-concept.png, 2026-12-17, and the Daylight mock-ups,
/// 2026-12-23): the lottery cycles and the watched plots as tabs, each with its count, the search, a drop-down each for the
/// districts, the size and the buyer, more filters, presets, the sort and the layout. Under it a chip for each filter in use,
/// with a small "12 of 60". What a small window has no room for moves into the menu with the other filters.
/// </summary>
internal sealed partial class MainWindow
{
    private const string MoreFiltersPopup = "##plot-more-filters";
    private const string ViewsPopup = "##plot-views";
    private const string AddWatchPopup = "##watch-add";

    // From this width on, a list of plots has columns.
    private const float PlotColumnsFrom = 640;

    // The room a small icon in the toolbar takes.
    private const float BarIconWide = 26;

    private static readonly (PlotsView View, FontAwesomeIcon Icon, string Name, string Tip)[] PlotsViews =
    [
        (PlotsView.Table, FontAwesomeIcon.Table, "Table", "The list over the page's full width. A plot's details open beside it."),
        (PlotsView.Comfortable, FontAwesomeIcon.ThLarge, "Cards", "One card per plot, as many side by side as the window fits."),
        (PlotsView.Split, FontAwesomeIcon.Columns, "Split", "The list with a plot's details always beside it. A narrower window shows the list, and a plot on a page of its own."),
    ];

    // Where the search has no room of its own, it opens over the filters while the player types.
    private bool plotSearchOpen;
    private bool plotSearchFocus;

    // The button under an empty watchlist opens the same menu as the one in the toolbar.
    private bool watchAddAsked;

    /// <summary>Where the toolbar's parts are, at 100% UI scale.</summary>
    /// <param name="Narrow">Whether the list is a narrow one.</param>
    /// <param name="OneRow">Whether everything stands on one line.</param>
    /// <param name="Tall">Its height.</param>
    /// <param name="Left">The margin at the left.</param>
    /// <param name="Right">The margin at the right.</param>
    /// <param name="Tabs">The middle of the tabs' words.</param>
    /// <param name="Filters">The middle of the filters' words.</param>
    /// <param name="Between">The room between two tabs.</param>
    /// <param name="Gap">The room between two drop-downs.</param>
    private readonly record struct BarShape(bool Narrow, bool OneRow, float Tall, float Left, float Right, float Tabs, float Filters, float Between, float Gap)
    {
        public static BarShape For(float width) => (width < PlotColumnsFrom, Theme.Display == DisplayOption.Immersive) switch
        {
            (true, _) => new(true, false, 71, 18, 18, 20.5f, 53.6f, 18, 16),
            (_, true) => new(false, false, 85, 32, 24, 24, 63.5f, 20, 22),
            _ => new(false, true, 42, 32, 24, 19, 21.5f, 16, 15),
        };
    }

    /// <summary>What the toolbar shows of the filters, as much of it as there's room for.</summary>
    /// <param name="Long">Whether a filter that isn't used says "Any size" and not only "Size".</param>
    /// <param name="Lists">How many of the districts, the size and the buyer have a drop-down here. The menu with more filters has the others.</param>
    /// <param name="SortBy">Whether "Sort by" stands before the sort.</param>
    /// <param name="Preset">Whether the picked preset is named.</param>
    private readonly record struct BarFit(bool Long, int Lists, bool SortBy, bool Preset);

    /// <summary>Draws the toolbar. Returns its height, and whether the list shows other plots than before.</summary>
    private (float Tall, bool Changed) DrawPlotsToolbar(Vector2 at, float width, PlotsList list, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var filter = plugin.Store.Data.PlotFilter;
        var bar = BarShape.For(width);
        var searched = plotSearchText;
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(13 * scale, ((28 * scale) - ImGui.GetTextLineHeight()) / 2));

        // The worlds stand beside the tabs in a small window, and with the filters in a larger one.
        var world = !plotsWatching && plugin.Configuration.WatchedWorlds.Count > 1 ? list.World : null;
        var worldWide = world is null ? 0 : Widgets.PlainComboWidth(world) / scale;
        var pill = bar.Narrow || bar.OneRow ? 0 : 218;
        var room = width - bar.Left - bar.Right - (pill > 0 ? pill + 20 : 0) - (bar.Narrow && world is not null ? worldWide + bar.Gap : 0);
        var changed = DrawPlotsTabs(at, bar, room, filter, list, now, out var after);
        if (pill > 0)
        {
            ImGui.SetCursorScreenPos(at + (new Vector2(width - bar.Right - pill, bar.Tabs - 11) * scale));
            DrawPlotSearch(pill);
        }

        if (bar.Narrow && world is not null)
        {
            ImGui.SetCursorScreenPos(at + (new Vector2(width - bar.Right - worldWide, bar.Tabs - 14) * scale));
            changed |= WorldCombo(world);
        }

        var from = bar.OneRow ? after + 16 : bar.Left;
        if (plotSearchOpen && pill == 0)
        {
            ImGui.SetCursorScreenPos(at + (new Vector2(from, bar.Filters - 14) * scale));
            if (plotSearchFocus)
            {
                ImGui.SetKeyboardFocusHere();
                plotSearchFocus = false;
            }

            DrawPlotSearch(width - bar.Right - from);
            plotSearchOpen = !ImGui.IsItemDeactivated();
        }
        else if (plotsWatching)
        {
            DrawWatchBar(at, bar, from, width, now);
        }
        else
        {
            changed |= DrawPlotFilters(at, bar, from, width, bar.Narrow ? null : world, filter);
        }

        var tall = bar.Tall + DrawPlotChips(at + new Vector2(0, bar.Tall * scale), width, bar, filter, list, now, ref changed);
        return (tall, changed || searched != plotSearchText);
    }

    /// <summary>The lottery cycles and the watched plots as tabs, each with its count.</summary>
    private bool DrawPlotsTabs(Vector2 at, BarShape bar, float room, PlotFilter filter, PlotsList list, DateTimeOffset now, out float after)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var results = plugin.Store.Clock.CycleAt(now).PhaseAt(now) == LotteryPhase.Results;
        PlotCycle[] cycles = [PlotCycle.This, PlotCycle.Next, PlotCycle.All];
        List<string?> counts = [.. cycles.Select(Count), Figure(plugin.Store.Watchlist.All.Count)];
        string[] tips =
        [
            results ? "The plots being drawn now" : "Plots taking entries now, plots expected to that nobody has checked yet, and unconfirmed plots that may still be open",
            results ? "Plots that join the lottery when entries open again" : "Plots you can only enter when entries open again",
            "Every listed plot, including ones not open to buy",
            "The plots with a star, also while they aren't for sale",
        ];
        IReadOnlyList<string> labels = ["This cycle", bar.OneRow ? "Next" : "Next cycle", "All", "Watching"];
        if (Widgets.TabsWidth(labels, bar.Between, counts) / scale > room)
        {
            labels = ["This cycle", "Next", "All", "Watching"];
        }

        if (Widgets.TabsWidth(labels, bar.Between, counts) / scale > room)
        {
            counts = [null, null, null, null];
        }

        var open = plotsWatching ? 3 : Array.IndexOf(cycles, filter.Cycle);
        after = bar.Left + (Widgets.TabsWidth(labels, bar.Between, counts) / scale);
        ImGui.SetCursorScreenPos(at + (new Vector2(bar.Left, bar.Tabs - 14.2f) * scale));
        if (!Widgets.UnderlineTabs("plots", labels, ref open, counts, between: bar.Between, tips: tips))
        {
            return false;
        }

        plotsWatching = open == 3;
        if (!plotsWatching)
        {
            filter.Cycle = cycles[open];
            plugin.Store.Save();
        }

        return true;

        // Of the plots that match the other filters. Under All it would only be the largest number.
        string? Count(PlotCycle cycle)
        {
            if (cycle == PlotCycle.All)
            {
                return null;
            }

            var probe = filter.Clone();
            probe.Cycle = cycle;
            return Figure(list.Data?.Plots.Count(p => probe.MatchesBrowse(p, plugin.Store.Clock, now) && (plotsWatching || list.Search.Matches(p))) ?? 0);
        }
    }

    private void DrawPlotSearch(float wide)
    {
        ImGui.SetNextItemWidth(wide * ImGuiHelpers.GlobalScale);
        Widgets.SearchField("##plot-search", "Ward, plot or a word", ref plotSearchText, 40);
#if TEST_COMMANDS
        var entered = false;
        Qa.TestHook.Text("plots.search", ref plotSearchText, ref entered, 40);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("A ward or plot number, like 11, \"11 26\" or W11 P26. Add a district name to narrow it, like Goblet 11.");
        }
    }

    /// <summary>The filters, the presets, the layout and the sort. Returns true when the list shows other plots than before.</summary>
    private bool DrawPlotFilters(Vector2 at, BarShape bar, float from, float width, string? world, PlotFilter filter)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var presets = PlotPresets.All(plugin.Store.Data.Budgets, plugin.Store.Data.PlotPresets);
        var preset = ActivePreset(filter, presets);
        var edited = preset is not null && !preset.Filter.SameAs(filter);
        var brief = Opportunities.SortBrief(filter.Sort);
        const string SortBy = "Sort by";
        var pill = !bar.Narrow && !bar.OneRow;
        var icons = pill ? 3 : 4;
        var named = preset is null ? string.Empty : Widgets.Fit(preset.Name, 150 * scale);

        // As it's drawn when there's room, then shorter and shorter.
        BarFit[] fits = bar.Narrow
            ? [new(false, 3, false, false), new(false, 2, false, false), new(false, 1, false, false), new(false, 0, false, false)]
            :
            [
                new(true, 3, true, true), new(true, 3, true, false), new(true, 3, false, false), bar.OneRow ? new(true, 2, false, false) : new(false, 3, false, false),
                new(false, 2, false, false), new(false, 1, false, false), new(false, 0, false, false),
            ];
        var room = width - bar.Right - from;
        var fit = fits.FirstOrDefault(f => Needs(f) <= room && (preset is not null || !f.Preset), fits[^1]);
        var sortWide = Wide(brief);
        var x = bar.OneRow ? width - bar.Right - Needs(fit) + bar.Gap : from;
        var changed = false;
        if (bar.OneRow)
        {
            Icons();
            x += 6;
        }

        if (world is not null)
        {
            Place(x);
            changed |= WorldCombo(world);
            x += Wide(world) + bar.Gap;
        }

        for (var i = 0; i < fit.Lists; i++)
        {
            Place(x);
            changed |= FilterCombo(i, FilterWords(i, filter, fit.Long), filter);
            x += Wide(FilterWords(i, filter, fit.Long)) + bar.Gap;
        }

        if (!bar.OneRow)
        {
            x += 10 - bar.Gap;
            Icons();
        }

        var end = width - bar.Right - sortWide;
        if (fit.SortBy)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            pen.Right(plugin.Fonts.Body, end - 7, bar.Filters - 10.5f, 21, Theme.Muted, SortBy);
        }

        Place(end);
        changed |= SortCombo(filter, brief);
        if (changed)
        {
            plugin.Store.Save();
        }

        return changed;

        void Place(float left) => ImGui.SetCursorScreenPos(at + (new Vector2(left, bar.Filters - 14) * scale));

        float Wide(string words) => Widgets.PlainComboWidth(words) / scale;

        float Needs(BarFit f) =>
            (world is null ? 0 : Wide(world) + bar.Gap)
            + Enumerable.Range(0, f.Lists).Sum(i => Wide(FilterWords(i, filter, f.Long)) + bar.Gap)
            + (icons * BarIconWide) + (f.Preset && preset is not null ? Wide(named) + 6 - BarIconWide + (edited ? 50 : 0) : 0)
            + bar.Gap + (f.SortBy ? 7 + (ImGui.CalcTextSize(SortBy).X / scale) : 0) + Wide(brief);

        void Icons()
        {
            if (!pill)
            {
                if (BarIcon("plots.find", FontAwesomeIcon.Search, "Search by ward, plot or district", plotSearchText.Length > 0))
                {
                    (plotSearchOpen, plotSearchFocus) = (true, true);
                }
            }

            // The filters without a drop-down of their own.
            var hidden = Enumerable.Range(fit.Lists, 3 - fit.Lists).ToList();
            var set = filter.ExtraFilterCount + hidden.Count(i => Narrows(i, filter));
            if (BarIcon("plots.filters", FontAwesomeIcon.SlidersH, set > 0 ? $"More filters: {set} in use" : "More filters", set > 0))
            {
                ImGui.OpenPopup(MoreFiltersPopup);
            }

            Under();
            changed |= DrawMoreFiltersPopup(filter, hidden);

            var alerts = preset is { Kind: PresetKind.Saved, Alert: true } && plugin.Configuration.SavedSearchAlerts;
            var about = preset is null ? "Presets: ready-made filters, filters from your goals, and your own saved ones"
                : edited ? $"Preset \"{preset.Name}\", changed since you picked it. Open to save the changes or go back to it."
                : alerts ? $"Preset \"{preset.Name}\". New plots that match it alert you."
                : $"Preset \"{preset.Name}\".";
            if (fit.Preset && preset is not null)
            {
                x += 6;
                Place(x);
                var opened = Widgets.PlainMenu("##plots-presets", named, ImGui.IsPopupOpen(PresetsPopup));
#if TEST_COMMANDS
                Qa.TestHook.Press("plots.presets", ref opened, named);
#endif
                if (opened)
                {
                    ImGui.OpenPopup(PresetsPopup);
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.RowTooltip(about);
                }

                x += Wide(named);
                if (edited)
                {
                    x = new Lettering(ImGui.GetWindowDrawList(), at).Write(plugin.Fonts.Note, x + 6, bar.Filters - 10, 21, Theme.Muted, "edited");
                }

                x += 2;
            }
            else if (BarIcon("plots.presets", FontAwesomeIcon.Bookmark, about, preset is not null))
            {
                ImGui.OpenPopup(PresetsPopup);
            }

            Under();
            changed |= DrawPresetsPopup(filter, presets, preset, edited);

            var view = PlotsViews.First(v => v.View == CurrentPlotsView);
            if (BarIcon("plots.view", view.Icon, $"Layout: {view.Name.ToLowerInvariant()}", false))
            {
                ImGui.OpenPopup(ViewsPopup);
            }

            Under();
            DrawViewsPopup();
        }

        // Where the menu of the icon just drawn opens.
        void Under() => ImGui.SetNextWindowPos(new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + (2 * scale)), ImGuiCond.Appearing);

        bool BarIcon(string id, FontAwesomeIcon icon, string tip, bool on)
        {
            var clicked = DrawBarIcon(id, icon, at + (new Vector2(x + (BarIconWide / 2), bar.Filters) * scale), tip, on);
            x += BarIconWide;
            return clicked;
        }
    }

    /// <summary>Draws one of the toolbar's small icons around a point. Returns true when it's clicked.</summary>
    /// <param name="id">What DalamudQA calls it.</param>
    /// <param name="icon">The icon.</param>
    /// <param name="middle">Its middle on the screen.</param>
    /// <param name="tip">What pointing at it says.</param>
    /// <param name="on">Whether what it opens is in use.</param>
    private static bool DrawBarIcon(string id, FontAwesomeIcon icon, Vector2 middle, string tip, bool on)
    {
        var side = new Vector2(BarIconWide * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorScreenPos(middle - (side / 2));
        var clicked = ImGui.InvisibleButton($"##{id}", side);
#if TEST_COMMANDS
        Qa.TestHook.Press(id, ref clicked, on ? "on" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        Widgets.DrawIcon(icon, middle, 14 * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(on || hovered ? Theme.Text : Theme.Muted));
        Widgets.Outline(middle - (side / 2), middle + (side / 2), side.X / 2);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.RowTooltip(tip);
        }

        return clicked;
    }

    private bool WorldCombo(string world)
    {
        using var combo = Widgets.PlainCombo("##plots-world", world, ImGuiComboFlags.HeightLarge);
#if QA_BUILD
        Qa.QaProbe.MarkItem("plots.world");
#endif
        if (!combo)
        {
            return false;
        }

        var changed = false;
        foreach (var other in plugin.Configuration.WatchedWorlds)
        {
            if (ImGui.Selectable(other, other == world) && other != world)
            {
                plugin.Configuration.PlotsWorld = other;
                plugin.SaveConfiguration();
                changed = true;
            }
        }

        return changed;
    }

    // The filters with a drop-down of their own: the districts, the size and the buyer.
    private static bool Narrows(int which, PlotFilter filter) => which switch
    {
        0 => PlotFilterText.NarrowsDistricts(filter),
        1 => PlotFilterText.NarrowsSizes(filter),
        _ => filter.Buyer != BuyerFilter.Any,
    };

    private static string FilterWords(int which, PlotFilter filter, bool inFull) => (which, Narrows(which, filter)) switch
    {
        (0, false) when !inFull => "District",
        (1, false) when !inFull => "Size",
        (_, false) when !inFull => "Buyer",
        (0, _) => PlotFilterText.Districts(filter, names: inFull),
        (1, _) => PlotFilterText.Sizes(filter),
        _ => PlotFilterText.Buyer(filter.Buyer),
    };

    private static bool FilterCombo(int which, string words, PlotFilter filter)
    {
        var name = which switch { 0 => "districts", 1 => "size", _ => "buyer" };
        if (which < 2)
        {
            // Tick lists get a fixed width: their header right-aligns All and Clear, and an auto-sizing popup would grow
            // from that every frame until it reached the screen edge (Renomaly's report on 0.1.0.528).
            var wide = 230 * ImGuiHelpers.GlobalScale;
            ImGui.SetNextWindowSizeConstraints(new Vector2(wide, 0), new Vector2(wide, float.MaxValue));
        }

        using var combo = Widgets.PlainCombo($"##filter-{name}", words, ImGuiComboFlags.HeightLarge);
#if QA_BUILD
        Qa.QaProbe.MarkItem($"plots.{name}", Narrows(which, filter) ? words : null);
#endif
        if (!combo && ImGui.IsItemHovered())
        {
            Widgets.RowTooltip(which switch { 0 => "Districts", 1 => "Size", _ => "Buyer: plots open to personal buyers or to Free Companies" });
        }

        return combo && FilterChoices(which, filter);
    }

    // What there is to choose, in a drop-down of its own or in the menu with more filters. Returns true when it changed.
    private static bool FilterChoices(int which, PlotFilter filter) => which switch
    {
        0 => DistrictChoices(filter),
        1 => SizeChoices(filter),
        _ => BuyerChoices(filter),
    };

    /// <summary>"3 of 5 ticked" on the left, All and Clear on the right, at the top of a multi-select list.</summary>
    private static int MultiSelectHeader(string id, int ticked, int total, string every)
    {
        var action = 0;
        ImGui.TextColored(Theme.Faint, ticked == 0 || ticked == total ? every : $"{ticked} of {total} ticked");
        var gap = 12 * ImGuiHelpers.GlobalScale;
        var linkWidth = Widgets.LinkWidth("All") + gap + Widgets.LinkWidth("Clear");
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - linkWidth));
        using (ImRaii.PushId(id))
        {
            if (Widgets.LinkText("All"))
            {
                action = 1;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Tick every one. Same as ticking none: nothing is hidden.");
            }

            ImGui.SameLine(0, gap);
            if (Widgets.LinkText("Clear"))
            {
                action = 2;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Untick them all.");
            }
        }

        Widgets.Divider();
        return action;
    }

    /// <summary>A checkbox row that's bright when ticked and grey when not.</summary>
    private static bool MultiSelectRow(string label, ref bool on)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted, !on))
        {
            return Widgets.Checkbox(label, ref on);
        }
    }

    private static bool DistrictChoices(PlotFilter filter)
    {
        var changed = false;
        var all = Enum.GetValues<ResidentialDistrict>();
        switch (MultiSelectHeader("districts", all.Count(filter.Districts.Contains), all.Length, "Showing every district"))
        {
            case 1:
                filter.Districts = [.. all];
                changed = true;
                break;
            case 2 when filter.Districts.Count > 0:
                filter.Districts = [];
                changed = true;
                break;
        }

        // Several can be ticked, so the list stays open while picking.
        foreach (var district in all)
        {
            var on = filter.Districts.Contains(district);
            if (MultiSelectRow($"{PlotFilterText.ShortName(district)}##filter-d-{district}", ref on))
            {
                // A new list each time: a goal's or preset's filter may share its list.
                filter.Districts = on ? [.. filter.Districts, district] : filter.Districts.Where(d => d != district).ToList();
                changed = true;
            }
        }

        return changed;
    }

    private static bool SizeChoices(PlotFilter filter)
    {
        var changed = false;
        var all = Enum.GetValues<PlotSize>();
        switch (MultiSelectHeader("sizes", all.Count(filter.Sizes.Contains), all.Length, "Showing every size"))
        {
            case 1:
                filter.Sizes = [.. all];
                changed = true;
                break;
            case 2 when filter.Sizes.Count > 0:
                filter.Sizes = [];
                changed = true;
                break;
        }

        // Several can be ticked, like districts (Renomaly, 2026-12-13).
        foreach (var size in all)
        {
            var on = filter.Sizes.Contains(size);
            if (MultiSelectRow($"{size}##filter-s-{size}", ref on))
            {
                filter.Sizes = on ? [.. filter.Sizes, size] : filter.Sizes.Where(s => s != size).ToList();
                changed = true;
            }
        }

        return changed;
    }

    private static bool BuyerChoices(PlotFilter filter)
    {
        var changed = false;
        foreach (var buyer in Enum.GetValues<BuyerFilter>())
        {
            if (ImGui.Selectable($"{PlotFilterText.Buyer(buyer)}##filter-b-{buyer}", filter.Buyer == buyer) && filter.Buyer != buyer)
            {
                filter.Buyer = buyer;
                changed = true;
            }
        }

        return changed;
    }

    private static bool SortCombo(PlotFilter filter, string words)
    {
        using var combo = Widgets.PlainCombo("##filter-sort", words, ImGuiComboFlags.HeightLargest);
#if QA_BUILD
        Qa.QaProbe.MarkItem("plots.sort", Opportunities.SortName(filter.Sort));
#endif
        if (!combo)
        {
            if (ImGui.IsItemHovered())
            {
                Widgets.RowTooltip($"Sorted by {LowerFirst(Opportunities.SortName(filter.Sort))}\n{Opportunities.SortHelp(filter.Sort)}");
            }

            return false;
        }

        var changed = false;
        foreach (var sort in Enum.GetValues<PlotSort>())
        {
            if (ImGui.Selectable(Opportunities.SortName(sort), filter.Sort == sort) && filter.Sort != sort)
            {
                filter.Sort = sort;
                changed = true;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(Opportunities.SortHelp(sort));
            }
        }

        return changed;

        static string LowerFirst(string words) => char.ToLowerInvariant(words[0]) + words[1..];
    }

    private void DrawViewsPopup()
    {
        using var popup = Widgets.Popup(ViewsPopup);
        if (!popup)
        {
            return;
        }

        foreach (var (view, _, name, tip) in PlotsViews)
        {
            if (ImGui.MenuItem(name, string.Empty, view == CurrentPlotsView) && view != CurrentPlotsView)
            {
                plugin.Configuration.PlotsView = view;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tip);
            }
        }
    }

    /// <summary>The filters without a drop-down of their own: the highest price, the most entries, unconfirmed plots, and those there was no room for.</summary>
    private static bool DrawMoreFiltersPopup(PlotFilter filter, IReadOnlyList<int> hidden)
    {
        if (hidden.Count > 0)
        {
            // Wide enough for the tick lists, which would grow with a menu that takes its width from them.
            var wide = 300 * ImGuiHelpers.GlobalScale;
            ImGui.SetNextWindowSizeConstraints(new Vector2(wide, 0), new Vector2(wide, float.MaxValue));
        }

        using var popup = Widgets.Popup(MoreFiltersPopup);
        if (!popup)
        {
            return false;
        }

        var changed = false;
        foreach (var which in hidden)
        {
            Widgets.GroupName(which switch { 0 => "Districts", 1 => "Size", _ => "Buyer" });
            changed |= FilterChoices(which, filter);
            ImGuiHelpers.ScaledDummy(4f);
        }

        Widgets.GroupName("More filters");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Max price");
        ImGui.SameLine();
        var maxPrice = filter.MaxPrice;
        if (Widgets.GilInput("gil##maxprice", ref maxPrice, 130 * ImGuiHelpers.GlobalScale))
        {
            filter.MaxPrice = maxPrice;
            changed = true;
        }

        ImGui.TextColored(Theme.Faint, "0 = any price. Applies as you type.");

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Fewer than");
        ImGui.SameLine();
        var fewer = filter.FewerThan;
        if (Widgets.NumberBox("##plot-fewer-than", ref fewer, 0, 9_999, "any"))
        {
            filter.FewerThan = fewer;
            changed = true;
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, "entries");
        ImGui.TextColored(Theme.Faint, "Plots without a count yet aren't listed then.");

        // Plots last seen in an earlier lottery may have been won, but may be taking entries, so they show unless hidden.
        // They always show under All.
        var hide = filter.HideUnconfirmed;
        if (Widgets.Checkbox("Hide unconfirmed plots##plot-unconfirmed", ref hide))
        {
            filter.HideUnconfirmed = hide;
            changed = true;
        }

        ImGui.TextColored(Theme.Faint, "Unconfirmed plots still show under All.");
        return changed;
    }

    /// <summary>
    /// While something narrows the list: how many plots are left, then a chip per filter (× removes it) and Clear all. The
    /// cycle and the sort aren't filters here: they have their own controls. Returns its height.
    /// </summary>
    private float DrawPlotChips(Vector2 at, float width, BarShape bar, PlotFilter filter, PlotsList list, DateTimeOffset now, ref bool changed)
    {
        // The filters are for the plots for sale. The search is for the watched ones too.
        var chips = plotsWatching ? [.. PlotFilterText.Chips(new PlotFilter(), plotSearchText)] : PlotFilterText.Chips(filter, plotSearchText);
        if (chips.Count == 0)
        {
            return 0;
        }

        var scale = ImGuiHelpers.GlobalScale;
        const float Line = 32;
        const string ClearAll = "Clear all";
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(12 * scale, ((26 * scale) - ImGui.GetTextLineHeight()) / 2));
        var cycleOnly = new PlotFilter { Cycle = filter.Cycle, HideUnconfirmed = filter.HideUnconfirmed };
        var total = plotsWatching ? plugin.Store.Watchlist.All.Count : list.Data?.Plots.Count(p => cycleOnly.MatchesBrowse(p, plugin.Store.Clock, now)) ?? 0;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var end = width - bar.Right;
        var y = bar.OneRow ? 0f : -1;
        var x = pen.Write(plugin.Fonts.Note, bar.Left, y, 26, Theme.Muted, string.Create(CultureInfo.InvariantCulture, $"{list.Rows.Count:N0} of {total:N0}")) + 12;
        foreach (var chip in chips)
        {
            var wide = Widgets.RemovableChipWidth(chip.Label, chip.Value) / scale;
            if (x > bar.Left && x + wide > end)
            {
                (x, y) = (bar.Left, y + Line);
            }

            ImGui.SetCursorScreenPos(pen.At(x, y));
            if (Widgets.RemovableChip($"##chip-{chip.Kind}", chip.Label, chip.Value, chip.Kind == FilterChipKind.Search ? "Clear the search" : "Remove this filter"))
            {
                if (chip.Kind == FilterChipKind.Search)
                {
                    plotSearchText = string.Empty;
                }
                else
                {
                    PlotFilterText.Remove(filter, chip.Kind);
                    plugin.Store.Save();
                }

                changed = true;
            }

            x += wide + 6;
        }

        if (chips.Count > 1 || chips[0].Kind != FilterChipKind.Search)
        {
            if (x + (Widgets.LinkWidth(ClearAll) / scale) > end)
            {
                (x, y) = (bar.Left, y + Line);
            }

            ImGui.SetCursorScreenPos(pen.At(x + 4, y) + new Vector2(0, ((26 * scale) - ImGui.GetTextLineHeight()) / 2));
            if (Widgets.LinkText(ClearAll, "Remove every filter. The lottery cycle and the sort stay."))
            {
                PlotFilterText.ClearAll(filter);
                plotSearchText = string.Empty;
                RememberPreset(null);
                plugin.Store.Save();
                changed = true;
            }
        }

        return y + Line + 1;
    }
}
