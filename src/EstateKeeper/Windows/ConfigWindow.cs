using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Settings: alerts, watched worlds and character account tags.</summary>
internal sealed class ConfigWindow : Window
{
    private readonly Plugin plugin;
    private string newWorld = string.Empty;

    public ConfigWindow(Plugin plugin)
        : base("EstateKeeper settings###EstateKeeperConfig")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 320),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        DrawAlerts();
        ImGui.Separator();
        DrawWorlds();
        ImGui.Separator();
        DrawCharacters();
        ImGui.Separator();
        DrawSchedule();
    }

    private void DrawAlerts()
    {
        var config = plugin.Configuration;
        ImGui.Text("Lottery deadline alerts");

        var changed = false;
        var dayBefore = config.AlertDayBefore;
        if (ImGui.Checkbox("24 hours before", ref dayBefore))
        {
            config.AlertDayBefore = dayBefore;
            changed = true;
        }

        var hourBefore = config.AlertHourBefore;
        if (ImGui.Checkbox("1 hour before", ref hourBefore))
        {
            config.AlertHourBefore = hourBefore;
            changed = true;
        }

        var inChat = config.AlertsInChat;
        if (ImGui.Checkbox("Show in chat", ref inChat))
        {
            config.AlertsInChat = inChat;
            changed = true;
        }

        var asToast = config.AlertsAsToast;
        if (ImGui.Checkbox("Show as a pop-up notification", ref asToast))
        {
            config.AlertsAsToast = asToast;
            changed = true;
        }

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    private void DrawWorlds()
    {
        var config = plugin.Configuration;
        ImGui.Text("Watched worlds");

        string? remove = null;
        foreach (var world in config.WatchedWorlds)
        {
            ImGui.Text(world);
            ImGui.SameLine();
            if (ImGui.SmallButton($"Remove##world-{world}"))
            {
                remove = world;
            }
        }

        if (remove is not null)
        {
            config.WatchedWorlds.Remove(remove);
            plugin.SaveConfiguration();
        }

        ImGui.SetNextItemWidth(160);
        ImGui.InputText("##newworld", ref newWorld, 32);
        ImGui.SameLine();
        var name = newWorld.Trim();
        if (ImGui.Button("Add world") && name.Length > 0 &&
            !config.WatchedWorlds.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            config.WatchedWorlds.Add(name);
            newWorld = string.Empty;
            plugin.SaveConfiguration();
        }
    }

    private void DrawCharacters()
    {
        var registry = plugin.Store.Characters;
        ImGui.Text("Characters");
        ImGui.TextWrapped("Give characters on the same service account the same account label, so EstateKeeper can warn about one-house-per-account limits.");

        ulong? forget = null;
        foreach (var character in registry.All)
        {
            var id = character.ContentId;
            var tag = character.AccountTag ?? string.Empty;

            ImGui.Text($"{character.Name} ({character.HomeWorldName})");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120);
            if (ImGui.InputText($"Account##tag-{id}", ref tag, 32))
            {
                registry.SetAccountTag(id, tag);
                plugin.Store.Save();
            }

            ImGui.SameLine();
            if (ImGui.SmallButton($"Forget##forget-{id}"))
            {
                forget = id;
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
        var anchor = plugin.Store.Clock.Anchor;
        ImGui.Text("Lottery schedule");
        ImGui.TextWrapped($"Cycles are counted from an entry period that opened {anchor:yyyy-MM-dd HH:mm} UTC.");
        if (anchor != LotteryClock.DefaultAnchor)
        {
            ImGui.TextWrapped("This was corrected from live data.");
        }
    }
}
