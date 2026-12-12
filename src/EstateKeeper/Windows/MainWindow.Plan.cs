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

/// <summary>Planner goal sections: which characters should enter which plots (Strategy), and what a move would cost (Relocation).</summary>
internal sealed partial class MainWindow
{
    private readonly Dictionary<ulong, bool> planIncluded = [];
    private long planLimit;
    private Guid? editingRelocation;

    private void DrawEntryPlanner(DateTimeOffset now, LotteryState state, Budget goal)
    {
        if (!goal.IsHouse)
        {
            Widgets.Hint("Apartments aren't sold by lottery: buy one from any apartment building's entrance.");
            return;
        }

        Widgets.Eyebrow("Recommended entries");
        Widgets.Hint("Which plot each character should enter so that winning at least one is as likely as possible. Plots come from this goal: change size, districts, buyers or world with the pencil above.");

        if (state.Phase != LotteryPhase.Entry)
        {
            ImGui.TextColored(Theme.Muted, $"The planner works during entry periods. The next one opens {Theme.LocalDate(state.PhaseEndsAt)}.");
            return;
        }

        if (plugin.Store.Projection(now) is not { } projection)
        {
            Widgets.Hint(PredictionsLoadingText);
            return;
        }

        ImGui.TextColored(Theme.Faint, $"Looking for: {goal.Size} · {HousingGoals.Describe(goal)} · up to {Gil.Short(goal.GoalGil)}");

        // Characters.
        var entered = plugin.Store.Entries.InCycle(now).Select(e => e.CharacterId).ToHashSet();
        var ownedKind = goal.Buyer == BuyerType.FreeCompany ? EstateKind.FreeCompanyHouse : EstateKind.PersonalHouse;
        var owners = plugin.Store.Estates.All.Where(e => e.Kind == ownedKind && e.Id != goal.ReplacesEstateId).Select(e => e.OwnerCharacterId).ToHashSet();
        var available = new List<TrackedCharacter>();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Eligible characters");
        foreach (var character in BudgetMath.CharactersIn(goal, plugin.Store.Characters.All))
        {
            ImGui.SameLine();
            if (entered.Contains(character.ContentId))
            {
                ImGui.TextColored(Theme.Faint, $"{character.Name} (entered)");
                continue;
            }

            // Characters who already own a house start unticked: entering would mean relocating.
            var include = planIncluded.TryGetValue(character.ContentId, out var chosen) ? chosen : !owners.Contains(character.ContentId);
            if (ImGui.Checkbox($"{character.Name}##plan-{character.ContentId}", ref include))
            {
                planIncluded[character.ContentId] = include;
            }

            if (owners.Contains(character.ContentId) && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(goal.Buyer == BuyerType.FreeCompany
                    ? "Their Free Company already owns a house, so winning would mean relocating it."
                    : "Already owns a personal house, so winning would mean relocating it.");
            }

            if (include)
            {
                available.Add(character);
            }
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Most to deposit");
        ImGui.SameLine();
        Widgets.GilInput("gil##plan-limit", ref planLimit, 150 * ImGuiHelpers.GlobalScale);
        ImGui.SameLine();
        var onHand = BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, [], []).OnHand;
        if (onHand > 0 && ImGui.SmallButton("Gil on hand"))
        {
            planLimit = onHand;
        }

        if (planLimit == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "(0 = no limit)");
        }

        // Candidates: lottery plots in their entry phase with a known count.
        // Plots the player checked and crossed on a must-have are left out (and listed below the plan), unless rated
        // Favourite: the rating always wins. Must-haves not checked yet change nothing, and ticks never change weights.
        var eligible = plugin.Store.Data.LiveWorlds
            .SelectMany(w => w.Plots)
            .Where(p => p.IsLottery && p.Phase is LottoPhase.Entry or LottoPhase.Unknown && p.Entries is not null && HousingGoals.Wants(goal, p))
            .Where(p => ObservationCheck.CountIsCurrent(p, plugin.Store.Clock, now))
            .ToList();
        var skipped = eligible
            .Select(p => (Plot: p, Must: MustHavesOf(p.World, p.District, p.Ward, p.Plot)))
            .Where(x => RuledOut(x.Plot.World, x.Plot.District, x.Plot.Ward, x.Plot.Plot))
            .ToList();
        var candidates = eligible
            .Where(p => !skipped.Any(x => ReferenceEquals(x.Plot, p)))
            .Select(p => new PlanCandidate(
                p,
                projection.ProjectLive(p, p.Entries!.Value, state.Cycle, now)?.Likely ?? Math.Max(1, p.Entries!.Value),
                Core.Watchlist.WatchedPlot.WeightOf(plugin.Store.Watchlist.Find(p.World, ToPlacard(p))?.Want ?? Core.Watchlist.PlotWant.Normal)))
            .ToList();

        ImGuiHelpers.ScaledDummy(4f);
        if (available.Count == 0)
        {
            Widgets.Hint("Tick at least one character.");
            return;
        }

        if (candidates.Count == 0)
        {
            Widgets.Hint(skipped.Count > 0
                ? "Every plot that matches this goal is missing one of your must-haves."
                : "No lottery plots on your characters' worlds match this goal right now.");
            return;
        }

        var plan = EntryPlanner.Plan(available, candidates, planLimit > 0 ? planLimit : null, plugin.Store.Data.Estates, plugin.Store.Characters.All);
        if (plan.Entries.Count == 0)
        {
            Widgets.Hint("Nothing fits: try a higher deposit limit, or widen the goal's districts or price. Characters can only enter on their home world.");
            return;
        }

