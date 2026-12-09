using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Shared colours and small drawing helpers so both windows look alike.</summary>
internal static class Theme
{
    public static readonly Vector4 Entry = ImGuiColors.HealerGreen;
    public static readonly Vector4 Results = ImGuiColors.DalamudOrange;
    public static readonly Vector4 Muted = ImGuiColors.DalamudGrey;
    public static readonly Vector4 Faint = ImGuiColors.DalamudGrey3;
    public static readonly Vector4 Accent = ImGuiColors.ParsedGold;
    public static readonly Vector4 Text = new(1f, 1f, 1f, 1f);

    public static Vector4 PhaseColor(LotteryPhase phase) => phase == LotteryPhase.Entry ? Entry : Results;

    public static string LocalDate(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local).ToString("ddd d MMM, h:mm tt");

    /// <summary>Draws a section heading in the accent colour with a little space above.</summary>
    public static void Heading(string text)
    {
        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Accent, text);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>Draws text in a muted colour, wrapping at the window edge.</summary>
    public static void Hint(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Muted))
        {
            ImGui.TextWrapped(text);
        }
    }

    /// <summary>Draws text at a larger scale (used for the countdown).</summary>
    public static void Large(string text, Vector4 color, float scale = 1.8f)
    {
        ImGui.SetWindowFontScale(scale);
        ImGui.TextColored(color, text);
        ImGui.SetWindowFontScale(1f);
    }

    /// <summary>Moves to the same line, flush with the right edge, for an item <paramref name="itemWidth"/> wide.</summary>
    public static void SameLineRight(float itemWidth)
    {
        ImGui.SameLine();
        var offset = ImGui.GetContentRegionAvail().X - itemWidth;
        if (offset > 0)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        }
    }
}
