using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>Planner goal sections: gil on hand, the goal editor and the furnishing wishlist.</summary>
internal sealed partial class MainWindow
{
    private Guid? editingBudget;
    private string lineTitle = string.Empty;
    private long lineAmount;
    private void DrawGil(DateTimeOffset now)
    {
        var characters = plugin.Store.Characters.All;
        var gil = plugin.Store.Data.Gil;
        foreach (var character in characters)
        {
            var snapshot = gil.FirstOrDefault(g => g.CharacterId == character.ContentId);
            Widgets.Avatar(character.Name, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            Widgets.Name(character.Name);
            ImGui.TextColored(Theme.Faint, snapshot is null
                ? "Log in on this character to read its gil"
                : snapshot.RetainerGil is null
                    ? $"Seen {AlertMessages.Ago(now - snapshot.GilAt)}. Open a summoning bell to read its retainers."
                    : $"{Gil.Short(snapshot.Gil)} carried, {Gil.Short(snapshot.RetainerGil.Value)} on retainers, seen {AlertMessages.Ago(now - snapshot.GilAt)}");
            ImGui.EndGroup();
            var amount = snapshot is null ? "—" : Gil.Full(snapshot.Total);
            Widgets.SameLineRight(ImGui.CalcTextSize(amount).X);
            ImGui.TextColored(Theme.Text, amount);
            ImGuiHelpers.ScaledDummy(2f);
        }
    }

    private static bool IsPermit(BudgetLine line) => GoalPathMath.IsPermit(line);

    /// <summary>Replaces the budget's construction permit line with the one for <paramref name="size"/>.</summary>
    private static void SetPermit(Budget budget, PlotSize size)
    {
        var index = budget.Lines.FindIndex(IsPermit);
        var permit = new BudgetLine { Title = $"{size} construction permit", Amount = HousingCosts.Permit(size) };
        if (index >= 0)
        {
            budget.Lines[index] = permit;
        }
        else
        {
            budget.Lines.Insert(0, permit);
        }
    }

    private string ScopeLabel(Budget budget) => budget.Scope switch
    {
        BudgetScope.Account => $"Account \"{budget.AccountTag}\"",
        BudgetScope.Character => plugin.Store.Characters.Find(budget.CharacterId)?.Name ?? "One character",
        _ => "All characters",
    };

    private void DrawBudgetEditor(Budget budget)
    {
        ImGuiHelpers.ScaledDummy(4f);
        var changed = false;
        var labelWidth = 110 * ImGuiHelpers.GlobalScale;

        FormLabel("Name", labelWidth);
        ImGui.SetNextItemWidth(-1);
        var name = budget.Name;
        if (ImGui.InputText($"##bname-{budget.Id}", ref name, 40))
        {
            budget.Name = name;
            changed = true;
        }

        // Budgets made before sizes were stored get one from their goal.
        budget.Size ??= budget.GoalGil == HousingCosts.Apartment ? null : HousingCosts.SizeForPrice(budget.GoalGil);

        FormLabel("Buying", labelWidth);
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        var kindLabel = budget.Size is { } currentSize ? $"{currentSize} plot" : budget.GoalGil == HousingCosts.Apartment ? "Apartment" : "Something else";
        if (Widgets.BeginCombo($"##bsize-{budget.Id}", kindLabel))
        {
            foreach (var size in Enum.GetValues<PlotSize>())
            {
                if (ImGui.Selectable($"{size} plot", budget.Size == size))
                {
                    budget.Size = size;
                    budget.GoalGil = HousingCosts.PlotTiers(size)[0];
                    SetPermit(budget, size);
                    changed = true;
                }
            }

            if (ImGui.Selectable("Apartment", budget.Size is null && budget.GoalGil == HousingCosts.Apartment))
            {
                budget.Size = null;
                budget.GoalGil = HousingCosts.Apartment;
                budget.Lines.RemoveAll(IsPermit);
                changed = true;
            }

            ImGui.EndCombo();
        }

        FormLabel(budget.Size is null ? "Price" : "Plot price", labelWidth);
        if (budget.Size is { } plotSize)
        {
            // Plots are only ever listed at one of five prices, so pick one rather than type it.
            ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
            if (Widgets.BeginCombo($"##bgoal-{budget.Id}", Gil.Full(budget.GoalGil)))
            {
                foreach (var tier in HousingCosts.PlotTiers(plotSize))
                {
                    if (ImGui.Selectable(Gil.Full(tier), budget.GoalGil == tier))
                    {
                        budget.GoalGil = tier;
                        changed = true;
                    }
                }

                ImGui.EndCombo();
            }

            // Under the price in a small window, in line with it.
            const string Tiers = "plots drop 5% at a time from the top price";
            var left = ImGui.GetItemRectMin().X - ImGui.GetWindowPos().X;
            var above = ImGui.GetCursorPosY();
            Widgets.Beside(ImGui.CalcTextSize(Tiers).X);
            if (ImGui.GetCursorPosY() >= above)
            {
                ImGui.SetCursorPosX(left);
            }

            Widgets.WrappedText(Theme.Faint, Tiers);
        }
        else
        {
            var goal = budget.GoalGil;
            if (Widgets.GilInput($"gil##bgoal-{budget.Id}", ref goal, 160 * ImGuiHelpers.GlobalScale))
            {
                budget.GoalGil = goal;
                changed = true;
            }
        }

        if (budget.IsHouse)
        {
            FormLabel("Ownership", labelWidth);
            var buyers = new[] { "Personal", "Free Company" };
            var buyer = (int)budget.Buyer;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (Widgets.Segmented($"bbuyer-{budget.Id}", buyers, ref buyer))
            {
                budget.Buyer = (BuyerType)buyer;
                changed = true;
            }

            FormLabel("Districts", labelWidth);
            var column = ImGui.GetCursorPosX();
            foreach (var district in Enum.GetValues<ResidentialDistrict>())
            {
                var chip = $"{HousingInfo.ShortName(district)}##gd{district}-{budget.Id}";
                if (district != default)
                {
                    ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
                    if (ImGui.GetContentRegionAvail().X < Widgets.ChipWidth(chip))
                    {
                        ImGui.NewLine();
                        ImGui.SetCursorPosX(column);
                    }
                }

                changed |= ToggleChip(chip, budget.Districts, district);
            }

            if (budget.Districts.Count == 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, "Any");
            }

            FormLabel("World", labelWidth);
            ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
            var worlds = plugin.Store.Characters.All.Select(c => c.HomeWorldName).Concat(plugin.Configuration.WatchedWorlds)
                .Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
            if (Widgets.BeginCombo($"##bworld-{budget.Id}", budget.World.Length == 0 ? "Characters' home worlds" : budget.World))
            {
                if (ImGui.Selectable("Characters' home worlds", budget.World.Length == 0))
                {
                    budget.World = string.Empty;
                    changed = true;
                }

                foreach (var world in worlds)
                {
                    if (ImGui.Selectable(world, string.Equals(budget.World, world, StringComparison.OrdinalIgnoreCase)))
                    {
                        budget.World = world;
                        changed = true;
                    }
                }

                ImGui.EndCombo();
            }
        }

        FormLabel("Whose gil", labelWidth);
        ImGui.SetNextItemWidth(-1);
        if (Widgets.BeginCombo($"##bscope-{budget.Id}", ScopeLabel(budget)))
        {
            if (ImGui.Selectable("All characters", budget.Scope == BudgetScope.Everyone))
            {
                budget.Scope = BudgetScope.Everyone;
                changed = true;
            }

            foreach (var tag in plugin.Store.Characters.All.Select(c => c.AccountTag).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (ImGui.Selectable($"Account \"{tag}\"", budget.Scope == BudgetScope.Account && budget.AccountTag == tag))
                {
                    budget.Scope = BudgetScope.Account;
                    budget.AccountTag = tag;
                    changed = true;
                }
            }

            foreach (var c in plugin.Store.Characters.All)
            {
                if (ImGui.Selectable($"{c.Name}##bc-{c.ContentId}", budget.Scope == BudgetScope.Character && budget.CharacterId == c.ContentId))
                {
                    budget.Scope = BudgetScope.Character;
                    budget.CharacterId = c.ContentId;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        var retainers = budget.IncludeRetainers;
        if (Widgets.Checkbox($"Count retainer gil##br-{budget.Id}", ref retainers))
        {
            budget.IncludeRetainers = retainers;
            changed = true;
        }

        ImGui.SameLine();
        var wishlist = budget.IncludeWishlist;
        if (Widgets.Checkbox($"Include the furnishing wishlist##bw-{budget.Id}", ref wishlist))
        {
            budget.IncludeWishlist = wishlist;
            changed = true;
        }

        BudgetLine? removeLine = null;
        foreach (var line in budget.Lines)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, line.Title);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, Gil.Full(line.Amount));
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##rmline-{line.Id}", FontAwesomeIcon.Times))
            {
                removeLine = line;
            }

            ImGui.PopStyleColor();
        }

        if (removeLine is not null)
        {
            budget.Lines.Remove(removeLine);
            changed = true;
        }

        // In a small window the words get a line of their own.
        var free = ImGui.GetContentRegionAvail().X;
        var rest = (120 * ImGuiHelpers.GlobalScale) + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("gil").X + Widgets.SmallButtonWidth("Add cost") + (2 * ImGui.GetStyle().ItemSpacing.X);
        var beside = free - rest >= 220 * ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(beside ? Math.Min(free * 0.45f, free - rest) : -1);
        ImGui.InputTextWithHint($"##lt-{budget.Id}", "Other cost, e.g. exterior walls", ref lineTitle, 50);
        if (beside)
        {
            ImGui.SameLine();
        }

        Widgets.GilInput($"gil##la-{budget.Id}", ref lineAmount, 120 * ImGuiHelpers.GlobalScale);
        ImGui.SameLine();
        if (Widgets.SmallButton($"Add cost##ladd-{budget.Id}") && lineTitle.Trim().Length > 0 && lineAmount > 0)
        {
            budget.Lines.Add(new BudgetLine { Title = lineTitle.Trim(), Amount = lineAmount });
            lineTitle = string.Empty;
            lineAmount = 0;
            changed = true;
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }

    /// <summary>The chosen price world, or the logged-in character's home world, or the first watched world.</summary>
    private string PriceWorld()
    {
        if (plugin.Configuration.PriceWorld is { Length: > 0 } chosen)
        {
            return chosen;
        }

        var current = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId) : null;
        return current?.HomeWorldName is { Length: > 0 } home ? home : plugin.Configuration.WatchedWorlds.FirstOrDefault() ?? string.Empty;
    }

    private static void DrawItemIcon(uint icon)
    {
        var side = ImGui.GetFrameHeight();
        Widgets.PiecePicture(icon, ImGui.GetCursorScreenPos(), side);
        ImGui.Dummy(new Vector2(side));
    }
}
