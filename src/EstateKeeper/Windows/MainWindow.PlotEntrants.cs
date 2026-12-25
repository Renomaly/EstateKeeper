using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// "Who enters here" in a plot's details, which took the entry simulator's place (Renomaly approved the Daylight mock-ups,
/// 2026-12-23): a tick for every character on the plot's world, with the chance each of them has, and the entries of other
/// Free Company members.
/// </summary>
internal sealed partial class MainWindow
{
    // How wide the list's rows are, at 100% UI scale.
    private const float EntrantsWide = 370;

    // The card whose list is open, and the one whose icon was clicked meanwhile.
    private string? cardEntrants;
    private string? nextEntrants;

    // The characters in the open list, worked out again with the page.
    private (string Plot, long At, IReadOnlyList<(EntrantOption Who, HuntRead Read)> List) plotEntrants = (string.Empty, long.MinValue, []);

    /// <summary>The list itself. Its button opens it.</summary>
    /// <param name="live">The plot, while it's for sale.</param>
    /// <param name="period">The start of the entry period it can be entered in, or null when it can't.</param>
    /// <param name="now">The time.</param>
    private void DrawPlotEntrants(LivePlot? live, DateTimeOffset? period, DateTimeOffset now)
    {
        using var popup = Widgets.Popup("##enters");
        if (!popup)
        {
            return;
        }

        if (live is null || period is not { } start || huntFrom is not { } from)
        {
            // Entries closed while it was open.
            ImGui.CloseCurrentPopup();
            return;
        }

        const float wide = EntrantsWide;
        var scale = ImGuiHelpers.GlobalScale;
        var store = plugin.Store;
        var thisLottery = start == from.Now.Cycle.EntryStartsAt;
        var plot = HuntPlot.Of(live);
        if (plotEntrants.Plot != plot.Key || plotEntrants.At != huntAt)
        {
            plotEntrants = (plot.Key, huntAt, [.. PlotEntrants.For(from, live, start).Select(who => (who, ReadHunt(plot, who.CharacterId, !who.Here, now)))]);
        }

        Widgets.Heading("Who enters here");
        Widgets.Note(thisLottery ? $"Entries close {LongLocal(from.Now.Cycle.ResultsStartAt)}." : $"This is for the next lottery, from {LongLocal(start)}.");
        ImGui.Dummy(new Vector2(wide * scale, 2 * scale));
        var list = plotEntrants.List;
        if (list.Count == 0)
        {
            Widgets.WrappedText(Theme.Muted, store.Characters.All.Count == 0
                ? "EstateKeeper meets your characters as you log in with them."
                : $"None of your characters lives on {live.World}, so none of them can enter.");
        }

        foreach (var (who, read) in list)
        {
            if (!DrawEntrant(who, read, wide))
            {
                continue;
            }

            if (who.Here)
            {
                store.Choices.Clear(who.CharacterId, start);
            }
            else
            {
                store.Choices.Choose(who.CharacterId, live, who.Goal?.Id, start, now);
                if (who.Goal is { } enters)
                {
                    HuntBoard.SetEntering(store.Data.Budgets, enters, who.CharacterId, true);
                }
            }

            HuntChanged();
        }

        if (thisLottery)
        {
            DrawOtherEntrants(live, list, wide, now);
        }

        var goal = list.Select(e => e.Who.Goal).FirstOrDefault(g => g is not null);
        if (thisLottery || goal is not null)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.Divider();
            ImGuiHelpers.ScaledDummy(2f);
        }

        if (thisLottery && ImGui.Selectable("Record an entry"))
        {
            // EstateKeeper records the ones made at the placard by itself, so this is for one that it missed.
            draft = EntryDraft.For(plugin, LoggedInCharacter);
            (draft.World, draft.District, draft.Ward, draft.Plot) = (live.World, live.District, live.Ward, live.Plot);
            draft.Buyer = ToPlacard(live).DefaultBuyer;
            entryError = null;
            Navigate(NavTarget.Open(MainTab.Overview));
        }

