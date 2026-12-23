using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>Planner goal sections: what a move would cost (Relocation). The Strategy section is in MainWindow.Strategy.cs.</summary>
internal sealed partial class MainWindow
{
    private readonly Dictionary<ulong, bool> planIncluded = [];
    private long planLimit;
    private Guid? editingRelocation;

    private void DrawRelocations(Budget goal, GoalPathPlan path)
    {
        CardTitle("Relocation", "If this goal replaces a house you own (a move or an upgrade): what it costs after the refund, and which furnishings wouldn't come along. The refund share and item limits are from the housing guide; check them in game before you move.");

        // A later path step already moves the earlier step's house: offering "Moving from" that same house again
        // counted the move twice (deferred from PR 66).
        var number = path.NumberOf(goal);
        if (goal.ReplacesEstateId is null && number > 1 && path.StepOf(goal) is { Kind: PathStepKind.Relocation } step)
        {
            var previous = path.Steps[number - 2].Goal;
            Widgets.WrappedText(Theme.Muted, $"This step moves the house from {previous.Name}. Its relocation credit"
                + (step.Credit > 0 ? $" ({Gil.Short(step.Credit)})" : string.Empty) + " is counted on the goal path, and no new permit is needed.");
            return;
        }

        var plans = plugin.Store.Data.Relocations;
        var houses = plugin.Store.Estates.All.Where(e => e.Kind is EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse).ToList();
        RelocationPlan? remove = null;
        foreach (var plan in plans.Where(p => p.EstateId == goal.ReplacesEstateId).ToList())
        {
            var estate = houses.FirstOrDefault(e => e.Id == plan.EstateId);
            if (DrawRelocation(plan, estate))
            {
                remove = plan;
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (remove is not null)
        {
            plans.Remove(remove);
            plugin.Store.Save();
        }

        if (houses.Count == 0)
        {
            Widgets.Hint("Not replacing a house. Houses you own show here once you've visited them with EstateKeeper running.");
            return;
        }

        if (goal.ReplacesEstateId is { } replaced && plans.Any(p => p.EstateId == replaced))
        {
            if (ImGui.SmallButton("This goal doesn't replace a house"))
            {
                goal.ReplacesEstateId = null;
                plugin.Store.Save();
            }

            return;
        }

        ImGui.TextColored(Theme.Muted, "Moving from:");
        foreach (var house in houses)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"{house.Label}##reloc-{house.Id}"))
            {
                goal.ReplacesEstateId = house.Id;
                var plan = new RelocationPlan
                {
                    EstateId = house.Id,
                    FromSize = PlotSize.Small,
                    FromPrice = RelocationMath.DefaultPrice(PlotSize.Small),
                    TargetSize = goal.Size ?? PlotSize.Medium,
                    TargetPrice = goal.IsHouse ? goal.GoalGil : RelocationMath.DefaultPrice(PlotSize.Medium),
                };
                plans.Add(plan);
                editingRelocation = plan.Id;
                plugin.Store.Save();
            }
        }
    }

    /// <summary>Draws a relocation card. Returns true when its remove button was clicked.</summary>
    private bool DrawRelocation(RelocationPlan plan, Estate? estate)
    {
        var cost = RelocationMath.Cost(plan);
        var editing = editingRelocation == plan.Id;
        var warnings = RelocationWarnings(plan, cost, estate);
        var rows = 3.6f + warnings.Count + (editing ? 7.5f : 0);
        var removed = false;

        AutoCard($"##reloc-{plan.Id}", Theme.Surface, () =>
        {
            Widgets.IconTile(FontAwesomeIcon.TruckMoving, Theme.Accent);
            ImGui.SameLine();

            // The words give way to the edit and remove icons, which must never be pushed off the card (QA on PR 90).
            var iconsWidth = (ImGui.GetFrameHeight() * 2) + ImGui.GetStyle().ItemSpacing.X;
            var room = ImGui.GetContentRegionAvail().X - iconsWidth - ImGui.GetStyle().ItemSpacing.X;
            void Fit(Vector4 colour, string text, string? shorter = null)
            {
                var shown = ImGui.CalcTextSize(text).X <= room ? text : FitText(shorter ?? text, room);
                ImGui.TextColored(colour, shown);
                if (shown != text && ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(text);
                }
            }

            ImGui.BeginGroup();
            Fit(Theme.Text, $"{estate?.Label ?? "A house you no longer own"} → {(plan.TargetLabel.Length > 0 ? plan.TargetLabel : $"a {plan.TargetSize.ToString().ToLowerInvariant()} plot")}");
            var costs = $"{plan.FromSize} to {plan.TargetSize} · costs {Gil.Full(Math.Max(0, cost.NetCost))}";
            Fit(Theme.Muted, $"{costs} after a {Gil.Full(cost.Refund)} refund", costs);
            ImGui.EndGroup();

            Widgets.SameLineRight(iconsWidth);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##edit-reloc-{plan.Id}", editing ? FontAwesomeIcon.Check : FontAwesomeIcon.Pen))
            {
                editingRelocation = editing ? null : plan.Id;
                plugin.Store.Save();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(editing ? "Done editing" : "Edit this move");
            }

            ImGui.SameLine();
            removed = Widgets.IconButton($"##rm-reloc-{plan.Id}", FontAwesomeIcon.TrashAlt);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Remove this move");
            }

            ImGui.PopStyleColor();

            Widgets.WrappedText(Theme.Faint, $"New plot {Gil.Full(plan.TargetPrice)} - refund {Gil.Full(cost.Refund)} ({RelocationMath.RefundShare:P0} of {Gil.Full(plan.FromPrice)})");
            foreach (var warning in warnings)
            {
                Widgets.WrappedText(Theme.Results, warning);
            }

            if (editing)
            {
                DrawRelocationEditor(plan);
            }
        }, estimate: Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * rows));

        return removed;
    }

    private static List<string> RelocationWarnings(RelocationPlan plan, RelocationCost cost, Estate? estate)
    {
        var warnings = new List<string>();
        if (cost.IndoorOver > 0 || cost.OutdoorOver > 0)
        {
            warnings.Add($"The move can't finish until the house and its storeroom hold at most {RelocationMath.IndoorCarried} indoor and {RelocationMath.OutdoorCarried} outdoor furnishings "
                + $"({cost.IndoorOver} indoor and {cost.OutdoorOver} outdoor too many). Chocobo stables and aetherytes don't count.");
        }

        var limit = RelocationMath.StoreroomLimit(plan.TargetSize);
        if (plan.TargetSize < plan.FromSize && (plan.IndoorItems > limit.Indoor || plan.OutdoorItems > limit.Outdoor))
        {
            warnings.Add($"A {plan.TargetSize} house's storeroom normally holds {limit.Indoor} indoor and {limit.Outdoor} outdoor items. Everything moves, but you can't store more until you're back under that.");
        }

        if (cost.SizeChanges)
        {
            warnings.Add($"The house changes size ({plan.FromSize} to {plan.TargetSize}): standard exterior fixtures change to suit the new plot, unique ones carry over, and interior fixtures on floors the new house doesn't have are removed.");
        }

        if (estate?.Kind == EstateKind.FreeCompanyHouse)
        {
            warnings.Add("A Free Company house can only move to a plot open to Free Companies, by a member with permission to buy and relinquish land.");
        }

        return warnings;
    }

    private void DrawRelocationEditor(RelocationPlan plan)
    {
        ImGuiHelpers.ScaledDummy(4f);
        var changed = false;
        var labelWidth = 120 * ImGuiHelpers.GlobalScale;

        FormLabel("Current plot", labelWidth);
        changed |= SizeAndPrice($"from-{plan.Id}", plan.FromSize, plan.FromPrice, (size, price) => { plan.FromSize = size; plan.FromPrice = price; });

        FormLabel("Move to", labelWidth);
        ImGui.SetNextItemWidth(-1);
        using (var combo = ImRaii.Combo($"##target-{plan.Id}", plan.TargetLabel.Length > 0 ? plan.TargetLabel : "Pick a watched or open plot, or set size and price below"))
        {
            if (combo)
            {
                foreach (var watched in plugin.Store.Watchlist.All)
                {
                    if (ImGui.Selectable($"{watched.Label} ({watched.World}, watched)##t-{watched.Id}"))
                    {
                        plan.TargetLabel = $"{watched.Label} ({watched.World})";
                        plan.TargetSize = watched.Size;
                        plan.TargetPrice = watched.LastPrice > 0 ? watched.LastPrice : RelocationMath.DefaultPrice(watched.Size);
                        changed = true;
                    }
                }

                foreach (var open in plugin.Store.Data.LiveWorlds.SelectMany(w => w.Plots).OrderBy(p => p.Price).Take(60))
                {
                    if (ImGui.Selectable($"{open.Label} ({open.World}, open) · {open.Size} · {Gil.Full(open.Price)}##o-{open.World}-{open.Label}"))
                    {
                        plan.TargetLabel = $"{open.Label} ({open.World})";
                        plan.TargetSize = open.Size;
                        plan.TargetPrice = open.Price;
                        changed = true;
                    }
                }
            }
        }

        FormLabel("New plot", labelWidth);
        changed |= SizeAndPrice($"to-{plan.Id}", plan.TargetSize, plan.TargetPrice, (size, price) => { plan.TargetSize = size; plan.TargetPrice = price; });

        FormLabel("Furnishings", labelWidth);
        var inputX = ImGui.GetCursorPosX();
        var inputWidth = 80 * ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(inputWidth);
        var indoor = plan.IndoorItems;
        if (ImGui.InputInt($"indoor##in-{plan.Id}", ref indoor, 0))
        {
            plan.IndoorItems = Math.Clamp(indoor, 0, 10_000);
            changed = true;
        }

        // Under the indoor count when there's no room beside it for the box and its label.
        if (Widgets.FreeAfterLastItem() >= inputWidth + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("outdoor").X)
        {
            ImGui.SameLine();
        }
        else
        {
            ImGui.SetCursorPosX(inputX);
        }

        ImGui.SetNextItemWidth(inputWidth);
        var outdoor = plan.OutdoorItems;
        if (ImGui.InputInt($"outdoor##out-{plan.Id}", ref outdoor, 0))
        {
            plan.OutdoorItems = Math.Clamp(outdoor, 0, 1_000);
            changed = true;
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }

    /// <summary>Draws a size dropdown and a price dropdown with that size's five prices. Returns true on a change.</summary>
    private static bool SizeAndPrice(string id, PlotSize size, long price, Action<PlotSize, long> set)
    {
        var changed = false;
        ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo($"##size-{id}", size.ToString()))
        {
            if (combo)
            {
                foreach (var option in Enum.GetValues<PlotSize>())
                {
                    if (ImGui.Selectable(option.ToString(), option == size))
                    {
                        set(option, RelocationMath.DefaultPrice(option));
                        changed = true;
                    }
                }
            }
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo($"##price-{id}", Gil.Full(price)))
        {
            if (combo)
            {
                foreach (var tier in HousingCosts.PlotTiers(size))
                {
                    if (ImGui.Selectable($"{Gil.Full(tier)}##{id}-{tier}", tier == price))
                    {
                        set(size, tier);
                        changed = true;
                    }
                }
            }
        }

        return changed;
    }
}
