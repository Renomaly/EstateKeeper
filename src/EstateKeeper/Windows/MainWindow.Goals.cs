using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What the player is saving for, on House Hunt's Plan (Renomaly approved the Daylight mock-ups, 2026-12-23): a row for every
/// goal, in the order they get their gil, with what it needs and how much of that is there. A click opens a goal under its row
/// (MainWindow.GoalForm.cs), and a menu has everything else there is to do with one.
/// </summary>
internal sealed partial class MainWindow
{
    // The goal that is open under its row, and the one the player is asked about before it's deleted.
    private Guid? openGoal;
    private Guid? deletingGoal;
    private bool showFinishedGoals;

    /// <summary>The goals, from a place on the page down. Returns where they end.</summary>
    /// <param name="pen">What to write with, from the page's corner.</param>
    /// <param name="x">Where they start.</param>
    /// <param name="y">Where they start.</param>
    /// <param name="width">How wide they are.</param>
    /// <param name="now">The time.</param>
    /// <param name="state">The lottery now.</param>
    private float DrawGoals(Lettering pen, float x, float y, float width, DateTimeOffset now, LotteryState state)
    {
        const string NewGoal = "New goal";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var goals = plugin.Store.Data.Budgets;
        pen.Write(fonts.Heading, x, y, 26.4f, Theme.Pale, "What you're saving for");
        var create = false;
        if (goals.Count > 0)
        {
            ImGui.SetCursorScreenPos(pen.At(x + width, y + 13.2f) - new Vector2(Widgets.LinkWidth(NewGoal), ImGui.GetTextLineHeight() / 2));
            create = Widgets.LinkText(NewGoal);
            LightAct("new-goal");
        }

        y += 26.4f + (SmallWindow ? 7 : 10);
        if (goals.Count == 0)
        {
            const string Why = "Set a goal, such as a small house of your own or a larger plot for your Free Company. This page then says what it costs, how much of the gil is there and how to use your entries for it.";
            Widgets.Rule(pen.At(x, y), width * scale);
            y += 12;
            foreach (var line in pen.Wrap(fonts.Body, Why, width))
            {
                pen.Write(fonts.Body, x, y, 21, Theme.Text, line);
                y += 21;
            }

            y += 14;
            using var shape = new Widgets.Buttons(tall: 36);
            ImGui.SetCursorScreenPos(pen.At(x, y));
            create = Widgets.PrimaryButton(NewGoal);
            LightAct("new-goal");
            y += 36 + 18;
        }

#if TEST_COMMANDS
        Qa.TestHook.Press("plan.new-goal", ref create);
#endif
        if (create)
        {
            ImGui.OpenPopup("##new-goal");
        }

        DrawNewGoalMenu(goals);

        // Those that are over only show when the player asks for them, or when there are no others.
        var finished = saving.Goals.Where(IsOver).ToList();
        var all = finished.Count == saving.Goals.Count;
        foreach (var stand in saving.Goals.Where(g => all || showFinishedGoals || !IsOver(g)))
        {
            y = DrawGoalRow(pen, stand, x, y, width, now, state);
        }

        if (finished.Count > 0 && !all)
        {
            Widgets.Rule(pen.At(x, y), width * scale);
            ImGui.SetCursorScreenPos(pen.At(x, y + 10));
            var finishedToo = Widgets.LinkText(showFinishedGoals ? "Hide finished goals" : $"Show {Figure(finished.Count)} finished {(finished.Count == 1 ? "goal" : "goals")}");
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.finished", ref finishedToo);
#endif
            if (finishedToo)
            {
                showFinishedGoals = !showFinishedGoals;
            }

            y += 10 + 21 + 12;
        }

        return y;

        static bool IsOver(GoalStand stand) => stand.Goal.Status is GoalStatus.Completed or GoalStatus.Archived;
    }

