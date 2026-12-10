using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// Planner tab: housing goals. Each goal (say, a personal medium house) has a summary card and four sections:
/// Budget, Furnishings, Strategy and Relocation, all reading the goal's size, ownership, districts and budget.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] GoalSections = ["Budget", "Furnishings", "Strategy", "Relocation"];
    private int goalSection;
    private Guid? selectedGoal;

    private void DrawPlanner(DateTimeOffset now, LotteryState state)
    {
        var goals = plugin.Store.Data.Budgets;

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Housing Planner");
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

        var goal = goals.FirstOrDefault(g => g.Id == selectedGoal) ?? goals[0];
        if (goals.Count > 1)
        {
            ImGuiHelpers.ScaledDummy(2f);
            var index = goals.IndexOf(goal);
            if (Widgets.Segmented("goals", goals.Select(g => g.Name).ToList(), ref index))
            {
                goal = goals[index];
                selectedGoal = goal.Id;
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        var status = BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist));
        var focused = BeginFocus(Core.Dashboard.NavTarget.GoalKey(goal.Id));
        var removeGoal = DrawGoalCard(goal, status);
        EndFocus(focused);
        if (removeGoal)
        {
            goals.Remove(goal);
            selectedGoal = null;
            HousingGoals.AdoptLooseItems(goals, plugin.Store.Data.Wishlist);
            plugin.Store.Save();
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
        Widgets.Segmented("goal-sections", GoalSections, ref goalSection);
        ImGuiHelpers.ScaledDummy(6f);
        switch (goalSection)
        {
            case 0: DrawGoalBudget(now, goal, status); break;
            case 1: DrawWishlist(now, goal); break;
            case 2: DrawEntryPlanner(now, state, goal); break;
            default: DrawRelocations(goal); break;
        }
    }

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
            HousingGoals.AdoptLooseItems(goals, plugin.Store.Data.Wishlist);
            plugin.Store.Save();
        }
    }

    /// <summary>The goal's summary: what it is, the gil it needs, what's available and what's tied up in lotteries. Returns true when removed.</summary>
    private bool DrawGoalCard(Budget goal, BudgetStatus status)
    {
        var line = ImGui.GetTextLineHeightWithSpacing();
        var rows = 7.4f + (status.HasCommittedGil ? 1 : 0) + (status.StaleCharacters > 0 ? 1 : 0);
        var removed = false;

        Widgets.Card($"##goal-{goal.Id}", Widgets.CardHeightFor(line * rows), () =>
        {
            Widgets.IconTile(goal.IsHouse ? FontAwesomeIcon.Home : FontAwesomeIcon.Building, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, goal.Name);
            ImGui.TextColored(Theme.Muted, $"{HousingGoals.Describe(goal)} · {ScopeLabel(goal)}");
            ImGui.EndGroup();

            var editing = editingBudget == goal.Id;
            Widgets.SameLineRight((ImGui.GetFrameHeight() * 2) + ImGui.GetStyle().ItemSpacing.X);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##edit-goal-{goal.Id}", editing ? FontAwesomeIcon.Check : FontAwesomeIcon.Pen))
            {
                editingBudget = editing ? null : goal.Id;
                plugin.Store.Save();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(editing ? "Done" : "Edit goal");
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            {
                removed = Widgets.IconButton($"##remove-goal-{goal.Id}", FontAwesomeIcon.TrashAlt);
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip("Hold Ctrl and click to remove this goal.");
            }

            ImGui.PopStyleColor();
            ImGui.Separator();

            // Three figures across: what it needs, what can be spent now, what's still missing.
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var width = (ImGui.GetContentRegionAvail().X - (spacing * 2)) / 3;
            var startX = ImGui.GetCursorPosX();
            void Figure(int column, string label, string value, Vector4 color)
            {
                if (column > 0)
                {
                    ImGui.SameLine(startX + (column * (width + spacing)));
                }

                ImGui.BeginGroup();
                ImGui.TextColored(Theme.Muted, label);
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(color, value);
                }

                ImGui.EndGroup();
            }

            Figure(0, "Target budget", Gil.Short(status.Needed), Theme.Text);
            Figure(1, "Available gil", Gil.Short(status.Available), Theme.Text);
            Figure(2, "Still needed", Gil.Short(status.Shortfall), status.Shortfall == 0 ? Theme.Entry : Theme.Results);

            Widgets.ProgressLine(status.Progress, status.Funding == Funding.FullyFunded ? Theme.Entry : Theme.Accent);
            ImGui.TextColored(Theme.Muted, $"{status.Progress * 100:0}% funded with available gil");
            var (label, color) = FundingLabel(status.Funding);
            Widgets.SameLineRight(Widgets.PillWidth(label));
            Widgets.Pill(label, color);

            if (status.HasCommittedGil)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Results, FontAwesomeIcon.Lock.ToIconString());
                }

                ImGui.SameLine();
                ImGui.TextColored(Theme.Results, $"Gil currently committed: {Gil.Short(status.InLottery)} held in lottery entries");
            }

            if (status.StaleCharacters > 0)
            {
                ImGui.TextColored(Theme.Faint, $"{status.StaleCharacters} character(s) in this goal haven't been seen yet, so their gil isn't counted.");
            }
        });

        return removed;
    }

    private static (string Label, Vector4 Color) FundingLabel(Funding funding) => funding switch
    {
        Funding.FullyFunded => ("Fully funded", Theme.Entry),
        Funding.FundedIfRefunded => ("Funded if lottery refunded", Theme.Results),
        _ => ("Insufficient funds", Theme.Danger),
    };

    /// <summary>Budget section: where the gil is, what the goal costs line by line, and what a refund would change.</summary>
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

            Row(Theme.Entry, "Available gil", status.Available);
            Row(Theme.Results, "Gil held in lotteries", status.InLottery);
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
            Cost("Furnishing wishlist", HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist).Sum(w => w.RemainingCost));
        }

        ImGui.Separator();
        Cost("Estimated total", status.Needed);

        if (goal.ReplacesEstateId is { } replaced && plugin.Store.Data.Relocations.FirstOrDefault(r => r.EstateId == replaced) is { } move)
        {
            var refund = RelocationMath.Cost(move).Refund;
            ImGui.TextColored(Theme.Faint, $"Selling your current house back would return about {Gil.Full(refund)} gil (see Relocation). Not counted above.");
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
