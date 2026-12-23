using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Appearance: how much picture there is, by which light, and how the windows behave (Renomaly approved the
/// Daylight mock-ups, 2026-12-23).
/// </summary>
internal sealed partial class ConfigWindow
{
    private void DrawAppearance()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;
        var flash = FlashBegin("Display options");
        var width = ImGui.GetContentRegionAvail().X / scale;
        var wide = room == Room.Wide;
        var gap = wide ? 18 : 12;
        var card = new Vector2(MathF.Floor(Math.Min(220, (width - (2 * gap)) / 3)), wide ? 104 : 74);
        ImGuiHelpers.ScaledDummy(1f);
        changed |= LookOptions.Displays(Config, card, gap, about: wide);
        ImGuiHelpers.ScaledDummy(wide ? 2f : 0f);
        FlashEnd(flash);

        changed |= PickRow(
            "Light",
            "The light on the pictures of your homes. With Eorzea time it gets dark there when it does in the game.",
            LookOptions.Lights,
            LookOptions.LightOf(Config),
            v => LookOptions.SetLight(Config, v));
        changed |= SwitchRow(
            "Colours follow the home",
            "A home's pages and its project take the colours of its district: terracotta for the Goblet, green for the Lavender Beds and so on. Off, every page is the blue of the open sea.",
            Config.ColoursFollowHome,
            v => Config.ColoursFollowHome = v,
            note: "or one blue everywhere");
        changed |= SwitchRow(
            "Moving sky, clouds and fireworks",
            "Clouds drift, day turns into night a little at a time, and a win gets fireworks. Off, every picture stands still.",
            Config.MovingPictures,
            v => Config.MovingPictures = v,
            note: "off keeps every picture still");
        changed |= PickRow(
            "Opens at",
            "What you see when you open EstateKeeper. Where I left off is the page you had open last; the others always start on that place's first page.\n\nAlerts and buttons that open EstateKeeper for something still go straight to it.",
            ["Where I left off", .. Places.All.Select(Places.Name)],
            (int)Config.OpensAt,
            v => Config.OpensAt = (OpensAt)v,
            note: "when you open EstateKeeper");
        changed |= SwitchRow(
            "Lock position and size",
            "The windows stay where they are and can't be moved or resized by accident.",
            Config.WindowsLocked,
            v => Config.WindowsLocked = v,
            note: "can't be moved by accident");
        changed |= SwitchRow(
            "Click through",
            "Clicks pass through the windows to the game, so you can keep one open while you play. Turn it off here when you want to use them again.",
            Config.WindowsClickThrough,
            v => Config.WindowsClickThrough = v,
            note: "clicks reach the game");
        if (Config.WindowsClickThrough)
        {
            // Only the main and shopping run windows let clicks through. Settings always takes them.
            Note("Click through is on. Settings itself always takes clicks; open it any time with /estate config.", Theme.Caution);
            ImGuiHelpers.ScaledDummy(2f);
        }

        var slider = 170 * scale;
        var solid = (int)Math.Round(Math.Clamp(Config.WindowOpacity, 0.2f, 1f) * 100);
        var most = ImGui.CalcTextSize("100%").X;
        BeginRow("Background", "How solid the windows are. Lower it to see the game through them.", null, new Vector2(slider + (12 * scale) + most, ImGui.GetFrameHeight()));
        ImGui.SetNextItemWidth(slider);
        if (Widgets.Slider("##window-opacity", ref solid, 20, 100))
        {
            Config.WindowOpacity = solid / 100f;
            changed = true;
        }

        var amount = $"{solid}%";
        NextInRow(12, ImGui.GetFrameHeight(), ImGui.GetTextLineHeight());
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + most - ImGui.CalcTextSize(amount).X);
        ImGui.TextColored(Theme.Text, amount);
        EndRow();

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }
}
