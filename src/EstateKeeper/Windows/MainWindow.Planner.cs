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
        var status = BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist), plugin.WishCost);
        var focused = BeginFocus(Core.Dashboard.NavTarget.GoalKey(goal.Id));
        DrawGoalCard(goals, goal, status, now);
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
            case 0: DrawGoalSummary(goals, goal, status); break;
            case 1: DrawGoalBudget(now, goal, status); break;
            case 2: DrawGoalFurnishings(goal); break;
            default: DrawEntryPlanner(now, state, goal); break;
        }
    }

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
    private void DrawGoalCard(List<Budget> goals, Budget goal, BudgetStatus status, DateTimeOffset now)
    {
        var competing = goal.IsActive ? HousingGoals.Competing(goals, goal, plugin.Store.Characters.All) : [];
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
            var spend = Gil.Short(status.Available);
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
            var (label, labelColor) = FundingLabel(status);
            Widgets.SameLineRight(Widgets.PillWidth(label));
            ImGui.SetCursorPosY(lineTop + big - ImGui.GetTextLineHeight() - (6 * ImGuiHelpers.GlobalScale));
            Widgets.Pill(label, labelColor);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(status.Funding switch
                {
                    Funding.FullyFunded => "Your spendable gil covers this goal.",
                    Funding.FundedIfRefunded => "Covered once your lottery deposits come back as refunds.",
                    _ => $"{Gil.Full(status.Shortfall)} more spendable gil needed.",
                });
            }

            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), lineTop + big + style.ItemSpacing.Y));
            Widgets.ProgressLine(status.Progress, color);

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
            goal.NextGoalId = null;
            plugin.Store.Save();
        }

        foreach (var other in goals.Where(g => g.Id != goal.Id))
        {
            var allowed = HousingGoals.CanLeadTo(goals, goal, other);
            if (ImGui.MenuItem($"{other.Name}##leads-{other.Id}", string.Empty, other.Id == goal.NextGoalId, allowed))
            {
                goal.NextGoalId = other.Id;
                plugin.Store.Save();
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
    private void DrawGoalSummary(List<Budget> goals, Budget goal, BudgetStatus status)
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
                    DrawPreferencesCard(goal);
                    ImGui.TableNextColumn();
                    DrawGoalPathCard(goals, goal);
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
            DrawPreferencesCard(goal);
            ImGuiHelpers.ScaledDummy(4f);
            DrawGoalPathCard(goals, goal);
            if (goal.IsHouse)
            {
                ImGuiHelpers.ScaledDummy(4f);
                AutoCard($"##relocation-{goal.Id}", Theme.Surface, () => DrawRelocations(goal), Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 3f));
            }
        }

        // Goals drawing on the same gil.
        var competing = goal.IsActive ? HousingGoals.Competing(goals, goal, plugin.Store.Characters.All) : [];
        if (competing.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(6f);
            Widgets.Eyebrow("Goals sharing this gil");
            long total = status.Needed;
            foreach (var other in competing)
            {
                var o = BudgetMath.Status(other, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, HousingGoals.ItemsFor(other, plugin.Store.Data.Wishlist), plugin.WishCost);
                total += o.Needed;
                var row = RowStart();
                ImGui.TextColored(Theme.Text, other.Name);
                var need = $"needs {Gil.Short(o.Needed)}";
                Widgets.SameLineRight(ImGui.CalcTextSize(need).X);
                ImGui.TextColored(Theme.Muted, need);
                if (RowClicked(row, "Open this goal"))
                {
                    selectedGoal = other.Id;
                }
            }

            var verdict = status.Available >= total
                ? $"Your spendable gil ({Gil.Short(status.Available)}) covers all {competing.Count + 1} goals ({Gil.Short(total)})."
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

    private void DrawPreferencesCard(Budget goal)
    {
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
                ("Purchase", HousingGoals.PurchaseType(goal)),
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

    /// <summary>Where the goal sits on its path, such as a small FC house now leading to a large one later.</summary>
    private void DrawGoalPathCard(List<Budget> goals, Budget goal)
    {
        var path = HousingGoals.Path(goals, goal);
        AutoCard($"##path-{goal.Id}", Theme.Surface, () =>
        {
            CardTitle("Goal path", "Link goals into a path with \"Leads to\", such as a small FC house now and a large one later. Each step shows how funded it is.");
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
                for (var i = 0; i < path.Count; i++)
                {
                    var step = path[i];
                    var stepStatus = BudgetMath.Status(step, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, HousingGoals.ItemsFor(step, plugin.Store.Data.Wishlist), plugin.WishCost);
                    var done = step.Status == GoalStatus.Completed;
                    var row = RowStart();
                    Widgets.Dot(done ? Theme.Entry : step.Id == goal.Id ? Theme.Accent : Theme.Faint);
                    ImGui.SameLine();
                    ImGui.TextColored(step.Id == goal.Id ? Theme.Text : Theme.Muted, $"Step {i + 1}: {step.Name}");
                    var state = done ? "Completed"
                        : step.Status == GoalStatus.Archived ? "Archived"
                        : step.Status == GoalStatus.Paused ? "Paused"
                        : $"{stepStatus.Progress * 100:0}% funded";
                    Widgets.SameLineRight(ImGui.CalcTextSize(state).X);
                    ImGui.TextColored(done ? Theme.Entry : Theme.Muted, state);
                    if (step.Id != goal.Id && RowClicked(row, "Open this goal"))
                    {
                        selectedGoal = step.Id;
                    }
                }

                var current = path.FirstOrDefault(g => g.Status != GoalStatus.Completed && g.Status != GoalStatus.Archived);
                ImGui.TextColored(Theme.Faint, current is null
                    ? "Every step on this path is done."
                    : $"Now working on step {path.ToList().IndexOf(current) + 1} of {path.Count}: {current.Name}.");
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
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 2.4f));
    }

    /// <summary>A calm status: amber "N gil to go" rather than red "Insufficient funds" (Renomaly, 2026-12-14).</summary>
    private static (string Label, Vector4 Color) FundingLabel(BudgetStatus status) => status.Funding switch
    {
        Funding.FullyFunded => ("Fully funded", Theme.Entry),
        Funding.FundedIfRefunded => ("Funded if lottery refunded", Theme.Results),
        _ => ($"{Gil.Short(status.Shortfall)} gil to go", Theme.Results),
    };

    /// <summary>Finances: where the gil is, what the goal costs line by line, and what a refund would change.</summary>
    private void DrawGoalBudget(DateTimeOffset now, Budget goal, BudgetStatus status)
    {
        var line = ImGui.GetTextLineHeightWithSpacing();

        // Spendable gil and gil tied up in lotteries, kept apart.
        Widgets.Card($"##goal-gil-{goal.Id}", Widgets.CardHeightFor(line * 4.4f), () =>
        {
            void Row(Vector4 dot, string label, long amount)
            {
                Widgets.Dot(dot);
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, label);
                var text = $"{Gil.Full(amount)} gil";
                Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
                ImGui.TextColored(Theme.Text, text);
            }

            Row(Theme.Entry, "Spendable gil", status.Available);
            Row(Theme.Results, "Lottery deposits", status.InLottery);
            Widgets.SplitBar(status.Available, status.InLottery, Theme.Entry, Theme.Results);
            ImGui.Separator();
            ImGui.TextColored(Theme.Muted, "Total including lottery deposits");
            var total = $"{Gil.Full(status.IfRefunded)} gil";
            Widgets.SameLineRight(ImGui.CalcTextSize(total).X);
            ImGui.TextColored(Theme.Text, total);
        });

        ImGuiHelpers.ScaledDummy(6f);

        void Cost(string label, long amount, Vector4? color = null)
        {
            ImGui.TextColored(color ?? Theme.Text, label);
            var text = $"{Gil.Full(amount)} gil";
            Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
            ImGui.TextColored(color ?? Theme.Text, text);
        }

        Cost(goal.IsHouse ? "Plot purchase" : "Purchase", status.Goal);
        foreach (var cost in goal.Lines)
        {
            Cost(cost.Title, cost.Amount);
        }

        if (goal.IncludeWishlist)
        {
            Cost("Furnishing wishlist", HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist).Sum(plugin.WishCost));
        }

        ImGui.Separator();
        Cost("Estimated total", status.Needed);

        if (goal.ReplacesEstateId is { } replaced && plugin.Store.Data.Relocations.FirstOrDefault(r => r.EstateId == replaced) is { } move)
        {
            var refund = RelocationMath.Cost(move).Refund;
            ImGui.TextColored(Theme.Faint, $"Selling your current house back would return about {Gil.Full(refund)} gil (see Summary). Not counted above.");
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
