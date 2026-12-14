using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The Browse toolbar (Renomaly's mock-up, 2026-12-11): Districts, Size, Ownership and Sort by dropdowns, a ward or
/// plot search with Filters and Presets beside it, then "17 of 60 plots", Reset filters and the view switch.
/// It sits above the results and doesn't scroll with them.
/// </summary>
internal sealed partial class MainWindow
{
    private bool showMoreFilters;
    private string presetName = string.Empty;

    /// <summary>Draws the toolbar. Returns true when a filter or the sort changed.</summary>
    private bool DrawPlotsToolbar(PlotFilter filter, PlotSearch search, int shownCount, LiveWorld? data, DateTimeOffset now)
    {
        var changed = false;
        AutoCard("##plots-toolbar", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var width = ImGui.GetContentRegionAvail().X;

            // Four dropdowns side by side, or two by two when the window is narrow.
            // The Sort by combo shows its whole choice ("Best projected odds") or the row goes two by two.
            var sortNeeds = ImGui.CalcTextSize(Opportunities.SortName(filter.Sort)).X + ImGui.GetFrameHeight() + (ImGui.GetStyle().FramePadding.X * 3);
            var perRow = (width - (spacing * 3)) / 4 < Math.Max(110 * scale, sortNeeds) ? 2 : 4;
            var cell = (width - (spacing * (perRow - 1))) / perRow;
            var cells = new Func<bool>[]
            {
                () => DistrictsCombo(filter, cell),
                () => SizeCombo(filter, cell),
                () => OwnershipCombo(filter, cell),
                () => SortCombo(filter, cell),
            };
            // Each cell is placed by position, not SameLine: SameLine would carry the combo's frame padding over to
            // the next cell's label and push it lower than the first one.
            var left = ImGui.GetCursorPosX();
            var rowTop = ImGui.GetCursorPosY();
            var bottom = rowTop;
            for (var i = 0; i < cells.Length; i++)
            {
                if (i % perRow == 0 && i > 0)
                {
                    rowTop = bottom;
                }

                ImGui.SetCursorPos(new Vector2(left + ((i % perRow) * (cell + spacing)), rowTop));
                using (ImRaii.Group())
                {
                    changed |= cells[i]();
                }

                bottom = Math.Max(bottom, ImGui.GetCursorPosY());
            }

            ImGui.SetCursorPos(new Vector2(left, bottom));

            ImGuiHelpers.ScaledDummy(2f);
            changed |= DrawSearchRow(filter, width);

            if (showMoreFilters)
            {
                ImGuiHelpers.ScaledDummy(2f);
                changed |= DrawMoreFilters(filter);
            }

            ImGuiHelpers.ScaledDummy(2f);
            DrawCountRow(filter, search, shownCount, data, now, ref changed);
        }, 150 * ImGuiHelpers.GlobalScale);

        return changed;
    }

    private static string ShortName(ResidentialDistrict district) =>
        HousingInfo.Name(district).Replace("The ", string.Empty, StringComparison.Ordinal);

    private static void FieldLabel(string text) => ImGui.TextColored(Theme.Muted, text);

    private static bool DistrictsCombo(PlotFilter filter, float width)
    {
        var changed = false;
        FieldLabel("Districts");
        var chosen = Enum.GetValues<ResidentialDistrict>().Where(filter.Districts.Contains).ToList();
        var preview = chosen.Count == 0 ? "Any"
            : chosen.Count <= 2 ? string.Join(", ", chosen.Select(ShortName))
            : $"{chosen.Count} districts";
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo("##filter-districts", preview);
        if (!combo)
        {
            return false;
        }

        if (ImGui.Selectable("Any", filter.Districts.Count == 0, ImGuiSelectableFlags.DontClosePopups) && filter.Districts.Count > 0)
        {
            filter.Districts.Clear();
            changed = true;
        }

        ImGui.Separator();

        // Several can be ticked, so the list stays open while picking.
        foreach (var district in Enum.GetValues<ResidentialDistrict>())
        {
            var on = filter.Districts.Contains(district);
            if (ImGui.Checkbox($"{ShortName(district)}##filter-d-{district}", ref on))
            {
                if (on)
                {
                    filter.Districts.Add(district);
                }
                else
                {
                    filter.Districts.Remove(district);
                }

                changed = true;
            }
        }

        return changed;
    }

    private static bool SizeCombo(PlotFilter filter, float width)
    {
        var changed = false;
        FieldLabel("Size");
        var preview = filter.Sizes.Count == 0 ? "Any" : string.Join(", ", filter.Sizes.Order().Select(s => s.ToString()));
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo("##filter-size", preview);
        if (!combo)
        {
            return false;
        }

        if (ImGui.Selectable("Any", filter.Sizes.Count == 0, ImGuiSelectableFlags.DontClosePopups) && filter.Sizes.Count > 0)
        {
            filter.Sizes = [];
            changed = true;
        }

        ImGui.Separator();

        // Several can be ticked, like districts (Renomaly, 2026-12-13).
        foreach (var size in Enum.GetValues<PlotSize>())
        {
            var on = filter.Sizes.Contains(size);
            if (ImGui.Checkbox($"{size}##filter-s-{size}", ref on))
            {
                // A new list each time: a goal's or preset's filter may share its list.
                filter.Sizes = on ? [.. filter.Sizes, size] : filter.Sizes.Where(s => s != size).ToList();

                changed = true;
            }
        }

        return changed;
    }

    private static bool OwnershipCombo(PlotFilter filter, float width)
    {
        var changed = false;
        FieldLabel("Ownership");
        static string Name(BuyerFilter buyer) => buyer switch
        {
            BuyerFilter.Personal => "Personal",
            BuyerFilter.FreeCompany => "Free Company",
            _ => "Any",
        };

        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo("##filter-buyer", Name(filter.Buyer));
        if (!combo)
        {
            return false;
        }

        foreach (var buyer in Enum.GetValues<BuyerFilter>())
        {
            if (ImGui.Selectable($"{Name(buyer)}##filter-b-{buyer}", filter.Buyer == buyer) && filter.Buyer != buyer)
            {
                filter.Buyer = buyer;
                changed = true;
            }
        }

        return changed;
    }

    private static bool SortCombo(PlotFilter filter, float width)
    {
        var changed = false;
        FieldLabel("Sort by");
        ImGui.SetNextItemWidth(width);
        using (var combo = ImRaii.Combo("##filter-sort", Opportunities.SortName(filter.Sort)))
        {
            if (combo)
            {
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
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(Opportunities.SortHelp(filter.Sort));
        }

        return changed;
    }

    /// <summary>The search box with Filters and Presets on its right.</summary>
    private bool DrawSearchRow(PlotFilter filter, float width)
    {
        var changed = false;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var extras = filter.ExtraFilterCount;
        var filtersLabel = extras > 0 ? $"Filters ({extras})" : "Filters";
        var filtersWidth = ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.SlidersH, filtersLabel);
        var presetsWidth = ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Bookmark, "Presets");

        // A magnifier inside the box, on the left: pad the text past it and draw it over the frame.
        var icon = FontAwesomeIcon.Search.ToIconString();
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(icon).X;
        }

        var padding = ImGui.GetStyle().FramePadding;
        var boxPos = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(Math.Max(80 * ImGuiHelpers.GlobalScale, width - filtersWidth - presetsWidth - (spacing * 2)));
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2((padding.X * 2) + iconWidth, padding.Y)))
        {
            ImGui.InputTextWithHint("##plot-search", "Search ward or plot", ref plotSearchText, 40);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("A ward or plot number, like 11, \"11 26\" or W11 P26. Add a district name to narrow it, like Goblet 11.");
        }

        // Drawn straight onto the frame, centred in its height.
        var boxHeight = ImGui.GetFrameHeight();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconHeight = ImGui.CalcTextSize(icon).Y;
            ImGui.GetWindowDrawList().AddText(new Vector2(boxPos.X + padding.X, boxPos.Y + ((boxHeight - iconHeight) / 2)), ImGui.GetColorU32(Theme.Faint), icon);
        }

        ImGui.SameLine();

        // Filters: the options that don't need a dropdown of their own. Accent while open.
        var open = showMoreFilters;
        if (open)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, Theme.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.AccentHover);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.SlidersH, filtersLabel))
        {
            showMoreFilters = !showMoreFilters;
        }

        if (open)
        {
            ImGui.PopStyleColor(3);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("More filters: highest price and whether to show plots not accepting entries.");
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Bookmark, "Presets"))
        {
            ImGui.OpenPopup("##plot-presets");
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Ready-made filters, filters from your housing goals, and your own saved ones.");
        }

        changed |= DrawPresetsPopup(filter);
        return changed;
    }

    private static bool DrawMoreFilters(PlotFilter filter)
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

        if (filter.MaxPrice == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "(0 = any)");
        }

        return changed;
    }

    /// <summary>The Presets menu: built-in, from housing goals, saved; then "Save current filters".</summary>
    private bool DrawPresetsPopup(PlotFilter filter)
    {
        using var popup = ImRaii.Popup("##plot-presets");
        if (!popup)
        {
            return false;
        }

        var changed = false;
        var saved = plugin.Store.Data.PlotPresets;
        var all = PlotPresets.All(plugin.Store.Data.Budgets, saved);
        var current = PlotPresets.Matching(filter, all);
        var scale = ImGuiHelpers.GlobalScale;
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
                    PresetKind.Goal => "From your housing goals",
                    PresetKind.Saved => "Saved",
                    _ => "Suggested",
                });
            }

            var deletable = preset.Kind == PresetKind.Saved;
            var rowWidth = 240 * scale;
            if (ImGui.Selectable($"{preset.Name}##preset-{preset.Kind}-{preset.Name}", ReferenceEquals(preset, current), ImGuiSelectableFlags.None, new Vector2(deletable ? rowWidth - ImGui.GetFrameHeight() : rowWidth, 0)))
            {
                filter.CopyFrom(preset.Filter);
                plotSearchText = string.Empty;
                changed = true;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(preset.Kind == PresetKind.Saved ? Opportunities.FilterSummary(preset.Filter) : preset.Description);
            }

            if (deletable)
            {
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
        ImGui.TextColored(Theme.Faint, "Save current filters");
        ImGui.SetNextItemWidth(170 * scale);
        var enter = ImGui.InputTextWithHint("##preset-name", "Preset name", ref presetName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        using (ImRaii.Disabled(presetName.Trim().Length == 0))
        {
            enter |= ImGui.Button("Save##preset-save");
        }

        if (enter && PlotPresets.Save(saved, presetName, filter))
        {
            presetName = string.Empty;
            plugin.Store.Save();
        }

        return changed;
    }

    /// <summary>"17 of 60 plots" on the left; Reset filters and the Table / Cards / Split switch on the right.</summary>
    private void DrawCountRow(PlotFilter filter, PlotSearch search, int shownCount, LiveWorld? data, DateTimeOffset now, ref bool changed)
    {
        // Cycle chips (Renomaly's approved concept, 2026-12-12): All / This cycle / Next cycle, each with its count.
        var lottery = plugin.Store.Clock.CycleAt(now);
        var results = lottery.PhaseAt(now) == LotteryPhase.Results;
        var cycles = new (PlotCycle Cycle, string Label, string Tip)[]
        {
            (PlotCycle.All, "All", "Every plot, whatever its lottery period."),
            (PlotCycle.This, "This cycle", results ? "The plots being drawn now. Every other plot relists when entries reopen." : "Plots accepting entries now."),
            (PlotCycle.Next, "Next cycle", results ? "Plots that relist when entries reopen." : "Plots you can only enter when entries reopen."),
        };
        for (var c = 0; c < cycles.Length; c++)
        {
            if (c > 0)
            {
                ImGui.SameLine();
            }

            var probe = filter.Clone();
            probe.Cycle = cycles[c].Cycle;
            var count = data?.Plots.Count(p => probe.MatchesBrowse(p, now, results, lottery.ResultsStartAt) && search.Matches(p)) ?? 0;
            var on = filter.Cycle == cycles[c].Cycle;
            if (Chip($"{cycles[c].Label}  {count}##plots-cycle-{c}", on) && !on)
            {
                filter.Cycle = cycles[c].Cycle;
                changed = true;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(cycles[c].Tip);
            }
        }

        ImGui.SameLine(0, ImGui.GetStyle().ItemSpacing.X * 2);
        ImGui.AlignTextToFramePadding();
        var total = data?.Plots.Count ?? 0;
        ImGui.TextColored(Theme.Faint, $"{shownCount} of {total} {(total == 1 ? "plot" : "plots")}");
        if (data is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"Open plots on this world. Last change {AlertMessages.Ago(now - data.FetchedAt)}.\n\nClick a plot for details. "
                + (LifestreamTravel.IsAvailable ? "Right-click to show it on the map or travel there." : "Right-click to show it on the map."));
        }

        var all = PlotPresets.All(plugin.Store.Data.Budgets, plugin.Store.Data.PlotPresets);
        if (filter.HasFilters && search.IsEmpty && PlotPresets.Matching(filter, all) is { } preset)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, "· " + preset.Name);
        }

        var modes = new (PlotsView View, string Label, string Tip)[]
        {
            (PlotsView.Table, "Table", "Compact table: the most plots at a glance."),
            (PlotsView.Comfortable, "Cards", "Cards view: one card per plot, as many columns as the window fits."),
            (PlotsView.Split, "Split", "Split view: the plot list with the selected plot's details beside it. Needs a wider window; narrower ones show the table."),
        };
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var chipsWidth = modes.Sum(m => ImGui.CalcTextSize(m.Label).X + (ImGui.GetStyle().FramePadding.X * 2)) + (spacing * (modes.Length - 1));
        var canReset = filter.HasFilters || !search.IsEmpty;
        const string ResetLabel = "Reset filters";
        var resetWidth = canReset ? ImGui.CalcTextSize(ResetLabel).X + (spacing * 2) : 0;
        // Reset filters and the view switch go right; when they don't fit beside the count, they take their own line.
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X < resetWidth + chipsWidth + (spacing * 2))
        {
            ImGui.NewLine();
        }

        var offset = ImGui.GetContentRegionAvail().X - (resetWidth + chipsWidth);
        if (offset > 0)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        }

        if (canReset)
        {
            ImGui.TextColored(Theme.Accent, ResetLabel);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Show every plot accepting entries again. The sort order stays.");
            }

            if (ImGui.IsItemClicked())
            {
                filter.Reset();
                plotSearchText = string.Empty;
                changed = true;
            }

            ImGui.SameLine(0, spacing * 2);
        }

        var view = CurrentPlotsView;
        for (var m = 0; m < modes.Length; m++)
        {
            if (m > 0)
            {
                ImGui.SameLine();
            }

            if (Chip($"{modes[m].Label}##plots-view-{m}", view == modes[m].View) && view != modes[m].View)
            {
                plugin.Configuration.PlotsView = modes[m].View;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(modes[m].Tip);
            }
        }
    }
}