    /// <summary>
    /// One goal: its name and where it stands, how much of its gil is there, and what it needs. The goal itself follows when
    /// it's open. Returns where it ends.
    /// </summary>
    private float DrawGoalRow(Lettering pen, GoalStand stand, float x, float y, float width, DateTimeOffset now, LotteryState state)
    {
        // Room above and below, the meter's height, and the room over and under it.
        var (above, below, meter, over, under) = Theme.Display switch
        {
            DisplayOption.Immersive => (13f, 13f, 8f, 8f, 7f),
            DisplayOption.Compact => (10f, 10f, 8f, 7f, 6f),
            _ => (8f, 7f, 6f, 5f, 5f),
        };
        const float Edge = 10, Name = 22.5f, Line = 18.9f, Tools = 40;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var goal = stand.Goal;
        var open = openGoal == goal.Id;
        var menu = $"##goal-menu-{goal.Id}";

        // What it needs, on at most two lines.
        var note = pen.Wrap(fonts.Note, GoalWords.Note(stand), width - Tools);
        if (note.Count > 2)
        {
            note = [note[0], pen.Fit(fonts.Note, string.Join(' ', note.Skip(1)), width - Tools)];
        }

        var tall = above + Name + (goal.IsActive ? over + meter + under : 2) + (note.Count * Line) + below;
        var (from, size) = (pen.At(x - Edge, y), new Vector2(width + (2 * Edge), tall) * scale);
        if (Lantern.Any)
        {
            Lantern.Spot(GoalKey(goal.Id), from, from + size);
        }

        ImGui.SetCursorScreenPos(from);
        var focused = BeginFocus(NavTarget.GoalKey(goal.Id));
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Header, Vector4.Zero).Push(ImGuiCol.HeaderHovered, Vector4.Zero).Push(ImGuiCol.HeaderActive, Vector4.Zero))
        {
            clicked = ImGui.Selectable($"##goal-{goal.Id}", open, ImGuiSelectableFlags.AllowItemOverlap, size);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.goal.{goal.Name}", ref clicked, open ? "open" : null);
#endif
        var hovered = RowPointedAt(goal.Id);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            ImGui.OpenPopup(menu);
        }

        var draw = ImGui.GetWindowDrawList();
        var menuOpen = ImGui.IsPopupOpen(menu);
        if (hovered || menuOpen)
        {
            draw.AddRectFilled(from, from + size, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.6f)), Edge * scale);
        }

        Widgets.Rule(pen.At(x, y), width * scale);
        Widgets.Outline(from, from + size, Edge * scale);

        // The name and the word at its end stand on one line.
        var top = y + above;
        var foot = top + pen.Foot(fonts.Stat, Name);
        var (word, tone) = GoalWords.State(stand);
        var end = x + width - pen.Width(fonts.Strong, word);
        pen.Stand(fonts.Strong, end, foot, Theme.Quiet(tone), word);
        pen.Stand(fonts.Stat, x, foot, goal.IsActive ? Theme.Pale : Theme.Muted, pen.Fit(fonts.Stat, goal.Name, end - 12 - x));
        if (hovered && OnRow(pen.At(end, top), pen.At(x + width, top + Name)) && GoalWords.Advice(stand, state, TimeZoneInfo.Local) is { Length: > 0 } advice)
        {
            Widgets.Tooltip(advice);
        }

        top += Name;
        if (goal.IsActive)
        {
            DrawMeter(pen, x, top + over, width, meter, stand.Progress, stand.ProgressWithDeposits, stand.State is GoalState.Ready or GoalState.Won ? Theme.Good : Theme.Plain);
            top += over + meter + under;
        }
        else
        {
            top += 2;
        }

        foreach (var line in note)
        {
            pen.Write(fonts.Note, x, top, Line, Theme.Muted, line);
            top += Line;
        }

        // The arrow says that it opens. The menu's dots come with the pointer.
        var middle = top - (Line / 2);
        var taken = false;
        pen.Icon(open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, x + width - 5, middle, 10, hovered ? Theme.Text : Theme.Faint);
        if (hovered || menuOpen || open)
        {
            ImGui.SetCursorScreenPos(pen.At(x + width - Tools + 1, middle - 12));
            var more = ImGui.InvisibleButton($"##goal-more-{goal.Id}", new Vector2(24, 24) * scale);
            HoldRow(goal.Id);
#if TEST_COMMANDS
            Qa.TestHook.Press($"plan.goal-menu.{goal.Name}", ref more);
#endif
            if (more)
            {
                ImGui.OpenPopup(menu);
            }

            taken = ImGui.IsItemHovered();
            pen.Icon(FontAwesomeIcon.EllipsisH, x + width - Tools + 13, middle, 13, taken || menuOpen ? Theme.Text : Theme.Middle);
        }

        DrawGoalMenu(menu, goal, now);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (clicked && !taken)
        {
            openGoal = open ? null : goal.Id;
        }

        y += tall;
        ImGui.SetCursorScreenPos(pen.At(x, y));
        EndFocus(focused is null ? null : (from + (new Vector2(5, 4) * scale), size.X - (10 * scale)));
        return open ? DrawGoalForm(pen, stand, x, y, width, now, state) : y;
    }

    /// <summary>A bar that says how much is there, with a paler part for what would come on top.</summary>
    /// <param name="pen">What it's measured with.</param>
    /// <param name="x">Its left end.</param>
    /// <param name="y">Its top.</param>
    /// <param name="width">Its width.</param>
    /// <param name="tall">Its height.</param>
    /// <param name="part">How much is there, 0 to 1.</param>
    /// <param name="more">How much there would be, 0 to 1.</param>
    /// <param name="ink">Its colour.</param>
    private static void DrawMeter(Lettering pen, float x, float y, float width, float tall, float part, float more, Vector4 ink)
    {
        var draw = ImGui.GetWindowDrawList();
        var round = tall * ImGuiHelpers.GlobalScale / 2;
        void Bar(float share, Vector4 colour) =>
            draw.AddRectFilled(pen.At(x, y), pen.At(x + Math.Max(tall, width * Math.Clamp(share, 0, 1)), y + tall), ImGui.GetColorU32(colour), round);

        Bar(1, Theme.Surface);
        if (more > part)
        {
            Bar(more, Theme.WithAlpha(ink, 0.35f));
        }

        if (part > 0)
        {
            Bar(part, ink);
        }
    }

    /// <summary>Everything else there is to do with a goal: its place, its state, what it leads to, and deleting it.</summary>
    private void DrawGoalMenu(string id, Budget goal, DateTimeOffset now)
    {
        using var popup = Widgets.Popup(id);
        if (!popup)
        {
            return;
        }

        var goals = plugin.Store.Data.Budgets;
        if (ImGui.Selectable(openGoal == goal.Id ? "Close" : "Open"))
        {
            openGoal = openGoal == goal.Id ? null : goal.Id;
        }

        if (goal.IsHouse && ImGui.Selectable("Plots for this goal"))
        {
            FindPlotsFor(goal);
        }

        if (goal.IsActive && goals.Count(g => g.IsActive) > 1)
        {
            Widgets.Divider();
            Place("Move up", HousingGoals.CanMove(goals, goal, up: true), () => HousingGoals.Move(goals, goal, up: true));
            Place("Move down", HousingGoals.CanMove(goals, goal, up: false), () => HousingGoals.Move(goals, goal, up: false));
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("The goals get your gil in this order.");
            }
        }

        Widgets.Divider();
        switch (goal.Status)
        {
            case GoalStatus.Active:
                Status("Pause", GoalStatus.Paused);
                Status("Mark as done", GoalStatus.Completed);
                Status("Archive", GoalStatus.Archived);
                break;
            case GoalStatus.Paused:
                Status("Resume", GoalStatus.Active);
                Status("Mark as done", GoalStatus.Completed);
                Status("Archive", GoalStatus.Archived);
                break;
            case GoalStatus.Completed:
                Status("Save for it again", GoalStatus.Active);
                Status("Archive", GoalStatus.Archived);
                break;
            default:
                Status("Save for it again", GoalStatus.Active);
                break;
        }

        Widgets.Divider();
        var next = goals.FirstOrDefault(g => g.Id == goal.NextGoalId);
        using (var after = ImRaii.Menu($"After this: {next?.Name ?? "nothing"}"))
        {
            if (after)
            {
                DrawNextGoals(goals, goal);
            }
        }

        Widgets.Divider();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Lost))
        {
            if (ImGui.Selectable("Delete this goal…"))
            {
                deletingGoal = goal.Id;
            }
        }

        void Place(string label, bool can, Action move)
        {
            if (ImGui.Selectable(label, false, can ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
            {
                move();
                GoalsChanged();
            }
        }

        void Status(string label, GoalStatus status)
        {
            if (ImGui.Selectable(label))
            {
                SetGoalStatus(goal, status, now);
            }
        }
    }

    private void SetGoalStatus(Budget goal, GoalStatus status, DateTimeOffset now)
    {
        HousingGoals.SetStatus(plugin.Store.Data.Budgets, goal, status, now);
        if (status is GoalStatus.Completed or GoalStatus.Archived && openGoal == goal.Id)
        {
            openGoal = null;
        }

        GoalsChanged();
    }

    /// <summary>The goals that can follow a goal, such as a large Free Company house after a small one.</summary>
    private void DrawNextGoals(List<Budget> goals, Budget goal)
    {
        if (ImGui.MenuItem("Nothing", string.Empty, goal.NextGoalId is null))
        {
            HousingGoals.LeadTo(goals, goal, null);
            GoalsChanged();
        }

        foreach (var other in goals.Where(g => g.Id != goal.Id))
        {
            // A goal follows one goal only: picking one that already follows another moves it here.
            var allowed = HousingGoals.CanLeadTo(goals, goal, other);
            var before = HousingGoals.LeadingTo(goals, other) is { } b && b.Id != goal.Id ? b : null;
            if (ImGui.MenuItem($"{other.Name}##leads-{other.Id}", before is null ? string.Empty : $"now after {before.Name}", other.Id == goal.NextGoalId, allowed))
            {
                HousingGoals.LeadTo(goals, goal, other);
                GoalsChanged();
            }

            if (before is not null && allowed && ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{other.Name} follows {before.Name} now. Pick it and it follows this goal instead.");
            }
        }
    }

    /// <summary>The kinds of goal there are.</summary>
    private void DrawNewGoalMenu(List<Budget> goals)
    {
        using var popup = Widgets.Popup("##new-goal");
        if (!popup)
        {
            return;
        }

        Budget? created = null;
        foreach (var buyer in Enum.GetValues<BuyerType>())
        {
            Widgets.GroupName(buyer == BuyerType.Personal ? "A house of your own" : "A house for the Free Company");
            foreach (var size in Enum.GetValues<PlotSize>())
            {
                if (ImGui.Selectable($"{size}##new-{buyer}-{size}"))
                {
                    created = HousingGoals.Create(size, buyer);
                }
            }

            Widgets.Divider();
        }

        if (ImGui.Selectable("An apartment##new-apartment"))
        {
            created = HousingGoals.Create(null, BuyerType.Personal);
        }

        if (created is null)
        {
            return;
        }

        goals.Add(created);
        if (!goals.Any(g => g.Primary && g.IsActive) && HousingGoals.PrimaryOf(goals) is { } first)
        {
            HousingGoals.SetPrimary(goals, first);
        }

        HousingGoals.AdoptLooseItems(goals, plugin.Store.Data.Wishlist);
        GoalsChanged();

        // The entry plans below are for the goal that was just added. An opened goal would push them out of sight, so a house
        // stays closed. An apartment has none, and opens.
        openGoal = created.IsHouse ? null : created.Id;
        entriesGoal = created.IsHouse ? created.Id : entriesGoal;
        if (page == MainTab.Planner)
        {
            Navigate(new NavTarget(MainTab.Planner, NavTarget.GoalKey(created.Id)));
        }
    }

    /// <summary>Asks before a goal is deleted, and offers to archive it instead.</summary>
    private void DrawDeleteGoal(DateTimeOffset now)
    {
        const string PopupId = "Delete goal?##delete-goal";
        if (deletingGoal is not null && !Question.IsOpen(PopupId))
        {
            Question.Open(PopupId);
        }

        var open = true;
        using var question = Question.Ask(PopupId, "Delete this goal?", 440, ref open);
        if (!question)
        {
            if (!open)
            {
                deletingGoal = null;
            }

            return;
        }

        var data = plugin.Store.Data;
        if (data.Budgets.FirstOrDefault(g => g.Id == deletingGoal) is not { } goal)
        {
            deletingGoal = null;
            Question.Close();
            return;
        }

        var projects = data.DecorProjects.Count(p => p.GoalId == goal.Id);
        Question.Tell($"{goal.Name} goes for good, with its costs and wishes."
            + (projects == 0 ? string.Empty : projects == 1 ? " Its project stays, without a goal." : $" Its {projects} projects stay, without a goal."));

        // To archive it is the gentler choice, so that's the one in yellow.
        var archives = goal.Status != GoalStatus.Archived;
        if (archives)
        {
            Question.Explain("Archived, it no longer counts, and you can save for it again later.");
        }

        var answer = archives
            ? Question.Answers(("Cancel", Answer.Plain), ("Delete permanently", Answer.Stop), ("Archive instead", Answer.Next))
            : Question.Answers(("Cancel", Answer.Plain), ("Delete permanently", Answer.Stop));
        switch (answer)
        {
            case null:
                return;
            case 1:
                HousingGoals.Remove(data.Budgets, goal, now);
                DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist, data.Budgets.Select(g => g.Id));
                HousingGoals.AdoptLooseItems(data.Budgets, data.Wishlist);
                openGoal = openGoal == goal.Id ? null : openGoal;
                GoalsChanged();
                break;
            case 2:
                SetGoalStatus(goal, GoalStatus.Archived, now);
                break;
        }

        deletingGoal = null;
        Question.Close();
    }
}