        foreach (var entry in plan.Entries)
        {
            Widgets.Avatar(entry.Character.Name, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            var want = plugin.Store.Watchlist.Find(entry.Plot.World, ToPlacard(entry.Plot))?.Want ?? Core.Watchlist.PlotWant.Normal;
            ImGui.TextColored(Theme.Text, $"{entry.Character.Name} → {entry.Plot.Label}{(want == Core.Watchlist.PlotWant.Normal ? string.Empty : $" ({Core.Watchlist.WatchedPlot.NameOf(want).ToLowerInvariant()})")}");
            var count = entry.Plot.Entries ?? 0;
            var projected = projection.ProjectLive(entry.Plot, count, state.Cycle, now);
            var projectedText = projected is null ? string.Empty : $" · {OddsFormat.CountRange(Math.Max(projected.Low, count), Math.Max(projected.High, count))} expected";
            ImGui.TextColored(Theme.Faint, $"{entry.Plot.World} · {entry.Plot.Size} · {Gil.Full(entry.Plot.Price)} · {count} {(count == 1 ? "entry" : "entries")}{CountAge(entry.Plot)}{projectedText}");
            ImGui.EndGroup();
            var odds = OddsFormat.Percent(entry.Odds);
            Widgets.SameLineRight(Widgets.PillWidth(odds));
            Widgets.Pill(odds, Theme.Entry);
            ImGuiHelpers.ScaledDummy(2f);
        }

        ImGui.TextColored(Theme.Entry, $"Chance at least one wins: {OddsFormat.Percent(plan.AtLeastOne)}");
        ImGui.TextColored(Theme.Muted, $"Deposits: {Gil.Full(plan.TotalDeposit)}, refunded in full for entries that lose.");
        ImGui.TextColored(Theme.Faint, "Favourite watched plots count double and backups half, so a house you really want can beat a slightly better chance.");
        ImGui.TextColored(Theme.Faint, projection.HasLearned
            ? "Projections use how counts grew in earlier entry periods EstateKeeper has seen."
            : "Projections use a built-in guess until EstateKeeper has seen a few entry periods.");
        foreach (var warning in plan.Warnings)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Results, warning);
            ImGui.PopTextWrapPos();
        }

        foreach (var kept in eligible.Where(p => !skipped.Any(x => ReferenceEquals(x.Plot, p))))
        {
            var keptMust = MustHavesOf(kept.World, kept.District, kept.Ward, kept.Plot);
            if (keptMust.IsMissing && plan.Entries.Any(e => ReferenceEquals(e.Plot, kept)))
            {
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Theme.Faint, $"Ward {kept.Ward} · Plot {kept.Plot} has no {string.Join(", ", keptMust.Missing.Select(c => c.Name.ToLowerInvariant()))}, but it's your favourite, so it stays in.");
                ImGui.PopTextWrapPos();
            }
        }

        foreach (var (plot, must) in skipped)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Faint, $"Skipped Ward {plot.Ward} · Plot {plot.Plot}: no {string.Join(", ", must.Missing.Select(c => c.Name.ToLowerInvariant()))}");
            ImGui.PopTextWrapPos();
        }
    }

    private void DrawRelocations(Budget goal)
    {
        Widgets.Eyebrow("Relocation");
        Widgets.Hint("If this goal replaces a house you own (a move or an upgrade): what it costs after the refund, and which furnishings wouldn't come along. The refund share and item limits are from the housing guide; check them in game before you move.");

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
            Widgets.Hint("Houses you own show up here once EstateKeeper has seen them. Visit your house once with the plugin running.");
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

        Widgets.Card($"##reloc-{plan.Id}", Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * rows), () =>
        {
            Widgets.IconTile(FontAwesomeIcon.TruckMoving, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, $"{estate?.Label ?? "A house you no longer own"} → {(plan.TargetLabel.Length > 0 ? plan.TargetLabel : $"a {plan.TargetSize.ToString().ToLowerInvariant()} plot")}");
            ImGui.TextColored(Theme.Muted, $"{plan.FromSize} to {plan.TargetSize} · costs {Gil.Full(Math.Max(0, cost.NetCost))} after a {Gil.Full(cost.Refund)} refund");
            ImGui.EndGroup();

            Widgets.SameLineRight((ImGui.GetFrameHeight() * 2) + ImGui.GetStyle().ItemSpacing.X);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##edit-reloc-{plan.Id}", editing ? FontAwesomeIcon.Check : FontAwesomeIcon.Pen))
            {
                editingRelocation = editing ? null : plan.Id;
                plugin.Store.Save();
            }

            ImGui.SameLine();
            removed = Widgets.IconButton($"##rm-reloc-{plan.Id}", FontAwesomeIcon.TrashAlt);
            ImGui.PopStyleColor();

            ImGui.TextColored(Theme.Faint, $"New plot {Gil.Full(plan.TargetPrice)} − refund {Gil.Full(cost.Refund)} ({RelocationMath.RefundShare:P0} of {Gil.Full(plan.FromPrice)})");
            foreach (var warning in warnings)
            {
                ImGui.TextColored(Theme.Results, warning);
            }

            if (editing)
            {
                DrawRelocationEditor(plan);
            }
        });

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
        ImGui.SetNextItemWidth(80 * ImGuiHelpers.GlobalScale);
        var indoor = plan.IndoorItems;
        if (ImGui.InputInt($"indoor##in-{plan.Id}", ref indoor, 0))
        {
            plan.IndoorItems = Math.Clamp(indoor, 0, 10_000);
            changed = true;
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(80 * ImGuiHelpers.GlobalScale);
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
