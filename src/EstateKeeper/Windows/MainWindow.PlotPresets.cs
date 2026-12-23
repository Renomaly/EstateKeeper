using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The presets of the Plots page: ready-made filters, filters from the player's goals, and their own saved ones, with a bell
/// that alerts them when a new plot matches.
/// </summary>
internal sealed partial class MainWindow
{
    private const string PresetsPopup = "##plot-presets";

    private string presetName = string.Empty;
    private bool presetAlert = true;

    /// <summary>
    /// "Show them" on a saved search alert: picks the saved preset on Plots, on the world of the first new plot. When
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
        plotsWatching = false;
        plotsComparing = false;
        openPlot = null;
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

    /// <summary>The bell beside a saved search in the Presets menu: accent when it alerts, faint and crossed when not.</summary>
    private static bool BellToggle(string id, bool on)
    {
        var size = new Vector2(ImGui.GetFrameHeight(), ImGui.GetTextLineHeight());
        var clicked = ImGui.InvisibleButton(id, size);
        var min = ImGui.GetItemRectMin();
        var hovered = ImGui.IsItemHovered();
        Widgets.DrawIcon(on ? FontAwesomeIcon.Bell : FontAwesomeIcon.BellSlash, min + (size / 2), 14 * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(on ? Theme.Accent : hovered ? Theme.Muted : Theme.Faint));
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    /// <summary>The Presets menu: built-in, from housing goals, saved; then save or revert the picked one, or save as new.</summary>
    private bool DrawPresetsPopup(PlotFilter filter, IReadOnlyList<PlotPreset> all, PlotPreset? active, bool edited)
    {
        using var popup = Widgets.Popup(PresetsPopup);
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
                    Widgets.Divider();
                }

                section = preset.Kind;
                Widgets.GroupName(preset.Kind switch
                {
                    PresetKind.Goal => "From your housing goals",
                    PresetKind.Saved => "Saved",
                    _ => "Suggested",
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
                if (Widgets.SmallButton($"×##preset-del-{preset.Name}"))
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

        Widgets.Divider();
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

            Widgets.Divider();
        }

        Widgets.GroupName("Save as a new preset");
        ImGui.SetNextItemWidth(170 * scale);
        var enter = ImGui.InputTextWithHint("##preset-name", "Preset name", ref presetName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        using (ImRaii.Disabled(presetName.Trim().Length == 0))
        {
            enter |= Widgets.Button("Save##preset-save");
        }

        Widgets.Checkbox("Alert me when a new plot matches##preset-alert", ref presetAlert);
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
}
