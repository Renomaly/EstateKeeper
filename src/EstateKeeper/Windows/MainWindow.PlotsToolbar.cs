using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The Browse toolbar (Renomaly approved plots-toolbar-concept.png, 2026-12-17). Row 1: the lottery cycle switch
/// (This cycle / Next cycle / All, with counts) and the Table / Cards / Split icons. Row 2: Districts, Size, Buyer type
/// and Sort by dropdowns with no labels above them. Row 3: the ward or plot search, More filters and Presets. Row 4:
/// removable chips with Clear all, only once anything is filtered. Nothing filtered shows no count (the cycle switch has
/// it); filtered shows a small "12 of 60" on the search row (Renomaly, 2026-12-17).
/// It sits above the results and doesn't scroll with them.
/// </summary>
internal sealed partial class MainWindow
{
    private const string MoreFiltersPopup = "##plot-more-filters";
    private const string PresetsPopup = "##plot-presets";

    private string presetName = string.Empty;
    private bool presetAlert = true;


    /// <summary>
    /// "Show them" on a saved search alert: picks the saved preset on Browse, on the world of the first new plot. When
    /// the preset's cycle wouldn't show that plot, the cycle switches to the one that does (the button then says edited).
    /// </summary>
    internal void ShowSavedSearch(string name, IReadOnlyList<LivePlot> plots)
    {
        var preset = plugin.Store.Data.PlotPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        var filter = plugin.Store.Data.PlotFilter;
        if (preset is not null)
        {
            preset.Kind = PresetKind.Saved;
            filter.CopyFrom(preset.Filter);
            RememberPreset(preset);
        }

        plotSearchText = string.Empty;
        if (plots.Count > 0)
        {
            var first = plots[0];
            plugin.Configuration.PlotsWorld = first.World;
            var now = DateTimeOffset.UtcNow;
            if (!filter.MatchesBrowse(first, plugin.Store.Clock, now))
            {
                foreach (var cycle in new[] { PlotCycle.This, PlotCycle.Next, PlotCycle.All })
                {
                    filter.Cycle = cycle;
                    if (filter.MatchesBrowse(first, plugin.Store.Clock, now))
                    {
                        break;
                    }
                }
            }

            plugin.SaveConfiguration();
        }

        plugin.Store.Save();
        Navigate(NavTarget.Open(MainTab.Plots));
    }

    /// <summary>Draws the toolbar. Returns true when a filter or the sort changed.</summary>
    private bool DrawPlotsToolbar(PlotFilter filter, PlotSearch search, int shownCount, LiveWorld? data, DateTimeOffset now)
    {
        var changed = false;
        AutoCard("##plots-toolbar", Theme.Surface, () =>
        {
            var width = ImGui.GetContentRegionAvail().X;
            DrawCycleAndViewRow(filter, search, data, now, width, ref changed);
            ToolbarRule(width);
            changed |= DrawFilterDropdowns(filter, width);
            ImGuiHelpers.ScaledDummy(1f);
            changed |= DrawSearchRow(filter, width, FilteredCount(filter, shownCount, data, now), PlotsHover(data, now));
            if (PlotFilterText.Chips(filter, plotSearchText).Count > 0)
            {
                ImGuiHelpers.ScaledDummy(1f);
                DrawActiveFiltersRow(filter, width, ref changed);
            }
        }, 130 * ImGuiHelpers.GlobalScale);

        return changed;
    }

