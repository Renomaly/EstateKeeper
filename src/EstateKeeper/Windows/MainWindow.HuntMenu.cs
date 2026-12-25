using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What House Hunt's first page opens: the plots a character can pick from, and who enters for a goal (Renomaly approved
/// the Daylight mock-ups, 2026-12-23).
/// </summary>
internal sealed partial class MainWindow
{
    // How many plots the list has. The Plots page has them all.
    private const int HuntPicks = 5;

    // The plots in the open list, worked out again with the page.
    private (ulong Who, long At, IReadOnlyList<(HuntPlot Plot, HuntRead Read)> List) huntPicks = (0, long.MinValue, []);

    /// <summary>Picks a plot for a character, who then enters for that goal.</summary>
    private void ChooseHuntPlot(Budget? goal, ulong who, LivePlot plot)
    {
        var now = DateTimeOffset.UtcNow;
        plugin.Store.Choices.Choose(who, plot, goal?.Id, PlotChoices.PeriodFor(plugin.Store.Clock.StateAt(now)), now);
        if (goal is not null)
        {
            HuntBoard.SetEntering(plugin.Store.Data.Budgets, goal, who, true);
        }

        HuntChanged();
    }

    private void SetHuntEntering(Budget goal, ulong who, bool enters, LotteryState state)
    {
        HuntBoard.SetEntering(plugin.Store.Data.Budgets, goal, who, enters);
        if (!enters)
        {
            plugin.Store.Choices.Clear(who, PlotChoices.PeriodFor(state));
        }

        HuntChanged();
    }

