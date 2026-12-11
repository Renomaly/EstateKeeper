using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>The Schedule (opened from the calendar button): lottery cycles as entry and results blocks side by side.</summary>
internal sealed partial class MainWindow
{
    private static readonly Vector4 EntryBlock = new(0.13f, 0.48f, 0.37f, 1f);
    private static readonly Vector4 ResultsBlock = new(0.50f, 0.34f, 0.18f, 1f);

    private void DrawSchedule(DateTimeOffset now)
    {
        var count = Math.Clamp(plugin.Configuration.ScheduleCycles, 2, 8);
        var cycles = plugin.Store.Clock.CyclesFrom(now, count).ToList();

        for (var i = 0; i < cycles.Count; i++)
        {
            var cycle = cycles[i];
            var title = i switch { 0 => "Current cycle", 1 => "Next cycle", _ => "Upcoming cycle" };
            var isCurrent = i == 0;
            Widgets.Card($"##cycle-{i}", Widgets.CardHeightFor(CycleContentHeight(isCurrent)), () => DrawCycle(cycle, title, isCurrent, now), scroll: false);
            ImGuiHelpers.ScaledDummy(2f);
        }

        Widgets.Hint($"All dates are in your local time zone ({LongLocal(now).Split(' ')[^1]}).");
    }

    private void DrawCycle(LotteryCycle cycle, string title, bool isCurrent, DateTimeOffset now)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, title);

        var deadline = isCurrent ? cycle.PhaseEndsAt(now) : cycle.ResultsStartAt;
        var copyLabel = isCurrent ? "Copy the current deadline" : "Copy when entries close";
        var badgeWidth = isCurrent ? Widgets.PillWidth("In progress") + ImGui.GetStyle().ItemSpacing.X : 0;
        Widgets.SameLineRight(badgeWidth + ImGui.GetFrameHeight());
        if (isCurrent)
        {
            Widgets.Pill("In progress", Theme.Entry);
            ImGui.SameLine();
        }

        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (Widgets.IconButton($"##copy-{cycle.EntryStartsAt.Ticks}", FontAwesomeIcon.Copy))
        {
            ImGui.SetClipboardText(DeadlineText(cycle, deadline));
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(copyLabel);
        }

        var spacing = 4 * ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X - spacing;
        var total = (float)(cycle.EndsAt - cycle.EntryStartsAt).TotalHours;
        var entryWidth = width * (float)(cycle.ResultsStartAt - cycle.EntryStartsAt).TotalHours / total;
        var height = BlockHeight;

        Widgets.Block(new Vector2(entryWidth, height), EntryBlock, "Entry period", Range(cycle.EntryStartsAt, cycle.ResultsStartAt));
        ImGui.SameLine(0, spacing);
        Widgets.Block(new Vector2(width - entryWidth, height), ResultsBlock, "Results period", Range(cycle.ResultsStartAt, cycle.EndsAt));

        if (isCurrent)
        {
            var phase = cycle.PhaseAt(now);
            var line = phase == LotteryPhase.Entry
                ? $"Results available in {AlertMessages.Duration(cycle.ResultsStartAt - now)}"
                : $"Results close in {AlertMessages.Duration(cycle.EndsAt - now)}";
            ImGui.TextColored(Theme.Muted, line);
        }
    }

    private static float BlockHeight => (ImGui.GetTextLineHeightWithSpacing() * 2f) + (14 * ImGuiHelpers.GlobalScale);

    /// <summary>Height of everything DrawCycle draws, so the card fits it exactly.</summary>
    private static float CycleContentHeight(bool isCurrent)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.Y;
        var height = ImGui.GetFrameHeight() + spacing + BlockHeight;
        return isCurrent ? height + spacing + ImGui.GetTextLineHeight() : height;
    }

    private static string Range(DateTimeOffset start, DateTimeOffset end)
    {
        var a = TimeZoneInfo.ConvertTime(start, TimeZoneInfo.Local);
        var b = TimeZoneInfo.ConvertTime(end, TimeZoneInfo.Local);
        return a.Month == b.Month ? $"{a.Day}–{b:d MMM}" : $"{a:d MMM} – {b:d MMM}";
    }

    private static string DeadlineText(LotteryCycle cycle, DateTimeOffset deadline)
    {
        var what = deadline == cycle.ResultsStartAt ? "FFXIV housing lottery: entries close" : "FFXIV housing lottery: results close";
        return $"{what} {LongLocal(deadline)}";
    }
}