    /// <summary>A thin line between what's being browsed and the filters.</summary>
    private static void ToolbarRule(float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, 7 * scale));
        var y = pos.Y + (3 * scale);
        ImGui.GetWindowDrawList().AddLine(new Vector2(pos.X, y), new Vector2(pos.X + width, y), ImGui.GetColorU32(Theme.Border));
    }

    /// <summary>Row 1: the cycle switch on the left, the view icons on the right.</summary>
    private void DrawCycleAndViewRow(PlotFilter filter, PlotSearch search, LiveWorld? data, DateTimeOffset now, float width, ref bool changed)
    {
        // Cycles (Renomaly's approved concept, 2026-12-12, as a joined switch from 2026-12-17), each with its count.
        var lottery = plugin.Store.Clock.CycleAt(now);
        var results = lottery.PhaseAt(now) == LotteryPhase.Results;
        var cycles = new (PlotCycle Cycle, string Label, string Short, string Tip)[]
        {
            (PlotCycle.This, "This cycle", "This cycle", results ? "The plots being drawn now." : "Plots taking entries now, plots expected to that nobody has scanned yet, and unconfirmed plots that may still be open."),
            (PlotCycle.Next, "Next cycle", "Next", results ? "Plots that join the lottery when entries reopen." : "Plots you can only enter when entries reopen."),
            (PlotCycle.All, "All", "All", "Every listed plot, including ones not open to buy."),
        };
        var counts = cycles.Select(c =>
        {
            var probe = filter.Clone();
            probe.Cycle = c.Cycle;
            var count = data?.Plots.Count(p => probe.MatchesBrowse(p, plugin.Store.Clock, now) && search.Matches(p)) ?? 0;
            return count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }).ToList();

        var views = new (PlotsView View, FontAwesomeIcon Icon, string Tip)[]
        {
            (PlotsView.Table, FontAwesomeIcon.Table, "Table: the most plots at a glance."),
            (PlotsView.Comfortable, FontAwesomeIcon.ThLarge, "Cards: one card per plot, as many columns as the window fits."),
            (PlotsView.Split, FontAwesomeIcon.Columns, "Split: the plot list with the selected plot's details beside it. Needs a wider window; narrower ones show the table."),
        };
        var viewSegments = views.Select(v => new Widgets.Segment(v.Icon.ToIconString(), Tip: v.Tip, Icon: true)).ToList();
        var viewWidth = Widgets.SegmentSwitchWidth(viewSegments);
        var gap = ImGui.GetStyle().ItemSpacing.X * 2;

        List<Widgets.Segment> CycleSegments(bool shortLabels) =>
            cycles.Select((c, i) => new Widgets.Segment(shortLabels ? c.Short : c.Label, counts[i], c.Tip)).ToList();

        var cycleSegments = CycleSegments(false);
        if (Widgets.SegmentSwitchWidth(cycleSegments) + gap + viewWidth > width)
        {
            cycleSegments = CycleSegments(true);
        }

        var selected = Array.FindIndex(cycles, c => c.Cycle == filter.Cycle);
        var left = ImGui.GetCursorPosX();
        if (Widgets.SegmentSwitch("plots-cycle", cycleSegments, ref selected))
        {
            filter.Cycle = cycles[selected].Cycle;
            changed = true;
        }

        // The view icons go right, or under the cycles when even the short labels leave no room.
        if (Widgets.SegmentSwitchWidth(cycleSegments) + gap + viewWidth <= width)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(left + width - viewWidth);
        }

        var view = Array.FindIndex(views, v => v.View == CurrentPlotsView);
        if (Widgets.SegmentSwitch("plots-view", viewSegments, ref view))
        {
            plugin.Configuration.PlotsView = views[view].View;
            plugin.SaveConfiguration();
        }
    }

    /// <summary>Row 2: four dropdowns side by side, or two by two when the window is narrow. Sort by gets a little more room.</summary>
    private static bool DrawFilterDropdowns(PlotFilter filter, float width)
    {
        var changed = false;
        var scale = ImGuiHelpers.GlobalScale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var sortNeeds = ImGui.CalcTextSize(Opportunities.SortName(filter.Sort)).X + ImGui.GetFrameHeight() + (ImGui.GetStyle().FramePadding.X * 4) + SortIconWidth();
        const float SortShare = 1.4f;
        var unit = (width - (spacing * 3)) / (3 + SortShare);
        var four = unit >= 105 * scale && unit * SortShare >= sortNeeds;
        var cellWidths = four
            ? new[] { unit, unit, unit, unit * SortShare }
            : Enumerable.Repeat((width - spacing) / 2, 4).ToArray();

        var cells = new Func<float, bool>[]
        {
            w => DistrictsCombo(filter, w),
            w => SizeCombo(filter, w),
            w => BuyerCombo(filter, w),
            w => SortCombo(filter, w),
        };
        for (var i = 0; i < cells.Length; i++)
        {
            if (i > 0 && (four || i % 2 == 1))
            {
                ImGui.SameLine();
            }

            changed |= cells[i](cellWidths[i]);
        }

        return changed;
    }

    private static float SortIconWidth()
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            return ImGui.CalcTextSize(FontAwesomeIcon.Sort.ToIconString()).X;
        }
    }

    /// <summary>
    /// Opens a toolbar dropdown: purple outline while it narrows the list, an optional icon inside on the left, and the
    /// control's name in the hover (the labels above the dropdowns are gone). Call ImGui.EndCombo when it returns true.
    /// </summary>
    private static bool BeginFilterCombo(string id, string preview, float width, bool narrowed, string tip, FontAwesomeIcon? icon = null, bool fixedWidth = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var padding = ImGui.GetStyle().FramePadding;
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var iconWidth = icon is null ? 0 : SortIconWidth();
        var vars = 0;
        if (icon is not null)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2((padding.X * 2) + iconWidth, padding.Y));
            vars++;
        }

        if (narrowed)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, Math.Max(1f, scale));
            ImGui.PushStyleColor(ImGuiCol.Border, Theme.WithAlpha(Theme.Accent, 0.7f));
            vars++;
        }

        // Tick lists get a fixed width: their header right-aligns All · Clear, and an auto-sizing popup would grow from
        // that every frame until it reached the screen edge (Renomaly's report on 0.1.0.528).
        if (fixedWidth)
        {
            var popupWidth = Math.Max(width, 230 * scale);
            ImGui.SetNextWindowSizeConstraints(new Vector2(popupWidth, 0), new Vector2(popupWidth, float.MaxValue));
        }

        ImGui.SetNextItemWidth(width);
        var open = ImGui.BeginCombo(id, preview, ImGuiComboFlags.HeightLarge);
        if (narrowed)
        {
            ImGui.PopStyleColor();
        }

        ImGui.PopStyleVar(vars);
        if (!open && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }

        if (icon is { } glyph)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var text = glyph.ToIconString();
                var height = ImGui.CalcTextSize(text).Y;
                draw.AddText(new Vector2(pos.X + padding.X, pos.Y + ((ImGui.GetFrameHeight() - height) / 2)), ImGui.GetColorU32(Theme.Muted), text);
            }
        }

        return open;
    }

    /// <summary>"3 of 5 ticked" on the left and All · Clear on the right, at the top of a multi-select list.</summary>
    private static int MultiSelectHeader(string id, int ticked, int total, string every)
    {
        var action = 0;
        ImGui.TextColored(Theme.Faint, ticked == 0 || ticked == total ? every : $"{ticked} of {total} ticked");
        var linkWidth = ImGui.CalcTextSize("All · Clear").X;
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

            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Faint, " · ");
            ImGui.SameLine(0, 0);
            if (Widgets.LinkText("Clear"))
            {
                action = 2;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Untick them all.");
            }
        }

        ImGui.Separator();
        return action;
    }

    /// <summary>A checkbox row that's bright when ticked and grey when not.</summary>
    private static bool MultiSelectRow(string label, ref bool on)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted, !on))
        {
            return ImGui.Checkbox(label, ref on);
        }
    }

    private static bool DistrictsCombo(PlotFilter filter, float width)
    {
        // Two names only when they fit; otherwise "2 districts".
        var preview = PlotFilterText.Districts(filter);
        var room = width - ImGui.GetFrameHeight() - (ImGui.GetStyle().FramePadding.X * 2);
        if (ImGui.CalcTextSize(preview).X > room)
        {
            preview = PlotFilterText.Districts(filter, names: false);
        }

        if (!BeginFilterCombo("##filter-districts", preview, width, PlotFilterText.NarrowsDistricts(filter), "Districts", fixedWidth: true))
        {
            return false;
        }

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

        ImGui.EndCombo();
        return changed;
    }

    private static bool SizeCombo(PlotFilter filter, float width)
    {
        if (!BeginFilterCombo("##filter-size", PlotFilterText.Sizes(filter), width, PlotFilterText.NarrowsSizes(filter), "Size", fixedWidth: true))
        {
            return false;
        }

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

        ImGui.EndCombo();
        return changed;
    }

    private static bool BuyerCombo(PlotFilter filter, float width)
    {
        if (!BeginFilterCombo("##filter-buyer", PlotFilterText.Buyer(filter.Buyer), width, filter.Buyer != BuyerFilter.Any, "Buyer type: plots open to personal buyers or to free companies."))
        {
            return false;
        }

        var changed = false;
        foreach (var buyer in Enum.GetValues<BuyerFilter>())
        {
            if (ImGui.Selectable($"{PlotFilterText.Buyer(buyer)}##filter-b-{buyer}", filter.Buyer == buyer) && filter.Buyer != buyer)
            {
                filter.Buyer = buyer;
                changed = true;
            }
        }

        ImGui.EndCombo();
        return changed;
    }

    private static bool SortCombo(PlotFilter filter, float width)
    {
        if (!BeginFilterCombo("##filter-sort", Opportunities.SortName(filter.Sort), width, false, "Sort by: " + Opportunities.SortHelp(filter.Sort), FontAwesomeIcon.Sort))
        {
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

        ImGui.EndCombo();
        return changed;
    }

    /// <summary>
    /// The preset the Presets button names: the one last picked or saved (kept in the settings, so a reload doesn't
    /// forget it, QA on PR 54), else one the filters match exactly. "· edited" shows when the filters differ from it.
    /// </summary>
    private PlotPreset? ActivePreset(PlotFilter filter, IReadOnlyList<PlotPreset> all)
    {
        if (plugin.Configuration.PlotsPresetName is { } name)
        {
            var picked = all.FirstOrDefault(p => p.Kind == plugin.Configuration.PlotsPresetKind && string.Equals(p.Name, name, StringComparison.Ordinal));
            if (picked is not null)
            {
                return picked;
            }

            RememberPreset(null);
        }

        return filter.HasFilters ? PlotPresets.Matching(filter, all) : null;
    }

    private void RememberPreset(PlotPreset? preset)
    {
        var name = preset?.Name;
        var kind = preset?.Kind ?? PresetKind.Saved;
        if (plugin.Configuration.PlotsPresetName == name && plugin.Configuration.PlotsPresetKind == kind)
        {
            return;
        }

        plugin.Configuration.PlotsPresetName = name;
        plugin.Configuration.PlotsPresetKind = kind;
        plugin.SaveConfiguration();
    }

    /// <summary>Row 3: the search box takes the spare width, then More filters and Presets.</summary>
    private bool DrawSearchRow(PlotFilter filter, float width, string? count, string? countHover)
    {
        var changed = false;
        var scale = ImGuiHelpers.GlobalScale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var extras = filter.ExtraFilterCount;
        var all = PlotPresets.All(plugin.Store.Data.Budgets, plugin.Store.Data.PlotPresets);
        var active = ActivePreset(filter, all);
        var edited = active is not null && !active.Filter.SameAs(filter);

        var presetLabel = active?.Name ?? "Presets";
        var maxName = 150 * scale;
        if (ImGui.CalcTextSize(presetLabel).X > maxName)
        {
            while (presetLabel.Length > 1 && ImGui.CalcTextSize(presetLabel + "…").X > maxName)
            {
                presetLabel = presetLabel[..^1];
            }

            presetLabel += "…";
        }

        var editedSuffix = edited ? "· edited" : null;
        FontAwesomeIcon? bell = active is { Kind: PresetKind.Saved, Alert: true } && plugin.Configuration.SavedSearchAlerts ? FontAwesomeIcon.Bell : null;

        // Text buttons, or icons only when they'd squeeze the search below a useful width.
        var buttonsWidth = Widgets.ToolbarButtonWidth(FontAwesomeIcon.SlidersH, "More filters", extras) + Widgets.ToolbarButtonWidth(FontAwesomeIcon.Bookmark, presetLabel, 0, editedSuffix, bell);
        // "12 of 60" sits between the search and the buttons while anything is filtered.
        var countWidth = count is null ? 0 : ImGui.CalcTextSize(count).X + spacing;
        var iconsOnly = width - buttonsWidth - countWidth - (spacing * 2) < 150 * scale;
        if (iconsOnly)
        {
            buttonsWidth = Widgets.ToolbarButtonWidth(FontAwesomeIcon.SlidersH, null, extras) + Widgets.ToolbarButtonWidth(FontAwesomeIcon.Bookmark, null);
        }

        // A magnifier inside the box, on the left: pad the text past it and draw it over the frame.
        var icon = FontAwesomeIcon.Search.ToIconString();
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(icon).X;
        }

        var padding = ImGui.GetStyle().FramePadding;
        var boxPos = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(Math.Max(80 * scale, width - buttonsWidth - countWidth - (spacing * 2)));
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2((padding.X * 2) + iconWidth, padding.Y)))
        {
            ImGui.InputTextWithHint("##plot-search", "Search ward or plot", ref plotSearchText, 40);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("A ward or plot number, like 11, \"11 26\" or W11 P26. Add a district name to narrow it, like Goblet 11.");
        }

        var boxHeight = ImGui.GetFrameHeight();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconHeight = ImGui.CalcTextSize(icon).Y;
            ImGui.GetWindowDrawList().AddText(new Vector2(boxPos.X + padding.X, boxPos.Y + ((boxHeight - iconHeight) / 2)), ImGui.GetColorU32(Theme.Faint), icon);
        }

        if (count is not null)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Faint, count);
            if (countHover is not null && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(countHover);
            }
        }

        // More filters: the options that don't need a dropdown of their own, in a small panel under the button.
        ImGui.SameLine();
        var moreOpen = ImGui.IsPopupOpen(MoreFiltersPopup);
        var moreAt = ImGui.GetCursorScreenPos();
        if (Widgets.ToolbarButton("##plot-more-filters-btn", FontAwesomeIcon.SlidersH, iconsOnly ? null : "More filters", moreOpen, badge: extras))
        {
            ImGui.OpenPopup(MoreFiltersPopup);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(extras > 0 ? $"More filters: {extras} in use." : "More filters: the highest price to show, and unconfirmed plots.");
        }

        ImGui.SetNextWindowPos(moreAt + new Vector2(0, boxHeight + (2 * scale)), ImGuiCond.Appearing);
        changed |= DrawMoreFiltersPopup(filter);

        ImGui.SameLine();
        var presetsAt = ImGui.GetCursorScreenPos();
        if (Widgets.ToolbarButton("##plot-presets-btn", FontAwesomeIcon.Bookmark, iconsOnly ? null : presetLabel, ImGui.IsPopupOpen(PresetsPopup), active is null ? null : Theme.Accent, suffix: iconsOnly ? null : editedSuffix, suffixColor: Theme.Caution, trailIcon: iconsOnly ? null : bell))
        {
            ImGui.OpenPopup(PresetsPopup);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(active is null
                ? "Presets: ready-made filters, filters from your housing goals, and your own saved ones."
                : edited ? $"Preset \"{active.Name}\", changed since you picked it. Open to save the changes or go back to it."
                : bell is not null ? $"Preset \"{active.Name}\". New plots that match it alert you."
                : $"Preset \"{active.Name}\".");
        }

        ImGui.SetNextWindowPos(presetsAt + new Vector2(0, boxHeight + (2 * scale)), ImGuiCond.Appearing);
        changed |= DrawPresetsPopup(filter, all, active, edited);
        return changed;
    }

    private static bool DrawMoreFiltersPopup(PlotFilter filter)
    {
        using var popup = ImRaii.Popup(MoreFiltersPopup);
        if (!popup)
        {
            return false;
        }

        var changed = false;
        ImGui.TextColored(Theme.Faint, "MORE FILTERS");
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

        // Plots last seen in an earlier lottery may have been won, but may be taking entries, so they show unless hidden.
        // They always show under All.
        var hide = filter.HideUnconfirmed;
        if (ImGui.Checkbox("Hide unconfirmed plots##plot-unconfirmed", ref hide))
        {
            filter.HideUnconfirmed = hide;
            changed = true;
        }

        ImGui.TextColored(Theme.Faint, "Unconfirmed plots still show under All.");
        return changed;
    }

    /// <summary>The bell beside a saved search in the Presets menu: accent when it alerts, faint and crossed when not.</summary>
    private static bool BellToggle(string id, bool on)
    {
        var size = new Vector2(ImGui.GetFrameHeight(), ImGui.GetTextLineHeight());
        var clicked = ImGui.InvisibleButton(id, size);
        var min = ImGui.GetItemRectMin();
        var hovered = ImGui.IsItemHovered();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = (on ? FontAwesomeIcon.Bell : FontAwesomeIcon.BellSlash).ToIconString();
            var font = ImGui.GetFont();
            var fontSize = ImGui.GetFontSize() * 0.85f;
            var glyphSize = ImGui.CalcTextSize(glyph) * 0.85f;
            var colour = on ? Theme.Accent : hovered ? Theme.Muted : Theme.Faint;
            ImGui.GetWindowDrawList().AddText(font, fontSize, min + ((size - glyphSize) / 2), ImGui.GetColorU32(colour), glyph);
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    /// <summary>The Presets menu: built-in, from housing goals, saved; then save or revert the picked one, or save as new.</summary>
    private bool DrawPresetsPopup(PlotFilter filter, IReadOnlyList<PlotPreset> all, PlotPreset? active, bool edited)
    {
        using var popup = ImRaii.Popup(PresetsPopup);
        if (!popup)
        {
            return false;
        }

        var changed = false;
        var saved = plugin.Store.Data.PlotPresets;
        var scale = ImGuiHelpers.GlobalScale;
        var rowWidth = 240 * scale;
        PresetKind? section = null;
        PlotPreset? remove = null;
        foreach (var preset in all)
        {
            if (preset.Kind != section)
            {
                if (section is not null)
                {
                    ImGui.Separator();
                }

                section = preset.Kind;
                ImGui.TextColored(Theme.Faint, preset.Kind switch
                {
                    PresetKind.Goal => "FROM YOUR HOUSING GOALS",
                    PresetKind.Saved => "SAVED",
                    _ => "SUGGESTED",
                });
            }

            var deletable = preset.Kind == PresetKind.Saved;
            var isActive = ReferenceEquals(preset, active);
            var rowStart = ImGui.GetCursorScreenPos();
            var width = deletable ? rowWidth - (2 * ImGui.GetFrameHeight()) : rowWidth;
            if (ImGui.Selectable($"{(isActive ? "✓ " : string.Empty)}{preset.Name}##preset-{preset.Kind}-{preset.Name}", isActive, ImGuiSelectableFlags.None, new Vector2(width, 0)))
            {
                filter.CopyFrom(preset.Filter);
                plotSearchText = string.Empty;
                RememberPreset(preset);
                changed = true;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(preset.Kind == PresetKind.Saved ? Opportunities.FilterSummary(preset.Filter) : preset.Description);
            }

            if (isActive && edited)
            {
                const string Edited = "edited";
                ImGui.GetWindowDrawList().AddText(
                    rowStart + new Vector2(width - ImGui.CalcTextSize(Edited).X - (4 * scale), 0),
                    ImGui.GetColorU32(Theme.Caution),
                    Edited);
            }

            if (deletable)
            {
                ImGui.SameLine();
                if (BellToggle($"##preset-bell-{preset.Name}", preset.Alert && plugin.Configuration.SavedSearchAlerts))
                {
                    if (!plugin.Configuration.SavedSearchAlerts)
                    {
                        // The bell is how a player turns alerts on, so it also turns the Settings switch back on.
                        plugin.Configuration.SavedSearchAlerts = true;
                        plugin.SaveConfiguration();
                        PlotPresets.SetAlert(preset, true, DateTimeOffset.UtcNow);
                    }
                    else
                    {
                        PlotPresets.SetAlert(preset, !preset.Alert, DateTimeOffset.UtcNow);
                    }

                    plugin.Store.Save();
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(preset.Alert && plugin.Configuration.SavedSearchAlerts
                        ? "Alerts you when a new plot matches this search. Click to turn off."
                        : "Click to get an alert when a new plot matches this search.");
                }

                ImGui.SameLine();
                if (ImGui.SmallButton($"×##preset-del-{preset.Name}"))
                {
                    remove = preset;
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Delete this preset.");
                }
            }
        }

        if (remove is not null)
        {
            saved.Remove(remove);
            plugin.Store.Save();
        }

        ImGui.Separator();
        if (active is not null && edited)
        {
            if (active.Kind == PresetKind.Saved && ImGui.Selectable($"Save changes to \"{active.Name}\"##preset-update", false, ImGuiSelectableFlags.None, new Vector2(rowWidth, 0)))
            {
                PlotPresets.Save(saved, active.Name, filter);
                plugin.Store.Save();
                RememberPreset(saved.LastOrDefault());
            }

            if (ImGui.Selectable($"Revert to \"{active.Name}\"##preset-revert", false, ImGuiSelectableFlags.None, new Vector2(rowWidth, 0)))
            {
                filter.CopyFrom(active.Filter);
                plotSearchText = string.Empty;
                changed = true;
            }

            ImGui.Separator();
        }

        ImGui.TextColored(Theme.Faint, "SAVE AS A NEW PRESET");
        ImGui.SetNextItemWidth(170 * scale);
        var enter = ImGui.InputTextWithHint("##preset-name", "Preset name", ref presetName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        using (ImRaii.Disabled(presetName.Trim().Length == 0))
        {
            enter |= ImGui.Button("Save##preset-save");
        }

        ImGui.Checkbox("Alert me when a new plot matches##preset-alert", ref presetAlert);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Turns on this search's bell: you get an alert when a plot that matches it comes up for sale on one of your worlds.");
        }

        if (enter && PlotPresets.Save(saved, presetName, filter, presetAlert ? DateTimeOffset.UtcNow : null))
        {
            if (presetAlert && !plugin.Configuration.SavedSearchAlerts)
            {
                plugin.Configuration.SavedSearchAlerts = true;
                plugin.SaveConfiguration();
            }

            presetName = string.Empty;
            plugin.Store.Save();
            RememberPreset(saved.LastOrDefault());
        }

        return changed;
    }

    /// <summary>The hover for the plot count: where the plots come from and how to use them.</summary>
    private static string? PlotsHover(LiveWorld? data, DateTimeOffset now) =>
        data is null ? null : $"Open plots on this world. Last change {AlertMessages.Ago(now - data.FetchedAt)}.\n\nClick a plot for details. "
            + (LifestreamTravel.IsAvailable ? "Right-click to show it on the map or travel there." : "Right-click to show it on the map.");

    /// <summary>"12 of 60" (shown of the cycle's plots) while anything is filtered, else null.</summary>
    private string? FilteredCount(PlotFilter filter, int shownCount, LiveWorld? data, DateTimeOffset now)
    {
        if (PlotFilterText.Chips(filter, plotSearchText).Count == 0)
        {
            return null;
        }

        var cycleOnly = new PlotFilter { Cycle = filter.Cycle, HideUnconfirmed = filter.HideUnconfirmed };
        var total = data?.Plots.Count(p => cycleOnly.MatchesBrowse(p, plugin.Store.Clock, now)) ?? 0;
        return $"{shownCount} of {total}";
    }

    /// <summary>
    /// Row 4, only while something narrows the list: a chip per filter (× removes it), then Clear all. The cycle and sort
    /// aren't filters here: they have their own controls.
    /// </summary>
    private void DrawActiveFiltersRow(PlotFilter filter, float width, ref bool changed)
    {
        var chips = PlotFilterText.Chips(filter, plotSearchText);
        var left = ImGui.GetCursorPosX();

        // Chips wrap onto more lines when the window is narrow.
        var x = 0f;
        foreach (var chip in chips)
        {
            var chipWidth = Widgets.RemovableChipWidth(chip.Label, chip.Value);
            if (x > 0 && x + chipWidth > width)
            {
                x = 0;
            }
            else if (x > 0)
            {
                ImGui.SameLine(left + x);
            }

            if (Widgets.RemovableChip($"##chip-{chip.Kind}", chip.Label, chip.Value, chip.Kind == FilterChipKind.Search ? "Clear the search." : "Remove this filter."))
            {
                if (chip.Kind == FilterChipKind.Search)
                {
                    plotSearchText = string.Empty;
                }
                else
                {
                    PlotFilterText.Remove(filter, chip.Kind);
                }

                changed = true;
            }

            x += chipWidth + (6 * ImGuiHelpers.GlobalScale);
        }

        const string ClearAll = "Clear all";
        if (x > 0 && x + ImGui.CalcTextSize(ClearAll).X <= width)
        {
            ImGui.SameLine(left + x + (4 * ImGuiHelpers.GlobalScale));

            // Chips are frame height; centre the link on them.
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetStyle().FramePadding.Y);
        }

        if (Widgets.LinkText(ClearAll))
        {
            PlotFilterText.ClearAll(filter);
            plotSearchText = string.Empty;
            RememberPreset(null);
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Remove every filter. The lottery cycle and the sort stay.");
        }
    }
}