    /// <summary>The plots with the best chance for a character, and what else can be done about their entry.</summary>
    private void DrawHuntPicker(HuntCell cell, LotteryState state)
    {
        var row = cell.Row!;
        using var popup = Widgets.Popup($"##hunt-pick-{row.CharacterId}");
        if (!popup || huntFrom is not { } from)
        {
            return;
        }

        var goal = cell.Group.Goal;
        if (huntPicks.Who != row.CharacterId || huntPicks.At != huntAt)
        {
            var now = DateTimeOffset.UtcNow;
            huntPicks = (row.CharacterId, huntAt, [.. hunt.PlotsFor(from, goal, row.CharacterId).Take(HuntPicks).Select(p => (p, ReadHunt(p, row.CharacterId, row.Suggested || row.Plot?.Key != p.Key, now)))]);
        }

        const float wide = 350;
        var scale = ImGuiHelpers.GlobalScale;
        Widgets.Heading($"A plot for {row.First}");
        ImGui.Dummy(new Vector2(wide * scale, 2 * scale));
        if (huntPicks.List.Count == 0)
        {
            using var font = Theme.Fonts.Note.Push();
            Widgets.WrappedText(Theme.Muted, row.News == PlotNews.Known ? $"{HuntWords.NoPlot(row, goal is not null)} right now." : HuntWords.NoPlotYet(row, goal is not null));
        }

        foreach (var (plot, read) in huntPicks.List)
        {
            if (DrawHuntPick(plot, read, row.Plot?.Key == plot.Key && !row.Suggested, wide) && plot.Live is { } live)
            {
                ChooseHuntPlot(goal, row.CharacterId, live);
                ImGui.CloseCurrentPopup();
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Divider();
        ImGuiHelpers.ScaledDummy(2f);
        if (row.Plot is { } own && ImGui.Selectable($"See {HousingInfo.Address(own.District, own.Ward, own.Number)}"))
        {
            Navigate(NavTarget.Plot(own.World, own.District, own.Ward, own.Number));
        }

        if (ImGui.Selectable(goal is null ? "All plots" : "All plots for this goal"))
        {
            if (goal is null)
            {
                OpenAllPlots();
            }
            else
            {
                FindPlotsFor(goal);
            }
        }

        if (row.Step == HuntStep.ToEnter && ImGui.Selectable("Take the choice back"))
        {
            plugin.Store.Choices.Clear(row.CharacterId, PlotChoices.PeriodFor(state));
            HuntChanged();
        }

        if (goal is not null && ImGui.Selectable($"{row.First} doesn't enter for this"))
        {
            SetHuntEntering(goal, row.CharacterId, false, state);
        }
    }

    /// <summary>One plot in the list: where it is, its size, price and entries, and the chance. Returns true when it's clicked.</summary>
    private bool DrawHuntPick(HuntPlot plot, HuntRead read, bool chosen, float wide)
    {
        const float tall = 46;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##hunt-plot-{plot.Key}", new Vector2(wide, tall) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"hunt.plot.{HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Number)}", ref clicked, chosen ? "chosen" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        if (hovered || chosen)
        {
            draw.AddRectFilled(pen.At(-8, 0), pen.At(wide + 8, tall), ImGui.GetColorU32(chosen ? Theme.Surface2 : Theme.WithAlpha(Theme.Surface2, 0.6f)), 10 * scale);
        }

        Widgets.Outline(pen.At(-8, 0), pen.At(wide + 8, tall), 10 * scale);
        DrawRowPicture(plot.District, pen.At(0, (tall - 32) / 2), new Vector2(51, 32));
        var end = DrawHuntChance(pen, fonts.Stat, wide, 0, tall, read, HuntAlign.Right);
        var after = pen.Write(fonts.Strong, 62, 3, 21, Theme.Text, HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Number));
        AddressTip(pen.At(62, 3), pen.At(after, 24), plot.District, plot.Ward, plot.Number);
        if (chosen)
        {
            pen.Icon(FontAwesomeIcon.Check, after + 13, 14, 11, Theme.Good);
        }

        var words = $"{plot.Size}, {Gil.Short(plot.Price)}, {read.Count}";
        pen.Write(fonts.Note, 62, 23.5f, 18.9f, Theme.Muted, pen.Fit(fonts.Note, [.. read.Age.Select(a => $"{words}, {a}"), words], end - 10 - 62));
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    /// <summary>Who enters for a goal, and the ways to its plots and its plan.</summary>
    private void DrawHuntGoalMenu(HuntGroup group, string id)
    {
        using var popup = Widgets.Popup(id);
        if (!popup || group.Goal is not { } goal)
        {
            return;
        }

        var state = plugin.Store.Clock.StateAt(DateTimeOffset.UtcNow);
        Widgets.Heading("Who enters for this");
        ImGuiHelpers.ScaledDummy(2f);
        if (group.Rows.Count + group.Others.Count == 0)
        {
            Widgets.Note("None of your characters can enter for this one.");
        }

        foreach (var (who, name, entered, enters) in group.Rows.Select(r => (r.CharacterId, r.Name, Entered: r.Entry is not null, Enters: true))
            .Concat(group.Others.Select(c => (c.ContentId, c.Name, Entered: false, Enters: false))))
        {
            var on = enters;
            bool ticked;
            using (ImRaii.Disabled(entered))
            {
                ticked = Widgets.Checkbox($"{name}##hunt-enters-{who}", ref on);
#if TEST_COMMANDS
                Qa.TestHook.Press($"hunt.enters.{name.Split(' ')[0]}", ref ticked, enters ? "ticked" : null);
#endif
            }

            if (ticked)
            {
                SetHuntEntering(goal, who, !enters, state);
            }

            if (entered)
            {
                // Smaller letters that stand on the same line as the name.
                const string Words = "has entered";
                var (line, scale) = (ImGui.GetItemRectSize().Y, ImGuiHelpers.GlobalScale);
                ImGui.SameLine();
                var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                pen.Stand(plugin.Fonts.Note, 0, pen.Foot(plugin.Fonts.Body, line / scale), Theme.Muted, Words);
                ImGui.Dummy(new Vector2(pen.Width(plugin.Fonts.Note, Words) * scale, line));
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Divider();
        ImGuiHelpers.ScaledDummy(2f);
        if (ImGui.Selectable("Plots for this goal"))
        {
            FindPlotsFor(goal);
        }

        if (page != MainTab.Planner && ImGui.Selectable("Open this goal in Plan"))
        {
            Navigate(NavTarget.Goal(goal.Id));
        }
    }
}
