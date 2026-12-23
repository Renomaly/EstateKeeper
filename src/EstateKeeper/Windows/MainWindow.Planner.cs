using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// Planner tab: housing goals, each run like a project. A goal (say, a large FC house) has a card with its progress
/// and a menu, and four sections: Summary (preferences, the goal's path and goals sharing its gil), Finances,
/// Furnishings and Strategy. Goals can be primary or secondary, paused, completed or archived, and lead to one another.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] GoalSections = ["Summary", "Finances", "Furnishings", "Strategy"];
    private int goalSection;

    // Whether "Gil by character" is open.
    private bool gilOpen;
    private Guid? selectedGoal;
    private Guid? deletingGoal;
    private bool showFinishedGoals;

    private void DrawPlanner(DateTimeOffset now, LotteryState state)
    {
        var goals = plugin.Store.Data.Budgets;

        const string NewGoal = "New goal";
        bool create;
        if (goals.Count == 0)
        {
            Widgets.Hint("Set a housing goal, such as a personal medium house or a small house for your Free Company. EstateKeeper then tracks the gil it needs, the furnishings you want for it, which plots to enter and, if it replaces a house you own, what the move costs.");
            ImGuiHelpers.ScaledDummy(4f);
            create = Widgets.PrimaryButton(NewGoal);
        }
        else
        {
            Widgets.Heading("What you're saving for");
            var middle = ImGui.GetItemRectMin().Y + (ImGui.GetItemRectSize().Y / 2);
            Widgets.SameLineRight(Widgets.LinkWidth(NewGoal));
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, middle - (ImGui.GetTextLineHeight() / 2)));
            create = Widgets.LinkText(NewGoal);
        }

        if (create)
        {
            ImGui.OpenPopup("##new-goal");
        }

        DrawNewGoalMenu(goals);
        if (goals.Count == 0)
        {
            return;
        }

        // Active goals first (primary leading), then paused; completed and archived only when asked for.
        var finished = goals.Where(g => g.Status is GoalStatus.Completed or GoalStatus.Archived).ToList();
        var shown = HousingGoals.Active(goals)
            .Concat(goals.Where(g => g.Status == GoalStatus.Paused))
            .Concat(showFinishedGoals ? finished : [])
            .ToList();
        if (shown.Count == 0)
        {
            shown = [.. finished];
        }

        var goal = shown.FirstOrDefault(g => g.Id == selectedGoal) ?? shown[0];
        ImGuiHelpers.ScaledDummy(2f);
        DrawGoalPicker(shown, ref goal);
        if (finished.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            if (Widgets.Checkbox($"Show completed and archived goals ({finished.Count})##finished-goals", ref showFinishedGoals))
            {
                selectedGoal = goal.Id;
            }

            ImGui.PopStyleColor();
        }

        ImGuiHelpers.ScaledDummy(4f);
        // A later step on a goal path is measured on the gil left after the earlier steps, with its relocation credit
        // and without a second permit (audit 2026-12-20). "own" keeps the goal's plain figures for spendable gil.
        var own = OwnStatus(goal);
        var path = PathPlanOf(goals, goal);
        var status = GoalPathMath.StatusOnPath(own, path.StepOf(goal));
        var focused = BeginFocus(Core.Dashboard.NavTarget.GoalKey(goal.Id));
        DrawGoalCard(goals, goal, status, own, path, now);
        EndFocus(focused);
        if (DrawDeleteGoal(goals, now))
        {
            return;
        }

        if (editingBudget == goal.Id)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawBudgetEditor(goal);
            if (Widgets.Button("Done##goal-done"))
            {
                editingBudget = null;
                plugin.Store.Save();
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        ImGuiHelpers.ScaledDummy(4f);
        goalSection = Math.Clamp(goalSection, 0, GoalSections.Length - 1);
        Widgets.UnderlineTabs("goal-sections", GoalSections, ref goalSection);
        ImGuiHelpers.ScaledDummy(2f);
        switch (goalSection)
        {
            case 0: DrawGoalSummary(goals, goal, own, status, path, state, now); break;
            case 1: DrawGoalBudget(now, goal, status, own, path); break;
            case 2: DrawGoalFurnishings(goal); break;
            default: DrawEntryPlanner(now, state, goal); break;
        }
    }

    /// <summary>A goal's own status, measured against all the gil its characters have.</summary>
    private BudgetStatus OwnStatus(Budget goal) =>
        BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.Holding(DateTimeOffset.UtcNow), HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist), plugin.WishCost);

    /// <summary>The goal's path costed in order: each step after the ones before it, relocation credit taken off.</summary>
    private GoalPathPlan PathPlanOf(IEnumerable<Budget> goals, Budget goal) =>
        GoalPathMath.Plan(HousingGoals.Path(goals, goal), OwnStatus, plugin.Store.Data.Relocations);

    /// <summary>A path step's state in a few words: Completed, Ready, "N to go" and so on.</summary>
    private static (string Text, Vector4 Color) StepState(PathStep step) => step.Goal.Status switch
    {
        GoalStatus.Completed => ("Completed", Theme.Entry),
        GoalStatus.Archived => ("Archived", Theme.Faint),
        GoalStatus.Paused => ("Paused", Theme.Muted),
        _ => step.Funding switch
        {
            Funding.FullyFunded => ("Ready", Theme.Entry),
            Funding.FundedIfRefunded => ("Ready if refunded", Theme.Results),
            _ => ($"{Gil.Short(step.Shortfall)} to go", Theme.Results),
        },
    };

    /// <summary>Picks the goal to show: buttons for a few goals, a dropdown for many.</summary>
    private void DrawGoalPicker(List<Budget> shown, ref Budget goal)
    {
        if (shown.Count <= 1)
        {
            return;
        }

        if (shown.Count <= 3 && shown.Sum(g => ImGui.CalcTextSize(GoalLabel(g)).X + 30) < ImGui.GetContentRegionAvail().X)
        {
            var index = shown.IndexOf(goal);
            if (Widgets.UnderlineTabs("goals", shown.Select(GoalLabel).ToList(), ref index))
            {
                goal = shown[index];
                selectedGoal = goal.Id;
            }

            return;
        }

        ImGui.SetNextItemWidth(-1);
        using var combo = Widgets.Combo("##goal-picker", GoalLabel(goal));
        if (!combo)
        {
            return;
        }

        foreach (var g in shown)
        {
            if (ImGui.Selectable($"{GoalLabel(g)}##pick-{g.Id}", g.Id == goal.Id))
            {
                goal = g;
                selectedGoal = g.Id;
            }
        }
    }

    private static string GoalLabel(Budget goal) => goal.Status switch
    {
        GoalStatus.Paused => $"{goal.Name} (paused)",
        GoalStatus.Completed => $"{goal.Name} (completed)",
        GoalStatus.Archived => $"{goal.Name} (archived)",
        _ => goal.Primary ? $"{goal.Name} ★" : goal.Name,
    };

    private void DrawNewGoalMenu(List<Budget> goals)
    {
        using var popup = Widgets.Popup("##new-goal");
        if (!popup)
        {
            return;
        }

        Budget? created = null;
        foreach (var buyer in new[] { BuyerType.Personal, BuyerType.FreeCompany })
        {
            ImGui.TextColored(Theme.Faint, buyer == BuyerType.Personal ? "Personal house" : "Free Company house");
            foreach (var size in Enum.GetValues<PlotSize>())
            {
                if (ImGui.Selectable($"{size}##new-{buyer}-{size}"))
                {
                    created = HousingGoals.Create(size, buyer);
                }
            }

            Widgets.Divider();
        }

        if (ImGui.Selectable("Apartment##new-apartment"))
        {
            created = HousingGoals.Create(null, BuyerType.Personal);
        }

        if (created is not null)
        {
            goals.Add(created);
            selectedGoal = created.Id;
            editingBudget = created.Id;
            goalSection = 0;
            if (!goals.Any(g => g.Primary && g.IsActive) && HousingGoals.PrimaryOf(goals) is { } primary)
            {
                HousingGoals.SetPrimary(goals, primary);
            }

            HousingGoals.AdoptLooseItems(goals, plugin.Store.Data.Wishlist);
            HuntChanged();
        }
    }

    /// <summary>
    /// The goal card: what it is, gil have and need with a progress bar, what's left, and spendable gil kept apart
    /// from lottery deposits. The ••• menu holds everything you can do with the goal.
    /// </summary>
    /// <summary>
    /// The goal card (Renomaly approved planner-tight-concept.png, 2026-12-14): name and summary with spendable gil and
    /// lottery deposits beside them, then "49.2M of 53M gil, 93%" and the bar, with a calm status pill.
    /// </summary>
    private void DrawGoalCard(List<Budget> goals, Budget goal, BudgetStatus status, BudgetStatus own, GoalPathPlan path, DateTimeOffset now)
    {
        // Goals on the same path are explained by the path itself; only other goals "share this gil".
        var competing = goal.IsActive ? HousingGoals.Competing(goals, goal, plugin.Store.Characters.All).Where(g => path.StepOf(g) is null).ToList() : [];
        var number = path.NumberOf(goal);
        var funded = status.Funding == Funding.FullyFunded;
        var finished = goal.Status is GoalStatus.Completed or GoalStatus.Archived;
        var color = goal.IsActive ? funded ? Theme.Good : Theme.Plain : Theme.Faint;

        AutoCard($"##goal-{goal.Id}", Theme.Surface, () =>
        {
            var style = ImGui.GetStyle();
            var scale = ImGuiHelpers.GlobalScale;

            // Title: name, Primary, "step 1 of 2", then size, world, ownership and purchase. State pill and ••• right.
            Widgets.IconTile(goal.IsHouse ? FontAwesomeIcon.Home : FontAwesomeIcon.Building, color);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - style.ItemSpacing.X);
            Widgets.Name(goal.Name);
            var pill = goal.Status switch
            {
                GoalStatus.Paused => ("Paused", Theme.Muted),
                GoalStatus.Completed => ("Completed", Theme.Entry),
                GoalStatus.Archived => ("Archived", Theme.Faint),
                _ => goal.Primary || HousingGoals.PrimaryOf(goals) == goal ? ("Primary", Theme.Accent) : ("Secondary", Theme.Muted),
            };
            Widgets.Beside(Widgets.PillWidth(pill.Item1) + ImGui.GetFrameHeight());
            Widgets.Pill(pill.Item1, pill.Item2);
            if (path.IsSequential && number > 0)
            {
                var step = $"step {number} of {path.Steps.Count}";
                Widgets.Beside(ImGui.CalcTextSize(step).X + ImGui.GetFrameHeight(), 6 * scale);
                ImGui.TextColored(Theme.Faint, step);
            }

            ImGui.TextColored(Theme.Muted, TitleDetails(goal, path));
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();
            var top = ImGui.GetItemRectMin().Y - ImGui.GetWindowPos().Y + ImGui.GetScrollY();
            var titleHeight = ImGui.GetItemRectSize().Y;

            // Same words as the Overview: "Ready to buy", "Ready if refunded", "N to go". Paused goals show only "Paused".
            var (state, stateColor) = FundingLabel(status);
            var stateWidth = goal.IsActive ? Widgets.PillWidth(state) + style.ItemSpacing.X : 0;
            var showState = goal.IsActive && Widgets.FreeAfterLastItem() >= stateWidth + ImGui.GetFrameHeight();
            Widgets.SameLineRight((showState ? stateWidth : 0) + ImGui.GetFrameHeight());
            if (showState)
            {
                ImGui.SetCursorPosY(top + ((titleHeight - ImGui.GetTextLineHeight()) / 2));
                Widgets.Pill(state, stateColor);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(status.Funding switch
                    {
                        Funding.FullyFunded => "Your spendable gil covers this goal.",
                        Funding.FundedIfRefunded => "Covered once your lottery deposits come back as refunds, which they won't for an entry that wins. A plot you've already won isn't counted.",
                        _ => $"{Gil.Full(status.Shortfall)} more needed.",
                    });
                }

                ImGui.SameLine();
            }

            ImGui.SetCursorPosY(top + ((titleHeight - ImGui.GetFrameHeight()) / 2));
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##goal-menu-{goal.Id}", FontAwesomeIcon.EllipsisH))
            {
                ImGui.OpenPopup($"##goal-actions-{goal.Id}");
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Goal options");
            }

            DrawGoalMenu(goals, goal, now);
            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), top + titleHeight + style.ItemSpacing.Y));
            ImGuiHelpers.ScaledDummy(4f);

            // Funding summary (mock-up C): target, spendable (or what earlier steps leave), left after buying or still
            // to go, and lottery deposits. Find matching plots sits on the right.
            var earlierSteps = own.Available > status.Available;
            var left = status.Available - status.Needed;
            var stats = new List<(string Label, string Value, Vector4 Colour, string? Tip)>
            {
                ("Target budget", Gil.Short(status.Needed), Theme.Text, goal.IsHouse ? "The plot, its permit unless relocating, other costs and furnishings, as set in Finances." : null),
                (earlierSteps ? "Left after earlier steps" : "Spendable gil", Gil.Short(status.Available), Theme.Text,
                    earlierSteps ? $"Your spendable gil is {Gil.Full(own.Available)}. Earlier steps on this path spend some of it first." : null),
                finished ? ("Spent", Gil.Short(status.Needed), Theme.Muted, null)
                    : left >= 0 ? ("Left after buying", Gil.Short(left), Theme.Entry, null) : ("Still to go", Gil.Short(status.Shortfall), Theme.Caution, null),
                ("In lottery deposits", Gil.Short(status.InLottery), status.InLottery > 0 ? Theme.Results : Theme.Muted,
                    "Gil held in lottery entries. You only get it back if an entry is unsuccessful and you collect the refund."),
            };
            const string FindLabel = "Find matching plots";
            var showFind = goal.IsHouse && goal.IsActive;
            var findWidth = showFind ? Widgets.ButtonWidth(FindLabel) : 0;
            var gap = 26 * scale;
            var big = ImGui.GetContentRegionAvail().X >= 700 * scale;
            var statTop = ImGui.GetCursorPosY();
            var bottom = statTop;
            for (var i = 0; i < stats.Count; i++)
            {
                var (label, value, colour, tip) = stats[i];
                float valueWidth;
                using (big ? plugin.Fonts.Hero.Push() : plugin.Fonts.Stat.Push())
                {
                    valueWidth = ImGui.CalcTextSize(value).X;
                }

                var width = Math.Max(ImGui.CalcTextSize(label).X, valueWidth);
                if (i > 0)
                {
                    if (Widgets.FreeAfterLastItem() >= width + gap)
                    {
                        ImGui.SameLine(0, gap);
                    }
                }

                using (ImRaii.Group())
                {
                    ImGui.TextColored(Theme.Muted, label);
                    using (big ? plugin.Fonts.Hero.Push() : plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(colour, value);
                    }
                }

                bottom = Math.Max(bottom, ImGui.GetItemRectMax().Y - ImGui.GetWindowPos().Y + ImGui.GetScrollY());
                if (tip is not null && ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(tip);
                }
            }

            if (showFind)
            {
                if (Widgets.FreeAfterLastItem() >= findWidth + gap)
                {
                    Widgets.SameLineRight(findWidth);
                    ImGui.SetCursorPosY(bottom - ImGui.GetFrameHeight() - (2 * scale));
                }

                if (Widgets.PrimaryButton($"{FindLabel}##card-plots"))
                {
                    FindPlotsFor(goal);
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Opens the Plots tab filtered to this goal's size, ownership, districts and price.");
                }
            }

            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), bottom + style.ItemSpacing.Y));
            Widgets.ProgressLine(status.Progress, color);
            DrawSharedGilLine(goal, status, own, path, competing);

            if (status.StaleCharacters > 0)
            {
                Widgets.WrappedText(Theme.Muted, status.StaleCharacters == 1
                    ? "One of this goal's characters hasn't logged in with EstateKeeper yet, so their gil isn't counted."
                    : $"{status.StaleCharacters} of this goal's characters haven't logged in with EstateKeeper yet, so their gil isn't counted.");
            }
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 6.5f));
    }

    /// <summary>"Medium, home world, Personal, relocation": size, world, ownership, then how it's bought (QA on PR 69).</summary>
    private static string TitleDetails(Budget goal, GoalPathPlan path)
    {
        var size = goal.Size?.ToString() ?? "Apartment";
        var world = goal.World.Length > 0 ? goal.World : "Home world";
        var owner = goal.IsHouse && goal.Buyer == BuyerType.FreeCompany ? "Free Company" : "Personal";
        return $"{size}, {world}, {owner}, {PurchaseLabel(goal, path)}";
    }

    /// <summary>"New purchase" or "Relocation", the latter for a path step that moves the earlier step's house too.</summary>
    private static string PurchaseLabel(Budget goal, GoalPathPlan path) =>
        path.StepOf(goal) is { Kind: PathStepKind.Relocation } ? "Relocation" : HousingGoals.PurchaseType(goal);

    /// <summary>
    /// The goal card's one line about gil it shares (mock-up C): what buying this goal leaves for the next path step or
    /// for goals counting the same characters, with a link to the full picture in Summary.
    /// </summary>
    private void DrawSharedGilLine(Budget goal, BudgetStatus status, BudgetStatus own, GoalPathPlan path, List<Budget> competing)
    {
        if (!goal.IsActive)
        {
            return;
        }

        var number = path.NumberOf(goal);
        string? text = null;
        string? tip = null;
        const string Path = "See path";
        var link = Path;
        if (path.IsSequential && number > 0)
        {
            var step = path.Steps[number - 1];
            var earlier = path.Steps.Take(number - 1).Where(s => !s.Done).ToList();
            var later = path.Steps.Skip(number).FirstOrDefault(s => !s.Done);
            if (earlier.Count > 0)
            {
                text = $"Counts the gil left after {earlier[^1].Goal.Name} (step {path.NumberOf(earlier[^1].Goal)})."
                    + (step.Kind == PathStepKind.Relocation && step.Credit > 0 ? $" {Gil.Short(step.Credit)} relocation credit, no new permit." : string.Empty);
                tip = $"Your spendable gil is {Gil.Full(own.Available)}. The earlier steps on this path cost {Gil.Full(earlier.Sum(s => s.Cost))} of it first.";
            }
            else if (later is not null)
            {
                text = $"{later.Goal.Name} (step {path.NumberOf(later.Goal)}) counts the same characters. Buying this leaves it {Gil.Short(step.After)}.";
                tip = "Goals on a path are bought in order, so the next step is measured on what this one leaves.";
            }
        }

        if (text is null && competing.Count > 0)
        {
            var names = competing.Count == 1 ? competing[0].Name : $"{competing.Count} other goals";
            var verb = competing.Count == 1 ? "counts" : "count";
            var left = Math.Max(0, status.Available - status.Needed);
            text = $"{names} also {verb} these characters' gil. Buying this leaves {Gil.Short(left)} for {(competing.Count == 1 ? "it" : "them")}.";
            tip = "The same gil can't pay for both. Summary shows whether it covers them together.";
            link = "See Summary";
        }

        if (text is null)
        {
            return;
        }

        const string Label = "Shared gil:";
        ImGui.TextColored(Theme.Caution, Label);
        var hovered = ImGui.IsItemHovered();
        ImGui.SameLine();
        var linkWidth = Widgets.LinkWidth(link);
        var room = ImGui.GetContentRegionAvail().X - linkWidth - (12 * ImGuiHelpers.GlobalScale);
        if (ImGui.CalcTextSize(text).X > room)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + room);
            ImGui.TextColored(Theme.Muted, text);
            ImGui.PopTextWrapPos();
        }
        else
        {
            ImGui.TextColored(Theme.Muted, text);
        }

        hovered |= ImGui.IsItemHovered();
        if (hovered && tip is not null)
        {
            Widgets.Tooltip(tip);
        }

        var lineY = ImGui.GetItemRectMin().Y;
        Widgets.SameLineRight(linkWidth);
        ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, lineY));
        if (Widgets.LinkText($"{link}##{goal.Id}", link == Path ? "Show the goal path in Summary" : "Show the goals sharing this gil in Summary"))
        {
            goalSection = 0;
        }
    }

    /// <summary>The ••• menu: edit, primary, pause, complete, archive, what it leads to, matching plots and delete.</summary>
    private void DrawGoalMenu(List<Budget> goals, Budget goal, DateTimeOffset now)
    {
        using var popup = Widgets.Popup($"##goal-actions-{goal.Id}");
        if (!popup)
        {
            return;
        }

        if (ImGui.Selectable(editingBudget == goal.Id ? "Stop editing" : "Edit goal"))
        {
            editingBudget = editingBudget == goal.Id ? null : goal.Id;
        }

        if (goal.IsHouse && ImGui.Selectable("Find matching plots"))
        {
            FindPlotsFor(goal);
        }

        Widgets.Divider();
        if (goal.IsActive && HousingGoals.PrimaryOf(goals) != goal && ImGui.Selectable("Make primary goal"))
        {
            HousingGoals.SetPrimary(goals, goal);
            plugin.Store.Save();
        }

        void Status(string label, GoalStatus status)
        {
            if (ImGui.Selectable(label))
            {
                HousingGoals.SetStatus(goals, goal, status, now);
                selectedGoal = goal.Id;
                if (status is GoalStatus.Completed or GoalStatus.Archived)
                {
                    showFinishedGoals = true;
                }

                plugin.Store.Save();
            }
        }

        switch (goal.Status)
        {
            case GoalStatus.Active:
                Status("Pause", GoalStatus.Paused);
                Status("Mark as completed", GoalStatus.Completed);
                Status("Archive", GoalStatus.Archived);
                break;
            case GoalStatus.Paused:
                Status("Resume", GoalStatus.Active);
                Status("Mark as completed", GoalStatus.Completed);
                Status("Archive", GoalStatus.Archived);
                break;
            default:
                Status("Make active again", GoalStatus.Active);
                if (goal.Status == GoalStatus.Completed)
                {
                    Status("Archive", GoalStatus.Archived);
                }

                break;
        }

        Widgets.Divider();
        DrawLeadsToMenu(goals, goal);

        Widgets.Divider();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
        if (ImGui.Selectable("Delete goal…"))
        {
            deletingGoal = goal.Id;
        }

        ImGui.PopStyleColor();
    }

    private void DrawLeadsToMenu(List<Budget> goals, Budget goal)
    {
        var next = goals.FirstOrDefault(g => g.Id == goal.NextGoalId);
        using var menu = ImRaii.Menu($"Leads to: {next?.Name ?? "nothing"}");
        if (!menu)
        {
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Link this goal to the one that follows it, such as a small FC house now and a large one later.");
            }

            return;
        }

        DrawLeadsToItems(goals, goal);
    }

    private void DrawLeadsToItems(List<Budget> goals, Budget goal)
    {
        var next = goals.FirstOrDefault(g => g.Id == goal.NextGoalId);
        if (ImGui.MenuItem("Nothing (a goal of its own)", string.Empty, next is null))
        {
            HousingGoals.LeadTo(goals, goal, null);
            plugin.Store.Save();
        }

        foreach (var other in goals.Where(g => g.Id != goal.Id))
        {
            var allowed = HousingGoals.CanLeadTo(goals, goal, other);

            // A goal follows one goal only: picking one that already follows another moves it here.
            var before = HousingGoals.LeadingTo(goals, other) is { } b && b.Id != goal.Id ? b : null;
            if (ImGui.MenuItem($"{other.Name}##leads-{other.Id}", before is null ? string.Empty : $"now after {before.Name}", other.Id == goal.NextGoalId, allowed))
            {
                HousingGoals.LeadTo(goals, goal, other);
                plugin.Store.Save();
            }

            if (before is not null && allowed && ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{other.Name} follows {before.Name} now. Picking it moves it to follow this goal instead, and {before.Name} stands on its own.");
            }
        }
    }

    /// <summary>Asks before deleting a goal, and offers archiving instead. Returns true when a goal was deleted.</summary>
    private bool DrawDeleteGoal(List<Budget> goals, DateTimeOffset now)
    {
        const string popupId = "Delete goal?##delete-goal";
        if (deletingGoal is not null && !ImGui.IsPopupOpen(popupId))
        {
            ImGui.OpenPopup(popupId);
        }

        var open = true;
        using var question = Question.Ask(popupId, "Delete this goal?", 440, ref open);
        if (!question)
        {
            if (!open)
            {
                deletingGoal = null;
            }

            return false;
        }

        var goal = goals.FirstOrDefault(g => g.Id == deletingGoal);
        if (goal is null)
        {
            deletingGoal = null;
            ImGui.CloseCurrentPopup();
            return false;
        }

        var items = HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist).Count();
        Question.Tell($"{goal.Name} goes for good, with its budget lines and preferences"
            + (items == 1 ? ". Its wishlisted furnishing moves to another goal." : items > 1 ? $". Its {items} wishlisted furnishings move to another goal." : "."));

        // Archive is the gentler choice, so it's the one in yellow: the goal is kept for reference but stops counting.
        var archives = goal.Status != GoalStatus.Archived;
        if (archives)
        {
            Question.Explain("Archiving keeps it for reference: it stops counting towards recommendations, and can be made active again later.");
        }

        var answer = archives
            ? Question.Answers(("Cancel", Answer.Plain), ("Delete permanently", Answer.Stop), ("Archive instead", Answer.Next))
            : Question.Answers(("Cancel", Answer.Plain), ("Delete permanently", Answer.Stop));
        switch (answer)
        {
            case null:
                return false;
            case 1:
                HousingGoals.Remove(goals, goal, now);
                DecorProjects.SyncGoals(plugin.Store.Data.DecorProjects, plugin.Store.Data.Wishlist, goals.Select(g => g.Id));
                HousingGoals.AdoptLooseItems(goals, plugin.Store.Data.Wishlist);
                selectedGoal = null;
                editingBudget = null;
                plugin.Store.Save();
                break;
            case 2:
                HousingGoals.SetStatus(goals, goal, GoalStatus.Archived, now);
                showFinishedGoals = true;
                plugin.Store.Save();
                break;
        }

        deletingGoal = null;
        ImGui.CloseCurrentPopup();
        return answer == 1;
    }

    /// <summary>Opens the Plots tab filtered to what the goal is after.</summary>
    private void FindPlotsFor(Budget goal)
    {
        HousingGoals.Apply(goal, plugin.Store.Data.PlotFilter);
        plugin.Store.Save();
        Navigate(Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Plots));
    }

    /// <summary>
    /// Summary (mock-up C, Renomaly's refinement, 2026-12-20): the goal path on the left; preferences and the next step
    /// on the right. A goal that replaces a house you own gets a one-line note (the Relocation editor is in Finances),
    /// then goals drawing on the same gil are judged together. Narrow windows stack the cards.
    /// </summary>
    private void DrawGoalSummary(List<Budget> goals, Budget goal, BudgetStatus own, BudgetStatus status, GoalPathPlan path, LotteryState state, DateTimeOffset now)
    {
        var wide = ImGui.GetContentRegionAvail().X >= 640 * ImGuiHelpers.GlobalScale;
        if (wide)
        {
            using var columns = ImRaii.Table("##goal-summary", 2, ImGuiTableFlags.SizingStretchProp);
            if (columns)
            {
                ImGui.TableSetupColumn("##path", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableSetupColumn("##side", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableNextColumn();
                DrawGoalPathCard(goals, goal, path);
                ImGui.TableNextColumn();
                DrawPreferencesCard(goal);
                DrawNextStepCard(goal, status, path, state, now);
            }
        }
        else
        {
            DrawGoalPathCard(goals, goal, path);
            ImGuiHelpers.ScaledDummy(4f);
            DrawPreferencesCard(goal);
            DrawNextStepCard(goal, status, path, state, now);
        }

        DrawRelocationNote(goal, path);
        DrawSharedGilCard(goals, goal, own, status, path);
    }

    /// <summary>
    /// A goal that replaces a house you own, outside a goal path: one line with what the move costs after the
    /// relocation credit, and a link to the Relocation editor in Finances. Path relocations show on the path instead.
    /// </summary>
    private void DrawRelocationNote(Budget goal, GoalPathPlan path)
    {
        if (!goal.IsHouse || goal.ReplacesEstateId is not { } replaced || path.StepOf(goal) is { Kind: PathStepKind.Relocation } && path.IsSequential)
        {
            return;
        }

        var plan = plugin.Store.Data.Relocations.FirstOrDefault(p => p.EstateId == replaced);
        var estate = plugin.Store.Estates.All.FirstOrDefault(e => e.Id == replaced);
        if (plan is null)
        {
            return;
        }

        var cost = RelocationMath.Cost(plan);
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Dot(Theme.Accent);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, $"Replaces {estate?.Label ?? "a house you no longer own"}: {Gil.Short(Math.Max(0, cost.NetCost))} after a {Gil.Short(cost.Refund)} relocation credit, no new permit.");
        const string Link = "Edit in Finances";
        if (Widgets.FreeAfterLastItem() >= Widgets.LinkWidth(Link))
        {
            Widgets.SameLineRight(Widgets.LinkWidth(Link));
        }

        if (Widgets.LinkText(Link, "Open the Relocation editor in Finances"))
        {
            goalSection = 1;
        }
    }

    /// <summary>
    /// Independent goals drawing on the same gil (mock-up C2): each goal's cost, then whether the spendable gil covers
    /// them together, one at a time, or not at all. Goals on this goal's path are costed in order by the Goal path card,
    /// so they aren't added up here (that double-counted a relocation as a second full purchase).
    /// </summary>
    private void DrawSharedGilCard(List<Budget> goals, Budget goal, BudgetStatus own, BudgetStatus status, GoalPathPlan path)
    {
        var competing = goal.IsActive ? HousingGoals.Competing(goals, goal, plugin.Store.Characters.All).Where(g => path.StepOf(g) is null).ToList() : [];
        if (competing.Count == 0)
        {
            return;
        }

        // Another path's step counts what it costs on that path (after its relocation credit, without a second permit),
        // so every view of the same goals adds up to the same total (QA on PR 66).
        var others = competing.Select(other =>
        {
            var otherPath = PathPlanOf(goals, other);
            return (Goal: other, Path: otherPath, Needed: GoalPathMath.StatusOnPath(OwnStatus(other), otherPath.StepOf(other)).Needed);
        }).ToList();
        // This goal costs what it costs on its path (relocation credit off, no second permit), like the other goals do,
        // so the card adds up the same from every goal's page (QA on PR 69).
        var mine = path.IsSequential ? path.Total : status.Needed;
        var needs = new List<long> { mine };
        needs.AddRange(others.Select(o => o.Needed));
        var total = needs.Sum();
        var verdict = SharedGil.Judge(own.Available, needs);
        var line = ImGui.GetTextLineHeightWithSpacing();

        ImGuiHelpers.ScaledDummy(4f);
        AutoCard($"##sharing-{goal.Id}", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            CardTitle("Goals sharing this gil", "These goals count some of the same characters' gil, and gil can only be spent once. Click a goal to open it.");
            ImGui.SameLine(0, 8 * scale);
            ImGui.TextColored(Theme.Faint, "independent");

            void Row(string name, string? note, long needed)
            {
                Widgets.Name(name);
                if (note is not null)
                {
                    ImGui.SameLine(0, 6 * scale);
                    ImGui.TextColored(Theme.Faint, note);
                }

                var amount = Gil.Short(needed);
                Widgets.SameLineRight(ImGui.CalcTextSize(amount).X);
                ImGui.TextColored(Theme.Muted, amount);
            }

            Row(path.IsSequential ? $"{goal.Name} path" : goal.Name, path.IsSequential ? $"({path.Steps.Count(s => !s.Done)} steps, this goal)" : "(this goal)", mine);
            foreach (var other in others)
            {
                var row = RowStart();
                Row(other.Goal.Name, other.Path.IsSequential ? $"step {other.Path.NumberOf(other.Goal)} of {other.Path.Steps.Count}" : null, other.Needed);
                if (RowClicked(row, "Open this goal"))
                {
                    selectedGoal = other.Goal.Id;
                }
            }

            Rule();
            ImGui.TextColored(Theme.Muted, "Together");
            var all = needs.Count == 2 ? "Covers both" : "Covers all";
            var (pill, colour) = verdict switch
            {
                SharedGilVerdict.CoversAll => (all, Theme.Entry),
                SharedGilVerdict.OneAtATime => ("One at a time", Theme.Caution),
                _ => ($"{Gil.Short(total - own.Available)} short", Theme.Caution),
            };
            var figures = $"{Gil.Short(total)} of {Gil.Short(own.Available)} spendable";
            var width = ImGui.CalcTextSize(figures).X + ImGui.GetStyle().ItemSpacing.X + Widgets.PillWidth(pill);
            Widgets.SameLineRight(width);
            ImGui.TextColored(Theme.Text, figures);
            ImGui.SameLine();
            Widgets.Pill(pill, colour);

            if (verdict == SharedGilVerdict.OneAtATime && others.Count == 1)
            {
                Widgets.WrappedText(Theme.Faint, $"Covers one at a time: buying {goal.Name} leaves {Gil.Short(own.Available - mine)} for {others[0].Goal.Name}, and buying {others[0].Goal.Name} leaves {Gil.Short(own.Available - others[0].Needed)} for {goal.Name}.");
            }
            else if (verdict == SharedGilVerdict.OneAtATime)
            {
                Widgets.WrappedText(Theme.Faint, "Your spendable gil covers each goal on its own, but not all of them together.");
            }
        }, Widgets.CardHeightFor(line * (3.6f + others.Count + (verdict == SharedGilVerdict.OneAtATime ? 1.2f : 0))));
    }

    /// <summary>
    /// Next step (mock-up C): what to do now for this goal, with links to Plots and Strategy, the earlier path step, or
    /// Finances. The advice comes from Core GoalNextStep.
    /// </summary>
    private void DrawNextStepCard(Budget goal, BudgetStatus status, GoalPathPlan path, LotteryState state, DateTimeOffset now)
    {
        var next = GoalNextStep.For(goal, status, path, state.Phase);
        if (next.Kind == NextStepKind.None)
        {
            return;
        }

        var line = ImGui.GetTextLineHeightWithSpacing();
        ImGuiHelpers.ScaledDummy(4f);
        AutoCard($"##next-step-{goal.Id}", Theme.Surface, () =>
        {
            CardTitle("Next step", null);
            var countdown = AlertMessages.Countdown(state.Remaining);
            var opens = TimeZoneInfo.ConvertTime(state.PhaseEndsAt, TimeZoneInfo.Local);
            var links = new List<(string Text, string Tip, Action Go)>();
            switch (next.Kind)
            {
                case NextStepKind.FinishEarlierStep:
                    Widgets.WrappedText(Theme.Text, $"Buy {next.EarlierStep!.Name} first. This step is measured on the gil it leaves.");
                    links.Add(($"Open {next.EarlierStep.Name}", "Open the earlier step", () => selectedGoal = next.EarlierStep.Id));
                    break;
                case NextStepKind.EnterNow:
                {
                    var counts = OpenPlotsFor(goal, now);
                    var open = counts?.Open;
                    ImGui.TextColored(Theme.Text, "Entries close in");
                    ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
                    ImGui.TextColored(Theme.Entry, countdown);
                    ImGui.SameLine(0, 0);
                    Widgets.WrappedText(Theme.Text, open switch
                    {
                        null => ".",
                        0 => ". No open plots fit this goal right now.",
                        1 => ". 1 open plot fits this goal.",
                        _ => $". {open} open plots fit this goal.",
                    } + (counts is { Expected: > 0 } c ? $" {c.Expected} more {(c.Expected == 1 ? "is" : "are")} expected to take entries." : string.Empty));
                    links.Add(("Find matching plots", "Open the Plots tab filtered to this goal", () => FindPlotsFor(goal)));
                    links.Add(("Plan entries in Strategy", "Open this goal's Strategy", () => goalSection = 3));
                    break;
                }

                case NextStepKind.WaitForEntries:
                    Widgets.WrappedText(Theme.Text, $"The gil is ready. The next entry period opens {opens:ddd d MMM} at {opens:h:mm tt}, in {countdown}.");
                    links.Add(("Preview in Strategy", "See which plots to enter next time", () => goalSection = 3));
                    links.Add(("Find matching plots", "Open the Plots tab filtered to this goal", () => FindPlotsFor(goal)));
                    break;
                case NextStepKind.CollectRefunds:
                    Widgets.WrappedText(Theme.Text, $"Covered if your lottery deposits come back. Entries that don't win are refunded at the placard once results are out; until then it's {Gil.Short(next.Shortfall)} short.");
                    links.Add(("Open the Lottery tab", "Your entries and refunds", () => Navigate(Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Lottery))));
                    break;
                case NextStepKind.BuyApartment:
                    Widgets.WrappedText(Theme.Text, "The gil is ready. Apartments are bought directly at the apartment building in your chosen district.");
                    break;
                default:
                {
                    var pace = GoalPace.DaysToGo(goal.Progress, next.Shortfall, now);
                    Widgets.WrappedText(Theme.Text, $"Save {Gil.Short(next.Shortfall)} more."
                        + (pace is { } days ? $" At your last 30 days' pace, about {days} {(days == 1 ? "day" : "days")}." : string.Empty));
                    links.Add(("See Finances", "What the goal costs and where the gil is", () => goalSection = 1));
                    break;
                }
            }

            for (var i = 0; i < links.Count; i++)
            {
                var (text, tip, go) = links[i];
                if (i > 0)
                {
                    Widgets.Beside(Widgets.LinkWidth(text), 18 * ImGuiHelpers.GlobalScale);
                }

                if (Widgets.LinkText(text, tip))
                {
                    go();
                }
            }
        }, Widgets.CardHeightFor(line * 3.4f));
    }

    private readonly Dictionary<Guid, (DateTimeOffset At, int Open, int Expected)> openPlotsCache = [];

    /// <summary>
    /// How many plots fitting the goal take entries now, and how many more are expected to (Find matching plots lists
    /// both), cached for 30 seconds; null with no live data.
    /// </summary>
    private (int Open, int Expected)? OpenPlotsFor(Budget goal, DateTimeOffset now)
    {
        if (openPlotsCache.TryGetValue(goal.Id, out var cached) && now - cached.At < TimeSpan.FromSeconds(30))
        {
            return (cached.Open, cached.Expected);
        }

        var worlds = plugin.Store.Data.LiveWorlds;
        if (worlds.Count == 0)
        {
            return null;
        }

        int open = 0, expected = 0;
        foreach (var plot in worlds.SelectMany(w => w.Plots).Where(p => p.IsLottery && HousingGoals.Wants(goal, p)))
        {
            switch (plugin.Store.Status(plot, now)?.Status)
            {
                case Core.Live.PlotAvailabilityStatus.TakingEntries: open++; break;
                case Core.Live.PlotAvailabilityStatus.ExpectedRelist: expected++; break;
            }
        }

        openPlotsCache[goal.Id] = (now, open, expected);
        return (open, expected);
    }

    /// <summary>A small card's title, with an optional ⓘ on the right that explains the card.</summary>
    private static void CardTitle(string title, string? info, float rightReserve = 0)
    {
        ImGui.AlignTextToFramePadding();
        Widgets.GroupName(title);
        if (info is null)
        {
            return;
        }

        Widgets.SameLineRight(Widgets.IconWidth(FontAwesomeIcon.InfoCircle) + rightReserve);
        Widgets.Icon(FontAwesomeIcon.InfoCircle, Theme.Muted);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(info);
        }
    }

    /// <summary>The goal's preferences as a grid, with Edit. Find matching plots is on the goal card (mock-up C).</summary>
    private void DrawPreferencesCard(Budget goal)
    {
        AutoCard($"##prefs-{goal.Id}", Theme.Surface, () =>
        {
            var style = ImGui.GetStyle();
            var editLabel = editingBudget == goal.Id ? "Done editing" : "Edit";
            ImGui.AlignTextToFramePadding();
            Widgets.GroupName("Preferences");
            Widgets.SameLineRight(Widgets.ButtonWidth(editLabel));
            if (Widgets.Button($"{editLabel}##sum-edit"))
            {
                editingBudget = editingBudget == goal.Id ? null : goal.Id;
                plugin.Store.Save();
            }

            ImGuiHelpers.ScaledDummy(2f);
            var cells = new (string Label, string Value)[]
            {
                ("Ownership", !goal.IsHouse ? "Personal" : goal.Buyer == BuyerType.FreeCompany ? "Free Company" : "Personal"),
                ("Size", goal.Size?.ToString() ?? "Apartment"),
                ("World", goal.World.Length > 0 ? goal.World : "Home world"),
                ("Districts", goal.Districts.Count == 0 ? "Any" : string.Join(", ", goal.Districts.Select(d => HousingInfo.ShortName(d)))),
            };

            // Label and value pairs, two pairs a row when there's room; "Gil from" is long, so it gets its own line.
            var labels = cells.Max(c => ImGui.CalcTextSize(c.Label).X) + (12 * ImGuiHelpers.GlobalScale);
            var values = Math.Min(cells.Max(c => ImGui.CalcTextSize(c.Value).X), 140 * ImGuiHelpers.GlobalScale);
            var pairs = ImGui.GetContentRegionAvail().X >= 2 * (labels + values + (4 * style.CellPadding.X)) ? 2 : 1;
            using (var grid = ImRaii.Table($"##prefs-grid-{goal.Id}", pairs * 2, ImGuiTableFlags.SizingStretchProp))
            {
                if (grid)
                {
                    for (var i = 0; i < pairs; i++)
                    {
                        ImGui.TableSetupColumn($"##label{i}", ImGuiTableColumnFlags.WidthFixed, labels);
                        ImGui.TableSetupColumn($"##value{i}", ImGuiTableColumnFlags.WidthStretch);
                    }

                    foreach (var (label, value) in cells)
                    {
                        ImGui.TableNextColumn();
                        ImGui.TextColored(Theme.Faint, label);
                        ImGui.TableNextColumn();
                        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
                        ImGui.TextWrapped(value);
                        ImGui.PopStyleColor();
                    }
                }
            }

            ImGui.TextColored(Theme.Faint, "Gil from");
            ImGui.SameLine(0, 12 * ImGuiHelpers.GlobalScale);
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Text, ScopeLabel(goal));
            ImGui.PopTextWrapPos();
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 4.6f));
    }

    /// <summary>
    /// Where the goal sits on its path, such as a small FC house now leading to a large one later. Steps are costed in
    /// order (GoalPathMath): each is measured on the gil left after the earlier ones, and a relocation step shows its
    /// credit and skips the second permit. A whole-path line sums what's left.
    /// </summary>
    private void DrawGoalPathCard(List<Budget> goals, Budget goal, GoalPathPlan plan)
    {
        var path = plan.Steps;
        var line = ImGui.GetTextLineHeightWithSpacing();
        var rows = path.Count == 1 ? 2.4f : 3.6f + path.Sum(s => s.Kind == PathStepKind.Relocation || s.PermitSkipped > 0 ? 2f : 1.1f);
        AutoCard($"##path-{goal.Id}", Theme.Surface, () =>
        {
            CardTitle("Goal path", "Link goals into a path with \"Leads to\", such as a small FC house now and a large one later. Steps are bought in order, so each is measured on the gil left after the ones before it. A Free Company owns one house, so a later FC step is a relocation: about 15% of the earlier plot's price comes off, and no new construction permit is needed.");
            const string LeadsLabel = "Leads to…";
            var leadsWidth = Widgets.ButtonWidth(LeadsLabel);
            if (path.Count == 1)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Text, "Stands on its own");
                Widgets.SameLineRight(leadsWidth);
            }

            if (path.Count > 1)
            {
                var scale = ImGuiHelpers.GlobalScale;
                for (var i = 0; i < path.Count; i++)
                {
                    var step = path[i];
                    var done = step.Done;
                    var row = RowStart();
                    Widgets.Dot(step.Goal.Status == GoalStatus.Completed ? Theme.Entry : step.Goal.Id == goal.Id ? Theme.Accent : Theme.Faint);
                    ImGui.SameLine();
                    ImGui.TextColored(step.Goal.Id == goal.Id ? Theme.Text : Theme.Muted, $"{i + 1}. {step.Goal.Name}");
                    if (step.Kind == PathStepKind.Relocation)
                    {
                        ImGui.SameLine(0, 6 * scale);
                        ImGui.TextColored(Theme.Faint, "relocation");
                    }

                    var (state, stateColor) = StepState(step);
                    var cost = done ? string.Empty : Gil.Short(step.Cost);
                    var gap = 10 * scale;
                    Widgets.SameLineRight(ImGui.CalcTextSize(cost).X + (cost.Length > 0 ? gap : 0) + ImGui.CalcTextSize(state).X);
                    if (cost.Length > 0)
                    {
                        ImGui.TextColored(Theme.Muted, cost);
                        ImGui.SameLine(0, gap);
                    }

                    ImGui.TextColored(stateColor, state);
                    if (!done && (step.Kind == PathStepKind.Relocation || step.PermitSkipped > 0))
                    {
                        var parts = new List<string> { $"{Gil.Short(step.Goal.GoalGil)} plot" };
                        if (step.Credit > 0)
                        {
                            parts.Add($"- {Gil.Short(step.Credit)} relocation credit");
                        }

                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * scale));
                        ImGui.TextColored(Theme.Faint, string.Join(' ', parts) + (step.PermitSkipped > 0 ? ", no new permit" : string.Empty));
                    }

                    if (step.Goal.Id != goal.Id && RowClicked(row, "Open this goal"))
                    {
                        selectedGoal = step.Goal.Id;
                    }
                }

                ImGuiHelpers.ScaledDummy(2f);
                Rule();
                if (plan.Total <= 0)
                {
                    ImGui.TextColored(Theme.Faint, "Every step on this path is done.");
                }
                else
                {
                    ImGui.TextColored(Theme.Muted, "Whole path");
                    var verdict = plan.Shortfall == 0 ? "covered" : $"{Gil.Short(plan.Shortfall)} to go";
                    var figures = $"{Gil.Short(plan.Total)}, have {Gil.Short(plan.Have)}, ";
                    Widgets.SameLineRight(ImGui.CalcTextSize(figures + verdict).X);
                    ImGui.TextColored(Theme.Muted, figures);
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(plan.Shortfall == 0 ? Theme.Entry : Theme.Results, verdict);
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip("What the unfinished steps cost together, bought in order, against your spendable gil now. Lottery deposits aren't counted until they come back.");
                    }

                    Widgets.ProgressLine(plan.Progress, plan.Shortfall == 0 ? Theme.Entry : Theme.Accent);
                }

                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - leadsWidth));
            }

            if (Widgets.Button($"{LeadsLabel}##leads-button-{goal.Id}"))
            {
                ImGui.OpenPopup($"##leads-popup-{goal.Id}");
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Link this goal to the one that follows it.");
            }

            using var popup = Widgets.Popup($"##leads-popup-{goal.Id}");
            if (popup)
            {
                DrawLeadsToItems(goals, goal);
            }
        }, Widgets.CardHeightFor(line * rows));
    }

    /// <summary>A calm status: amber "N gil to go" rather than red "Insufficient funds" (Renomaly, 2026-12-14).</summary>
    private static (string Label, Vector4 Color) FundingLabel(BudgetStatus status) => status.Funding switch
    {
        Funding.FullyFunded => ("Ready to buy", Theme.Entry),
        Funding.FundedIfRefunded => ("Ready if refunded", Theme.Results),
        _ => ($"{Gil.Short(status.Shortfall)} gil to go", Theme.Results),
    };

    /// <summary>Finances: where the gil is, what the goal costs line by line, and what a refund would change.</summary>
    private void DrawGoalBudget(DateTimeOffset now, Budget goal, BudgetStatus status, BudgetStatus own, GoalPathPlan path)
    {
        var step = path.StepOf(goal);
        var line = ImGui.GetTextLineHeightWithSpacing();

        // Spendable gil and gil tied up in lotteries, kept apart.
        AutoCard($"##goal-gil-{goal.Id}", Theme.Surface, () =>
        {
            void Row(Vector4 dot, string label, long amount)
            {
                Widgets.Dot(dot);
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, label);
                var text = Gil.Full(amount);
                Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
                ImGui.TextColored(Theme.Text, text);
            }

            Row(Theme.Entry, "Spendable gil", own.Available);
            Row(Theme.Results, "Lottery deposits", own.InLottery);
            Widgets.SplitBar(own.Available, own.InLottery, Theme.Entry, Theme.Results);
            Widgets.Divider();
            ImGui.TextColored(Theme.Muted, "Total including lottery deposits");
            var total = Gil.Full(own.IfRefunded);
            Widgets.SameLineRight(ImGui.CalcTextSize(total).X);
            ImGui.TextColored(Theme.Text, total);
        }, Widgets.CardHeightFor(line * 4f));

        ImGuiHelpers.ScaledDummy(6f);

        // What it is and its amount. A note stands behind the name when there's room, or shows when it's pointed at.
        void Cost(string label, long amount, Vector4? color = null, string? note = null)
        {
            var text = Gil.Full(amount);
            var wide = ImGui.CalcTextSize(text).X;
            var room = ImGui.GetContentRegionAvail().X - wide - ImGui.GetStyle().ItemSpacing.X;
            var full = note is null ? label : $"{label} ({note})";
            var name = ImGui.CalcTextSize(full).X <= room ? full : Widgets.Fit(label, room);
            ImGui.TextColored(color ?? Theme.Text, name);
            if (name != full && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(full);
            }

            Widgets.SameLineRight(wide);
            ImGui.TextColored(color ?? Theme.Text, text);
        }

        // A relocation step: the credit comes off the plot price in game, and the house moves, so no permit is bought.
        var relocating = step is { Done: false, Kind: PathStepKind.Relocation };
        Cost(goal.IsHouse ? "Plot purchase" : "Purchase", own.Goal);
        if (relocating && step!.Credit > 0)
        {
            Cost("Relocation credit", -step.Credit, Theme.Entry, "about 15% of the old plot's price");
        }

        foreach (var cost in goal.Lines)
        {
            if (relocating && GoalPathMath.IsPermit(cost))
            {
                Widgets.WrappedText(Theme.Faint, $"{cost.Title}, not needed when relocating");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Relocating moves your house to the new plot, so no new construction permit is bought. This line stays in the goal but isn't counted.");
                }

                continue;
            }

            Cost(cost.Title, cost.Amount);
        }

        if (goal.IncludeWishlist)
        {
            Cost("Furnishing wishlist", HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist).Sum(plugin.WishCost));
        }

        Widgets.Divider();
        Cost("Estimated total", status.Needed);

        if (relocating && step!.Credit == 0 && goal.ReplacesEstateId is not null)
        {
            Widgets.WrappedText(Theme.Faint, "Add what your current plot cost under Relocation below to count the relocation credit.");
        }

        if (step is { Done: false } && own.Available > step.Before)
        {
            var earlier = path.Steps.TakeWhile(s => s.Goal.Id != goal.Id).Where(s => !s.Done).ToList();
            if (earlier.Count > 0)
            {
                ImGuiHelpers.ScaledDummy(2f);
                Widgets.WrappedText(Theme.Muted, $"Earlier steps on this path ({string.Join(", ", earlier.Select(s => s.Goal.Name))}) cost {Gil.Short(earlier.Sum(s => s.Cost))} first, leaving {Gil.Short(step.Before)} of your {Gil.Short(own.Available)} for this one.");
            }
        }

        if (status.HasCommittedGil)
        {
            ImGuiHelpers.ScaledDummy(6f);
            AutoCard($"##goal-refund-{goal.Id}", Theme.Surface, () =>
            {
                ImGui.TextColored(Theme.Muted, "If your lottery entries are unsuccessful and refunded");
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Entry, $"{Gil.Short(status.IfRefunded)} gil");
                }

                var verdict = status.ShortfallIfRefunded == 0 ? "Goal fully funded" : $"Still {Gil.Short(status.ShortfallIfRefunded)} short";
                ImGui.SameLine();
                Widgets.SameLineRight(ImGui.CalcTextSize(verdict).X);
                ImGui.TextColored(status.ShortfallIfRefunded == 0 ? Theme.Entry : Theme.Results, verdict);
            }, Widgets.CardHeightFor(line * 2f));
        }

        // The Relocation editor moved here from Summary (mock-up C): Summary keeps a one-line note.
        if (goal.IsHouse)
        {
            ImGuiHelpers.ScaledDummy(6f);
            AutoCard($"##relocation-{goal.Id}", Theme.Surface, () => DrawRelocations(goal, path), Widgets.CardHeightFor(line * 3f));
        }

        ImGuiHelpers.ScaledDummy(8f);
        var characters = plugin.Store.Characters.All.Count;
        var held = Gil.Short(plugin.Store.Data.Gil.Sum(g => g.Total));
        if (Widgets.FoldRow("gil", "Gil by character", characters == 1 ? $"{held}{Lettering.Coin}" : $"{held}{Lettering.Coin} across {characters} characters", gilOpen, ImGui.GetFrameHeight() + (8 * ImGuiHelpers.GlobalScale)))
        {
            gilOpen = !gilOpen;
        }

        if (gilOpen)
        {
            DrawGil(now);
        }
    }

    /// <summary>A thin full-width rule.</summary>
    private static void Rule()
    {
        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGuiHelpers.ScaledDummy(4f);
    }
}
