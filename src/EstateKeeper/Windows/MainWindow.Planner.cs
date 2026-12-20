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
    private Guid? selectedGoal;
    private Guid? deletingGoal;
    private bool showFinishedGoals;

    private void DrawPlanner(DateTimeOffset now, LotteryState state)
    {
        var goals = plugin.Store.Data.Budgets;

        ImGui.AlignTextToFramePadding();
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "Housing Planner");
        }

        var newLabel = "+ New goal";
        Widgets.SameLineRight(ImGui.CalcTextSize(newLabel).X + (ImGui.GetStyle().FramePadding.X * 2));
        if (Widgets.PrimaryButton(newLabel))
        {
            ImGui.OpenPopup("##new-goal");
        }

        DrawNewGoalMenu(goals);

        if (goals.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Hint("Set a housing goal, such as a personal medium house or a small house for your Free Company. EstateKeeper then tracks the gil it needs, the furnishings you want for it, which plots to enter and, if it replaces a house you own, what the move costs.");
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
            if (ImGui.Checkbox($"Show completed and archived goals ({finished.Count})##finished-goals", ref showFinishedGoals))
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
            if (ImGui.Button("Done##goal-done"))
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
            case 0: DrawGoalSummary(goals, goal, own, path); break;
            case 1: DrawGoalBudget(now, goal, status, own, path); break;
            case 2: DrawGoalFurnishings(goal); break;
            default: DrawEntryPlanner(now, state, goal); break;
        }
    }

    /// <summary>A goal's own status, measured against all the gil its characters have.</summary>
    private BudgetStatus OwnStatus(Budget goal) =>
        BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist), plugin.WishCost);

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
        using var combo = ImRaii.Combo("##goal-picker", GoalLabel(goal));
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
        using var popup = ImRaii.Popup("##new-goal");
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

            ImGui.Separator();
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
            plugin.Store.Save();
        }
    }

    /// <summary>
    /// The goal card: what it is, gil have and need with a progress bar, what's left, and spendable gil kept apart
    /// from lottery deposits. The ••• menu holds everything you can do with the goal.
    /// </summary>
    /// <summary>
    /// The goal card (Renomaly approved planner-tight-concept.png, 2026-12-14): name and summary with spendable gil and
    /// lottery deposits beside them, then "49.2M of 53M gil · 93%" and the bar, with a calm status pill.
    /// </summary>
    private void DrawGoalCard(List<Budget> goals, Budget goal, BudgetStatus status, BudgetStatus own, GoalPathPlan path, DateTimeOffset now)
    {
        // Goals on the same path are explained by the path itself; only other goals "share this gil".
        var competing = goal.IsActive ? HousingGoals.Competing(goals, goal, plugin.Store.Characters.All).Where(g => path.StepOf(g) is null).ToList() : [];
        var number = path.NumberOf(goal);
        var funded = status.Funding == Funding.FullyFunded;
        var color = goal.IsActive ? funded ? Theme.Entry : Theme.Accent : Theme.Faint;

        AutoCard($"##goal-{goal.Id}", Theme.Surface, () =>
        {
            var style = ImGui.GetStyle();
            Widgets.IconTile(goal.IsHouse ? FontAwesomeIcon.Home : FontAwesomeIcon.Building, color);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, goal.Name);
            var pill = goal.Status switch
            {
                GoalStatus.Paused => ("Paused", Theme.Muted),
                GoalStatus.Completed => ("Completed", Theme.Entry),
                GoalStatus.Archived => ("Archived", Theme.Faint),
                _ => goal.Primary || HousingGoals.PrimaryOf(goals) == goal ? ("Primary", Theme.Accent) : ("Secondary", Theme.Muted),
            };
            ImGui.SameLine();
            Widgets.Pill(pill.Item1, pill.Item2);
            ImGui.TextColored(Theme.Muted, HousingGoals.Summary(goal));
            ImGui.EndGroup();

            // Spendable gil and lottery deposits, right-aligned beside the name, then the ••• menu.
            const string SpendLabel = "Spendable gil";
            const string LotteryLabel = "In the lottery";
            var spend = Gil.Short(own.Available);
            var held = Gil.Short(status.InLottery);
            float spendValue, heldValue;
            using (plugin.Fonts.Stat.Push())
            {
                spendValue = ImGui.CalcTextSize(spend).X;
                heldValue = ImGui.CalcTextSize(held).X;
            }

            var spendWidth = Math.Max(ImGui.CalcTextSize(SpendLabel).X, spendValue);
            var heldWidth = Math.Max(ImGui.CalcTextSize(LotteryLabel).X, heldValue);
            var gap = 22 * ImGuiHelpers.GlobalScale;
            var total = spendWidth + gap + heldWidth + gap + ImGui.GetFrameHeight();
            var top = ImGui.GetItemRectMin().Y - ImGui.GetWindowPos().Y + ImGui.GetScrollY();
            var showStats = ImGui.GetContentRegionAvail().X - style.ItemSpacing.X > total + ImGui.CalcTextSize(HousingGoals.Summary(goal)).X;
            if (showStats)
            {
                Widgets.SameLineRight(total);
                RightStat(SpendLabel, spend, Theme.Text, spendWidth, null);
                ImGui.SameLine(0, gap);
                RightStat(LotteryLabel, held, status.InLottery > 0 ? Theme.Results : Theme.Text, heldWidth, "Gil held in lottery entries. You only get it back if an entry is unsuccessful and you collect the refund.");
                ImGui.SameLine(0, gap);
            }
            else
            {
                Widgets.SameLineRight(ImGui.GetFrameHeight());
            }

            ImGui.SetCursorPosY(top + ((ImGui.GetTextLineHeightWithSpacing() * 2) - ImGui.GetFrameHeight()) / 2);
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

            // Narrow cards: the two numbers go on their own line.
            if (!showStats)
            {
                ImGui.TextColored(Theme.Muted, $"{SpendLabel} {spend} · {LotteryLabel.ToLowerInvariant()} {held}");
            }

            ImGuiHelpers.ScaledDummy(4f);
            var lineTop = ImGui.GetCursorPosY();
            using (plugin.Fonts.Display.Push())
            {
                ImGui.TextColored(Theme.Text, Gil.Short(status.Available));
            }

            var big = ImGui.GetItemRectSize().Y;
            ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorPosY(lineTop + big - ImGui.GetTextLineHeight() - (4 * ImGuiHelpers.GlobalScale));
            ImGui.TextColored(Theme.Muted, $"of {Gil.Short(status.Needed)} gil · {Math.Min(status.Progress, 1f) * 100:0}%");
            // A completed or archived goal's gil is spent: its title pill says so, and a funding pill would mislead.
            var finished = goal.Status is GoalStatus.Completed or GoalStatus.Archived;
            var (label, labelColor) = FundingLabel(status);
            if (!finished)
            {
                Widgets.SameLineRight(Widgets.PillWidth(label));
                ImGui.SetCursorPosY(lineTop + big - ImGui.GetTextLineHeight() - (6 * ImGuiHelpers.GlobalScale));
                Widgets.Pill(label, labelColor);
            }

            if (!finished && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(status.Funding switch
                {
                    Funding.FullyFunded => "Your spendable gil covers this goal.",
                    Funding.FundedIfRefunded => "Covered once your lottery deposits come back as refunds.",
                    _ => $"{Gil.Full(status.Shortfall)} more needed.",
                });
            }

            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), lineTop + big + style.ItemSpacing.Y));
            Widgets.ProgressLine(status.Progress, color);

            if (path.IsSequential && goal.IsActive && number > 0)
            {
                var step = path.Steps[number - 1];
                var earlier = path.Steps.Take(number - 1).Where(s => !s.Done).ToList();
                var later = path.Steps.Skip(number).FirstOrDefault(s => !s.Done);
                var text = earlier.Count > 0
                    ? $"Step {number} of {path.Steps.Count}: counts the gil left after {earlier[^1].Goal.Name}"
                    : later is not null
                        ? $"Step {number} of {path.Steps.Count}: {later.Goal.Name} gets the gil left after this"
                        : $"Step {number} of {path.Steps.Count}";
                if (step.Kind == PathStepKind.Relocation && step.Credit > 0)
                {
                    text += $" · {Gil.Short(step.Credit)} relocation credit";
                }

                ImGui.TextColored(Theme.Muted, text);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(earlier.Count > 0
                        ? $"Your spendable gil is {Gil.Full(own.Available)}. The earlier steps on this path cost {Gil.Full(earlier.Sum(s => s.Cost))} of it first."
                        : "Goals on a path are bought in order, so the next step is measured on what this one leaves. See Goal path in Summary.");
                }
            }

            if (competing.Count > 0)
            {
                ImGui.TextColored(Theme.Results, competing.Count == 1
                    ? $"Shares this gil with {competing[0].Name}"
                    : $"Shares this gil with {competing.Count} other goals");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("These goals count some of the same characters' gil, so the same gil can't pay for both. See Summary.");
                }
            }

            if (status.StaleCharacters > 0)
            {
                ImGui.TextColored(Theme.Faint, $"{status.StaleCharacters} character(s) in this goal haven't been seen yet, so their gil isn't counted.");
            }
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 5.5f));
    }

    /// <summary>A small right-aligned stat: a faint label over a value, in a column <paramref name="width"/> wide.</summary>
    private void RightStat(string label, string value, Vector4 color, float width, string? tooltip)
    {
        ImGui.BeginGroup();
        var x = ImGui.GetCursorPosX();
        ImGui.SetCursorPosX(x + width - ImGui.CalcTextSize(label).X);
        ImGui.TextColored(Theme.Faint, label);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.SetCursorPosX(x + width - ImGui.CalcTextSize(value).X);
            ImGui.TextColored(color, value);
        }

        ImGui.EndGroup();
        if (tooltip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tooltip);
        }
    }

    /// <summary>The ••• menu: edit, primary, pause, complete, archive, what it leads to, matching plots and delete.</summary>
    private void DrawGoalMenu(List<Budget> goals, Budget goal, DateTimeOffset now)
    {
        using var popup = ImRaii.Popup($"##goal-actions-{goal.Id}");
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

        ImGui.Separator();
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

        ImGui.Separator();
        DrawLeadsToMenu(goals, goal);

        ImGui.Separator();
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
        using var modal = ImRaii.PopupModal(popupId, ref open, ImGuiWindowFlags.AlwaysAutoResize);
        if (!modal)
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
        ImGui.TextColored(Theme.Text, $"Delete \"{goal.Name}\"?");
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 26);
        ImGui.TextColored(Theme.Muted, "This can't be undone. Its budget lines and preferences are removed"
            + (items > 0 ? $", and its {items} furnishing wishlist item(s) move to another goal." : ".")
            + " Archiving keeps it for reference: it stops counting towards recommendations and can be made active again later.");
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(4f);

        // Archive is the gentler choice, so it comes first: the goal is kept for reference but stops counting.
        var deleted = false;
        if (goal.Status != GoalStatus.Archived)
        {
            if (Widgets.PrimaryButton("Archive instead"))
            {
                HousingGoals.SetStatus(goals, goal, GoalStatus.Archived, now);
                showFinishedGoals = true;
                deletingGoal = null;
                plugin.Store.Save();
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
        }

        ImGui.PushStyleColor(ImGuiCol.Button, Theme.WithAlpha(Theme.Danger, 0.8f));
        if (ImGui.Button("Delete permanently"))
        {
            HousingGoals.Remove(goals, goal, now);
            DecorProjects.SyncGoals(plugin.Store.Data.DecorProjects, plugin.Store.Data.Wishlist, goals.Select(g => g.Id));
            HousingGoals.AdoptLooseItems(goals, plugin.Store.Data.Wishlist);
            selectedGoal = null;
            editingBudget = null;
            deleted = true;
        }

        ImGui.PopStyleColor();
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            deletingGoal = null;
            ImGui.CloseCurrentPopup();
        }

        if (deleted)
        {
            deletingGoal = null;
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
        }

        return deleted;
    }

    /// <summary>Opens the Plots tab filtered to what the goal is after.</summary>
    private void FindPlotsFor(Budget goal)
    {
        HousingGoals.Apply(goal, plugin.Store.Data.PlotFilter);
        plugin.Store.Save();
        Navigate(Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Plots));
    }

    /// <summary>
    /// Summary (Renomaly approved planner-tight-concept.png, 2026-12-14): the preferences as a grid with Edit and Find
    /// matching plots in its title, Goal path and Relocation as small cards beside it (explanations in the ⓘ hover),
    /// then the goals that share its gil. Narrow windows stack the cards.
    /// </summary>
    private void DrawGoalSummary(List<Budget> goals, Budget goal, BudgetStatus own, GoalPathPlan path)
    {
        var wide = ImGui.GetContentRegionAvail().X >= 640 * ImGuiHelpers.GlobalScale;
        if (wide)
        {
            using (var columns = ImRaii.Table("##goal-summary", 2, ImGuiTableFlags.SizingStretchProp))
            {
                if (columns)
                {
                    ImGui.TableSetupColumn("##prefs", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                    ImGui.TableSetupColumn("##side", ImGuiTableColumnFlags.WidthStretch, 1f);
                    ImGui.TableNextColumn();
                    DrawPreferencesCard(goal, path);
                    ImGui.TableNextColumn();
                    DrawGoalPathCard(goals, goal, path);
                    if (goal.IsHouse)
                    {
                        ImGuiHelpers.ScaledDummy(4f);
                        AutoCard($"##relocation-{goal.Id}", Theme.Surface, () => DrawRelocations(goal), Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 3f));
                    }
                }
            }
        }
        else
        {
            DrawPreferencesCard(goal, path);
            ImGuiHelpers.ScaledDummy(4f);
            DrawGoalPathCard(goals, goal, path);
            if (goal.IsHouse)
            {
                ImGuiHelpers.ScaledDummy(4f);
                AutoCard($"##relocation-{goal.Id}", Theme.Surface, () => DrawRelocations(goal), Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 3f));
            }
        }

        // Independent goals drawing on the same gil. Goals on this goal's path are costed in order by the Goal path
        // card, so they aren't added up here (that double-counted a relocation as a second full purchase).
        var competing = goal.IsActive ? HousingGoals.Competing(goals, goal, plugin.Store.Characters.All).Where(g => path.StepOf(g) is null).ToList() : [];
        if (competing.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(6f);
            Widgets.Eyebrow("Goals sharing this gil");
            var status = own;
            long total = path.IsSequential ? path.Total : own.Needed;
            var count = competing.Count + (path.IsSequential ? path.Steps.Count(s => !s.Done) : 1);
            foreach (var other in competing)
            {
                // Another path's step counts what it costs on that path (after its relocation credit, without a second
                // permit), so every view of the same goals adds up to the same total (QA on PR 66).
                var otherPath = PathPlanOf(goals, other);
                var needed = GoalPathMath.StatusOnPath(OwnStatus(other), otherPath.StepOf(other)).Needed;
                total += needed;
                var row = RowStart();
                ImGui.TextColored(Theme.Text, other.Name);
                if (otherPath.IsSequential)
                {
                    ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
                    ImGui.TextColored(Theme.Faint, $"step {otherPath.NumberOf(other)} of {otherPath.Steps.Count}");
                }

                var need = $"needs {Gil.Short(needed)}";
                Widgets.SameLineRight(ImGui.CalcTextSize(need).X);
                ImGui.TextColored(Theme.Muted, need);
                if (RowClicked(row, "Open this goal"))
                {
                    selectedGoal = other.Id;
                }
            }

            var verdict = status.Available >= total
                ? $"Your spendable gil ({Gil.Short(status.Available)}) covers all {count} goals ({Gil.Short(total)})."
                : $"Together these goals need {Gil.Short(total)}, and this gil ({Gil.Short(status.Available)}) can only be spent once.";
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(status.Available >= total ? Theme.Entry : Theme.Results, verdict);
            ImGui.PopTextWrapPos();
        }
    }

    /// <summary>A small card's title: faint capitals, with an optional ⓘ on the right that explains the card.</summary>
    private static void CardTitle(string title, string? info, float rightReserve = 0)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, title.ToUpperInvariant());
        if (info is null)
        {
            return;
        }

        string glyph;
        float width;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            glyph = FontAwesomeIcon.InfoCircle.ToIconString();
            width = ImGui.CalcTextSize(glyph).X;
        }

        Widgets.SameLineRight(width + rightReserve);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Faint, glyph);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(info);
        }
    }

    private void DrawPreferencesCard(Budget goal, GoalPathPlan path)
    {
        // A later path step that moves the earlier step's house is a relocation even without an owned house picked.
        var purchase = path.StepOf(goal) is { Kind: PathStepKind.Relocation } ? "Relocation" : HousingGoals.PurchaseType(goal);
        AutoCard($"##prefs-{goal.Id}", Theme.Surface, () =>
        {
            var style = ImGui.GetStyle();
            var editLabel = editingBudget == goal.Id ? "Done editing" : "Edit";
            const string FindLabel = "Find matching plots";
            var buttons = ImGui.CalcTextSize(editLabel).X + (style.FramePadding.X * 2)
                + (goal.IsHouse ? ImGui.CalcTextSize(FindLabel).X + (style.FramePadding.X * 2) + style.ItemSpacing.X : 0);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, "GOAL PREFERENCES");
            Widgets.SameLineRight(buttons);
            if (ImGui.Button($"{editLabel}##sum-edit"))
            {
                editingBudget = editingBudget == goal.Id ? null : goal.Id;
                plugin.Store.Save();
            }

            if (goal.IsHouse)
            {
                ImGui.SameLine();
                if (Widgets.PrimaryButton($"{FindLabel}##sum-plots"))
                {
                    FindPlotsFor(goal);
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Opens the Plots tab filtered to this goal's size, ownership, districts and price.");
                }
            }

            ImGuiHelpers.ScaledDummy(4f);
            var cells = new (string Label, string Value)[]
            {
                ("Ownership", !goal.IsHouse ? "Personal" : goal.Buyer == BuyerType.FreeCompany ? "Free Company" : "Personal"),
                ("Size", goal.Size?.ToString() ?? "Apartment"),
                ("World", goal.World.Length > 0 ? goal.World : "Home world"),
                ("Districts", goal.Districts.Count == 0 ? "Any" : string.Join(", ", goal.Districts.Select(d => HousingInfo.Name(d).Replace("The ", string.Empty, StringComparison.Ordinal)))),
                ("Purchase", purchase),
                ("Whose gil counts", ScopeLabel(goal)),
            };
            var columns = ImGui.GetContentRegionAvail().X >= 420 * ImGuiHelpers.GlobalScale ? 3 : 2;
            using var grid = ImRaii.Table($"##prefs-grid-{goal.Id}", columns, ImGuiTableFlags.SizingStretchSame);
            if (!grid)
            {
                return;
            }

            foreach (var (label, value) in cells)
            {
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Faint, label);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
                ImGui.TextWrapped(value);
                ImGui.PopStyleColor();
                ImGuiHelpers.ScaledDummy(3f);
            }
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 6f));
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
            var leadsWidth = ImGui.CalcTextSize(LeadsLabel).X + (ImGui.GetStyle().FramePadding.X * 2);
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
                    ImGui.TextColored(step.Goal.Id == goal.Id ? Theme.Text : Theme.Muted, $"{i + 1} · {step.Goal.Name}");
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
                        ImGui.TextColored(Theme.Faint, string.Join(' ', parts) + (step.PermitSkipped > 0 ? " · no new permit" : string.Empty));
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
                    var figures = $"{Gil.Short(plan.Total)} · have {Gil.Short(plan.Have)} · ";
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

            if (ImGui.Button($"{LeadsLabel}##leads-button-{goal.Id}"))
            {
                ImGui.OpenPopup($"##leads-popup-{goal.Id}");
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Link this goal to the one that follows it.");
            }

            using var popup = ImRaii.Popup($"##leads-popup-{goal.Id}");
            if (popup)
            {
                DrawLeadsToItems(goals, goal);
            }
        }, Widgets.CardHeightFor(line * rows));
    }

    /// <summary>A calm status: amber "N gil to go" rather than red "Insufficient funds" (Renomaly, 2026-12-14).</summary>
    private static (string Label, Vector4 Color) FundingLabel(BudgetStatus status) => status.Funding switch
    {
        Funding.FullyFunded => ("Fully funded", Theme.Entry),
        Funding.FundedIfRefunded => ("Funded if lottery refunded", Theme.Results),
        _ => ($"{Gil.Short(status.Shortfall)} gil to go", Theme.Results),
    };

    /// <summary>Finances: where the gil is, what the goal costs line by line, and what a refund would change.</summary>
    private void DrawGoalBudget(DateTimeOffset now, Budget goal, BudgetStatus status, BudgetStatus own, GoalPathPlan path)
    {
        var step = path.StepOf(goal);
        var line = ImGui.GetTextLineHeightWithSpacing();

        // Spendable gil and gil tied up in lotteries, kept apart.
        Widgets.Card($"##goal-gil-{goal.Id}", Widgets.CardHeightFor(line * 4.4f), () =>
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
            ImGui.Separator();
            ImGui.TextColored(Theme.Muted, "Total including lottery deposits");
            var total = Gil.Full(own.IfRefunded);
            Widgets.SameLineRight(ImGui.CalcTextSize(total).X);
            ImGui.TextColored(Theme.Text, total);
        });

        ImGuiHelpers.ScaledDummy(6f);

        void Cost(string label, long amount, Vector4? color = null)
        {
            ImGui.TextColored(color ?? Theme.Text, label);
            var text = Gil.Full(amount);
            Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
            ImGui.TextColored(color ?? Theme.Text, text);
        }

        // A relocation step: the credit comes off the plot price in game, and the house moves, so no permit is bought.
        var relocating = step is { Done: false, Kind: PathStepKind.Relocation };
        Cost(goal.IsHouse ? "Plot purchase" : "Purchase", own.Goal);
        if (relocating && step!.Credit > 0)
        {
            Cost("Relocation credit (about 15% of the old plot's price)", -step.Credit, Theme.Entry);
        }

        foreach (var cost in goal.Lines)
        {
            if (relocating && GoalPathMath.IsPermit(cost))
            {
                ImGui.TextColored(Theme.Faint, $"{cost.Title} · not needed when relocating");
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

        ImGui.Separator();
        Cost("Estimated total", status.Needed);

        if (relocating && step!.Credit == 0 && goal.ReplacesEstateId is not null)
        {
            ImGui.TextColored(Theme.Faint, "Add what your current plot cost under Relocation in Summary to count the relocation credit.");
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
            Widgets.Card($"##goal-refund-{goal.Id}", Widgets.CardHeightFor(line * 2.4f), () =>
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
            });
        }

        ImGuiHelpers.ScaledDummy(8f);
        if (ImGui.CollapsingHeader("Gil by character"))
        {
            DrawGil(now);
        }
    }
}
