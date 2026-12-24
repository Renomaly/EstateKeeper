using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>All dates, opened from This cycle: lottery cycles as entry and results blocks side by side.</summary>
internal sealed partial class MainWindow
{
    private void DrawAllDates(DateTimeOffset now)
    {
        DrawBackToHunt();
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

        Widgets.Hint($"All dates are in your computer's time zone, {ZoneName(TimeZoneInfo.Local.GetUtcOffset(now))}.");
    }

    // "UTC+11" or "UTC+9:30": Windows' own names for the zones are long, and different in every language.
    private static string ZoneName(TimeSpan offset)
    {
        var size = offset.Duration();
        return offset == TimeSpan.Zero ? "UTC" : $"UTC{(offset < TimeSpan.Zero ? "-" : "+")}{size.Hours}{(size.Minutes == 0 ? string.Empty : $":{size.Minutes:00}")}";
    }

    private void DrawCycle(LotteryCycle cycle, string title, bool isCurrent, DateTimeOffset now)
    {
        ImGui.AlignTextToFramePadding();
        Widgets.Name(title);

        var deadline = isCurrent ? cycle.PhaseEndsAt(now) : cycle.ResultsStartAt;
        var copyLabel = isCurrent ? "Copy the current deadline" : "Copy when entries close";
        var badgeWidth = isCurrent ? Widgets.PillWidth("In progress") + ImGui.GetStyle().ItemSpacing.X : 0;
        Widgets.SameLineRight(badgeWidth + ImGui.GetFrameHeight());
        if (isCurrent)
        {
            Widgets.Pill("In progress", Theme.PhaseColor(cycle.PhaseAt(now)));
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

        // Green while entries are open, and light blue for the ones that open later.
        var entry = now < cycle.EntryStartsAt ? Theme.Shop : Theme.PhaseColor(cycle.PhaseAt(now));
        Widgets.Block(new Vector2(entryWidth, height), entry, "Entry period", Range(cycle.EntryStartsAt, cycle.ResultsStartAt));
        ImGui.SameLine(0, spacing);
        Widgets.Block(new Vector2(width - entryWidth, height), Theme.PhaseColor(LotteryPhase.Results), "Results period", Range(cycle.ResultsStartAt, cycle.EndsAt));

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
