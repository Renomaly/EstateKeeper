using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Settings with a sidebar: Alerts, Worlds, Characters and Schedule.</summary>
internal sealed class ConfigWindow : Window
{
    private static readonly string[] Sections = ["Alerts", "Worlds", "Characters", "Schedule"];

    private readonly Plugin plugin;
    private IDisposable? style;
    private WorldDirectory? worlds;
    private string worldFilter = string.Empty;
    private int section;

    public ConfigWindow(Plugin plugin)
        : base("EstateKeeper Settings###EstateKeeperConfig")
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;
        Size = new Vector2(560, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private Configuration Config => plugin.Configuration;

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        var scale = ImGuiHelpers.GlobalScale;

        using (var nav = ImRaii.Child("##nav", new Vector2(130 * scale, -1), false))
        {
            if (nav)
            {
                DrawNav();
            }
        }

        ImGui.SameLine(0, 16 * scale);

        using var content = ImRaii.Child("##content", new Vector2(-1, -1), false);
        if (!content)
        {
            return;
        }

        using (plugin.Fonts.Title.Push())
        {
            ImGui.TextColored(Theme.Text, Sections[section]);
        }

        ImGuiHelpers.ScaledDummy(4f);
        switch (section)
        {
            case 0: DrawAlerts(); break;
            case 1: DrawWorlds(); break;
            case 2: DrawCharacters(); break;
            default: DrawSchedule(); break;
        }
    }

    private void DrawNav()
    {
        var width = ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < Sections.Length; i++)
        {
            var active = i == section;
            ImGui.PushStyleColor(ImGuiCol.Button, active ? Theme.Surface2 : new Vector4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Surface2);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.Surface3);
            ImGui.PushStyleColor(ImGuiCol.Text, active ? Theme.Text : Theme.Muted);
            ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(0f, 0.5f));
            if (ImGui.Button($"{Sections[i]}##nav-{i}", new Vector2(width, ImGui.GetFrameHeight() * 1.2f)))
            {
                section = i;
            }

            ImGui.PopStyleVar();
            ImGui.PopStyleColor(4);
        }
    }

    private void DrawAlerts()
    {
        var changed = false;

        Widgets.Eyebrow("When");
        changed |= Setting("A day before", "24 hours before entries close and before results close.", Config.AlertDayBefore, v => Config.AlertDayBefore = v);
        changed |= Setting("An hour before", "A last call, 1 hour before each deadline.", Config.AlertHourBefore, v => Config.AlertHourBefore = v);

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Eyebrow("How");
        changed |= Setting("Chat message", "Printed in your chat log, visible only to you.", Config.AlertsInChat, v => Config.AlertsInChat = v);
        changed |= Setting("Pop-up", "A notification in the corner of the screen.", Config.AlertsAsToast, v => Config.AlertsAsToast = v);

        if (changed)
        {
            plugin.SaveConfiguration();
        }

        if (Config.AlertLeads().Count == 0 || (!Config.AlertsInChat && !Config.AlertsAsToast))
        {
            ImGuiHelpers.ScaledDummy(6f);
            Widgets.Pill("Alerts are off", Theme.Results);
        }
    }

    private static bool Setting(string label, string help, bool value, Action<bool> set)
    {
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, label);
        ImGui.TextColored(Theme.Faint, help);
        ImGui.EndGroup();

        var height = ImGui.GetFrameHeight() * 0.8f;
        Widgets.SameLineRight(height * 1.8f);
        var current = value;
        var changed = Widgets.Toggle($"##{label}", ref current);
        if (changed)
        {
            set(current);
        }

        ImGuiHelpers.ScaledDummy(4f);
        return changed;
    }

    private void DrawWorlds()
    {
        worlds ??= new WorldDirectory();

        Widgets.Eyebrow("Watching");
        if (Config.WatchedWorlds.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No worlds yet. Pick one below.");
        }

        string? remove = null;
        foreach (var world in Config.WatchedWorlds)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, world);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, worlds.DataCenterOf(world));
            Widgets.SameLineRight(ImGui.GetFrameHeight());
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (ImGuiComponents.IconButton($"##remove-{world}", FontAwesomeIcon.Times))
            {
                remove = world;
            }

            ImGui.PopStyleColor();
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

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Add a world");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##world-filter", "Search worlds or data centers", ref worldFilter, 32);

        Widgets.Card("##world-list", ImGui.GetContentRegionAvail().Y, DrawWorldList);
    }

    private void DrawWorldList()
    {
        var directory = worlds!;
        var filter = worldFilter.Trim();
        string? lastDataCenter = null;
        foreach (var entry in directory.Worlds)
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
                if (lastDataCenter is not null)
                {
                    ImGuiHelpers.ScaledDummy(2f);
                }

                ImGui.TextColored(Theme.Faint, entry.DataCenter.ToUpperInvariant());
                lastDataCenter = entry.DataCenter;
            }

            if (ImGui.Selectable($"{entry.Name}##add-{entry.Name}"))
            {
                Config.WatchedWorlds.Add(entry.Name);
                plugin.SaveConfiguration();
            }
        }
    }

    private void DrawCharacters()
    {
        var registry = plugin.Store.Characters;
        Widgets.Hint("Give characters on the same service account the same label, such as \"Main\". The game doesn't share this, and it lets EstateKeeper warn about one-house-per-account limits.");
        ImGuiHelpers.ScaledDummy(6f);

        var characters = registry.All;
        if (characters.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No characters yet. Log in with each one once.");
            return;
        }

        ulong? forget = null;
        var labelWidth = 130 * ImGuiHelpers.GlobalScale;
        foreach (var character in characters)
        {
            var id = character.ContentId;

            Widgets.Avatar(character.Name, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, character.Name);
            ImGui.TextColored(Theme.Faint, character.HomeWorldName);
            ImGui.EndGroup();

            Widgets.SameLineRight(labelWidth + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
            var tag = character.AccountTag ?? string.Empty;
            ImGui.SetNextItemWidth(labelWidth);
            if (ImGui.InputTextWithHint($"##tag-{id}", "Account label", ref tag, 32))
            {
                registry.SetAccountTag(id, tag);
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                plugin.Store.Save();
            }

            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (ImGuiComponents.IconButton($"##forget-{id}", FontAwesomeIcon.TrashAlt))
            {
                forget = id;
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Forget this character");
            }

            ImGuiHelpers.ScaledDummy(4f);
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

        // Use the next real boundary, not the anchor: the anchor's date may fall in a different
        // daylight-saving period for the player and would show a time an hour off.
        var next = clock.StateAt(DateTimeOffset.UtcNow).PhaseEndsAt;
        var local = TimeZoneInfo.ConvertTime(next, TimeZoneInfo.Local);

        Widgets.Eyebrow("Lottery cycle");
        ImGui.TextColored(Theme.Text, "5 days of entries, then 4 days of results");
        ImGui.TextColored(Theme.Muted, $"Phases switch at {local:h:mm tt} your time ({next:HH:mm} UTC).");
        Widgets.Hint("The switch is fixed in UTC, so your local time for it moves by an hour when your own clocks change for daylight saving.");

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Reference");
        ImGui.TextColored(Theme.Muted, $"Counted from the entry period that opened {clock.Anchor:d MMM yyyy, HH:mm} UTC.");
        if (clock.Anchor != LotteryClock.DefaultAnchor)
        {
            Widgets.Pill("Corrected from live data", Theme.Results);
        }
    }
}
