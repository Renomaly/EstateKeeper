using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Settings, split into Alerts, Worlds, Characters and Schedule tabs.</summary>
internal sealed class ConfigWindow : Window
{
    private readonly Plugin plugin;
    private WorldDirectory? worlds;
    private string worldFilter = string.Empty;

    public ConfigWindow(Plugin plugin)
        : base("EstateKeeper settings###EstateKeeperConfig")
    {
        this.plugin = plugin;
        Size = new Vector2(440, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 320),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private Configuration Config => plugin.Configuration;

    public override void Draw()
    {
        using var tabs = ImRaii.TabBar("##config-tabs");
        if (!tabs)
        {
            return;
        }

        DrawTab("Alerts", DrawAlerts);
        DrawTab("Worlds", DrawWorlds);
        DrawTab("Characters", DrawCharacters);
        DrawTab("Schedule", DrawSchedule);
    }

    private static void DrawTab(string label, Action draw)
    {
        using var tab = ImRaii.TabItem(label);
        if (tab)
        {
            ImGuiHelpers.ScaledDummy(4f);
            draw();
        }
    }

    private void DrawAlerts()
    {
        var changed = false;

        Theme.Heading("When");
        changed |= Toggle("A day before", "24 hours before entries close and before results close.", Config.AlertDayBefore, v => Config.AlertDayBefore = v);
        changed |= Toggle("An hour before", "Last call, 1 hour before each deadline.", Config.AlertHourBefore, v => Config.AlertHourBefore = v);

        Theme.Heading("How");
        changed |= Toggle("Chat message", "Printed in your chat log, visible only to you.", Config.AlertsInChat, v => Config.AlertsInChat = v);
        changed |= Toggle("Pop-up notification", "A toast in the corner of the screen.", Config.AlertsAsToast, v => Config.AlertsAsToast = v);

        if (changed)
        {
            plugin.SaveConfiguration();
        }

        if (Config.AlertLeads().Count == 0 || (!Config.AlertsInChat && !Config.AlertsAsToast))
        {
            ImGuiHelpers.ScaledDummy(4f);
            ImGui.TextColored(Theme.Results, "Alerts are off. Turn on a time and a way to be reminded.");
        }
    }

    private static bool Toggle(string label, string help, bool value, Action<bool> set)
    {
        var current = value;
        var changed = ImGui.Checkbox(label, ref current);
        if (changed)
        {
            set(current);
        }

        ImGui.Indent(ImGui.GetFrameHeightWithSpacing());
        ImGui.TextColored(Theme.Faint, help);
        ImGui.Unindent(ImGui.GetFrameHeightWithSpacing());
        ImGuiHelpers.ScaledDummy(2f);
        return changed;
    }

    private void DrawWorlds()
    {
        worlds ??= new WorldDirectory();

        Theme.Heading("Watched worlds");
        Theme.Hint("EstateKeeper follows housing on these worlds.");
        ImGuiHelpers.ScaledDummy(2f);

        string? remove = null;
        foreach (var world in Config.WatchedWorlds)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.Text(world);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, worlds.DataCenterOf(world));
            Theme.SameLineRight(ImGui.GetFrameHeight());
            if (ImGuiComponents.IconButton($"##remove-{world}", FontAwesomeIcon.TrashAlt))
            {
                remove = world;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip($"Stop watching {world}");
            }
        }

        if (remove is not null)
        {
            Config.WatchedWorlds.Remove(remove);
            plugin.SaveConfiguration();
        }

        Theme.Heading("Add a world");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##world-filter", "Search worlds or data centers", ref worldFilter, 32);

        using var list = ImRaii.Child("##world-list", new Vector2(-1, 160 * ImGuiHelpers.GlobalScale), true);
        if (!list)
        {
            return;
        }

        var filter = worldFilter.Trim();
        string? lastDataCenter = null;
        foreach (var entry in worlds.Worlds)
        {
            if (Config.WatchedWorlds.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (filter.Length > 0 &&
                !entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !entry.DataCenter.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entry.DataCenter != lastDataCenter)
            {
                ImGui.TextColored(Theme.Accent, entry.DataCenter);
                lastDataCenter = entry.DataCenter;
            }

            if (ImGui.Selectable($"    {entry.Name}##add-{entry.Name}"))
            {
                Config.WatchedWorlds.Add(entry.Name);
                plugin.SaveConfiguration();
            }
        }
    }

    private void DrawCharacters()
    {
        var registry = plugin.Store.Characters;

        Theme.Heading("Account labels");
        Theme.Hint("Give characters on the same service account the same label, such as \"Main\". The game doesn't share this, and it lets EstateKeeper warn about one-house-per-account limits.");
        ImGuiHelpers.ScaledDummy(4f);

        var characters = registry.All;
        if (characters.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "No characters yet. Log in with each one once.");
            return;
        }

        using var table = ImRaii.Table("##characters", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Character", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Account label", ImGuiTableColumnFlags.WidthFixed, 130 * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableHeadersRow();

        ulong? forget = null;
        foreach (var character in characters)
        {
            var id = character.ContentId;
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(character.Name);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, character.HomeWorldName);

            ImGui.TableNextColumn();
            var tag = character.AccountTag ?? string.Empty;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint($"##tag-{id}", "e.g. Main", ref tag, 32))
            {
                registry.SetAccountTag(id, tag);
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                plugin.Store.Save();
            }

            ImGui.TableNextColumn();
            if (ImGuiComponents.IconButton($"##forget-{id}", FontAwesomeIcon.TrashAlt))
            {
                forget = id;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Forget this character");
            }
        }

        if (forget is { } forgetId)
        {
            registry.Remove(forgetId);
            plugin.Store.Save();
        }
    }

    private void DrawSchedule()
    {
        var clock = plugin.Store.Clock;

        Theme.Heading("Lottery cycle");
        ImGui.Text("5 days of entries, then 4 days of results.");
        ImGui.Text($"Phases switch at {TimeZoneInfo.ConvertTime(clock.Anchor, TimeZoneInfo.Local):h:mm tt} your time.");

        ImGuiHelpers.ScaledDummy(4f);
        Theme.Hint($"Counted from the entry period that opened {clock.Anchor:d MMM yyyy, HH:mm} UTC.");
        if (clock.Anchor != LotteryClock.DefaultAnchor)
        {
            ImGui.TextColored(Theme.Results, "The schedule was corrected from live data.");
        }
    }
}