        if (goal is not null && ImGui.Selectable("Open the goal in Plan"))
        {
            Navigate(NavTarget.Goal(goal.Id));
        }
    }

    /// <summary>Gets the start of the entry period a card's plot can be entered in, or null when who enters for it can't change.</summary>
    private DateTimeOffset? CardPeriodOf(Opportunity o, DateTimeOffset now) =>
        huntFrom is null ? null : PlotEntrants.PeriodOf(StatusOf(o, now), plugin.Store.Clock.StateAt(now));

    /// <summary>
    /// Who enters, on a plot's card: an icon that opens the same list as in its details (Renomaly chose "Only an icon",
    /// 2026-12-25). The card's badge says who it is.
    /// </summary>
    /// <param name="live">The plot.</param>
    /// <param name="period">The start of the entry period it can be entered in.</param>
    /// <param name="key">The plot's key.</param>
    /// <param name="size">How large the button is, at 100% UI scale.</param>
    /// <param name="now">The time.</param>
    private void DrawCardEntrants(LivePlot live, DateTimeOffset period, string key, Vector2 size, DateTimeOffset now)
    {
        var said = HuntWords.Enters(plotTies.GetValueOrDefault(PlotSpot.Of(live).HuntKey) ?? []);
        var clicked = DrawPlotIcon(ImGui.GetCursorScreenPos(), $"card-enters-{key}", said is null ? FontAwesomeIcon.UserPlus : FontAwesomeIcon.UserCheck, size, Theme.Text, false);
        var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        Widgets.HoverTip(said is { } who ? $"{who.Words}\nClick to change who enters here." : "Who enters here\nPick the characters who enter for this plot, and see the odds.");


        // A click beside an open list only closes it, and ImGui does that at the end of the frame. One on another card's icon
        // opens the list of that card in the next frame.
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.IsMouseHoveringRect(from, to) && !ImGui.IsPopupOpen("##enters")
            && cardEntrants is { } other && other != key && ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopup) && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByPopup))
        {
            nextEntrants = key;
        }
        else if (clicked || (nextEntrants == key && !ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
        {
            nextEntrants = null;
            ImGui.OpenPopup("##enters");
        }

        cardEntrants = ImGui.IsPopupOpen("##enters") ? key : cardEntrants == key ? null : cardEntrants;

        // The list ends where its button does, under it, or over it where the screen ends first.
        var scale = ImGuiHelpers.GlobalScale;
        var screen = ImGui.GetWindowViewport();
        var below = screen.WorkPos.Y + screen.WorkSize.Y - to.Y;
        var above = from.Y - screen.WorkPos.Y;
        var up = below < 420 * scale && above > below;
        var wide = (EntrantsWide * scale) + (ImGui.GetStyle().WindowPadding.X * 2);
        var right = Math.Max(to.X, screen.WorkPos.X + wide + (8 * scale));
        ImGui.SetNextWindowPos(new Vector2(right, up ? from.Y - (6 * scale) : to.Y + (6 * scale)), ImGuiCond.Appearing, new Vector2(1, up ? 1 : 0));
        DrawPlotEntrants(live, period, now);
    }

    /// <summary>A character in the list: a tick, the name with how they stand under it, and their own chance. Returns true when it's clicked.</summary>
    private bool DrawEntrant(EntrantOption who, HuntRead read, float wide)
    {
        const float tall = 46;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var clicked = ImGui.InvisibleButton($"##entrant-{who.CharacterId}", new Vector2(wide, tall) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"plots.entrant.{who.First}", ref clicked, who.Stand.ToString());
#endif
        clicked &= !who.Settled;
        var hovered = ImGui.IsItemHovered();
        if (hovered && !who.Settled)
        {
            draw.AddRectFilled(pen.At(-8, 0), pen.At(wide + 8, tall), ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface2, 0.6f)), 10 * scale);
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(pen.At(-8, 0), pen.At(wide + 8, tall), 10 * scale);
        using (Dalamud.Interface.Utility.Raii.ImRaii.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * 0.5f, who.Settled))
        {
            Widgets.Tick(pen.At(0, (tall - 18) / 2), 18 * scale, who.Here, hovered && !who.Settled);
        }

        var (words, tone) = HuntWords.Stand(who);
        var end = who.Stand == EntrantStand.EnteredElsewhere || read.Chance is null ? wide : DrawHuntChance(pen, fonts.Stat, wide, 0, tall, read, HuntAlign.Right) - 10;
        pen.Write(fonts.Strong, 30, 3, 21, Theme.Text, pen.Fit(fonts.Strong, who.Name, end - 30));
        pen.Write(fonts.Note, 30, 23.5f, 18.9f, Theme.Of(tone), pen.Fit(fonts.Note, words, end - 30));
        if (hovered && !(read.About is not null && ImGui.GetMousePos().X > pen.At(end, 0).X))
        {
            List<string> about = [];
            if (who.Stand == EntrantStand.EnteredElsewhere)
            {
                about.Add("Nobody can enter twice in a lottery.");
            }
            else if (who.Stand == EntrantStand.ChosenElsewhere)
            {
                about.Add($"Pick this plot and {who.First} enters here instead.");
            }

            if (who.Goal is { } goal)
            {
                about.Add($"For your goal: {goal.Name}");
            }

            if (who.Moves is { } home)
            {
                about.Add($"A win moves {who.First}'s house here from {HomeText.Name(home)}.");
            }

            if (about.Count > 0)
            {
                Widgets.Tooltip(string.Join('\n', about));
            }
        }

        return clicked;
    }

    /// <summary>How many other members of the Free Company enter here, and the chance that one of all these entries wins.</summary>
    private void DrawOtherEntrants(LivePlot live, IReadOnlyList<(EntrantOption Who, HuntRead Read)> list, float wide, DateTimeOffset now)
    {
        var store = plugin.Store;
        var others = store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now)?.Planned ?? 0;
        var scale = ImGuiHelpers.GlobalScale;
        if (live.AllowsFreeCompany || others > 0)
        {
            var right = ImGui.GetCursorPosX() + (wide * scale);
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, "Other members entering");
            Widgets.HoverTip("Free Company members who enter here too, besides your own characters. Whoever of them wins, the plot is the Free Company's.");
            ImGui.SameLine(right - Widgets.StepperWidth(others));
            if (Widgets.Stepper("others", ref others, 0, 60, inForm: true))
            {
                store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Planned = others;
                store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
                HuntChanged();
            }
        }

        // One character's own chance is beside their name.
        if (OutlookOf(live, now) is { Yours.Total: > 1 } outlook && outlook.ProjectedChance is { } together)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            pen.Write(plugin.Fonts.Body, 0, 0, 30, Theme.Text, $"One of these {Figure(outlook.Yours.Total)} entries wins");
            pen.Right(plugin.Fonts.Stat, wide, 0, 30, Theme.Text, OddsFormat.Percent(together));
            ImGui.Dummy(new Vector2(wide, 30) * scale);
        }
    }
}
