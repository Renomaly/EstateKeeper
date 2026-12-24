using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// An opened goal on House Hunt's Plan, under its row: what to do next for it, what it costs part by part, and what it's for.
/// All of it is changed right there.
/// </summary>
internal sealed partial class MainWindow
{
    // The goal that is getting another cost, with the cost's name and amount so far.
    private Guid? addingCostTo;
    private string costTitle = string.Empty;
    private long costAmount;

    /// <summary>The panel of an opened goal. Returns where the page goes on.</summary>
    private float DrawGoalForm(Lettering pen, GoalStand stand, float x, float y, float width, DateTimeOffset now, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var id = $"goal-{stand.Goal.Id}";
        ImGui.GetWindowDrawList().AddRectFilled(pen.At(x, y), pen.At(x + width, y) + new Vector2(0, MeasuredHeight(id, 440 * scale)), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        using var panel = Theme.OnPanel();
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Theme.Spacing * scale);
        using var scope = ImRaii.PushId(id);
        var form = new FormRows(pen, "plan.form", x + 16, y + 12, width - 32);
        DrawGoalAdvice(form, stand, now, state);
        DrawGoalCosts(form, stand);
        DrawGoalDetails(form, stand.Goal);
        form.Y += 12;
        cardHeights[id] = MathF.Ceiling((form.Y - y) * scale);
        return form.Y + 14;
    }

    /// <summary>What there is to do next for a goal, how many plots there are for it, and whose gil isn't known.</summary>
    private void DrawGoalAdvice(FormRows form, GoalStand stand, DateTimeOffset now, LotteryState state)
    {
        var goal = stand.Goal;
        var from = form.Y;
        if (GoalWords.Advice(stand, state, TimeZoneInfo.Local) is { Length: > 0 } advice)
        {
            var next = GoalNextStep.For(stand, state.Phase);
            var link = next switch
            {
                NextStepKind.FinishEarlierStep => "Open it",
                NextStepKind.FinishGoal or NextStepKind.BuyApartment => "Mark as done",
                NextStepKind.CollectRefunds => "Show where",
                _ => null,
            };
            if (form.Text(advice, link))
            {
                switch (next)
                {
                    case NextStepKind.FinishEarlierStep:
                        Navigate(NavTarget.Goal(stand.Earlier!.Id));
                        break;
                    case NextStepKind.CollectRefunds:
                        Navigate(NavTarget.Open(MainTab.Overview));
                        break;
                    default:
                        SetGoalStatus(goal, GoalStatus.Completed, now);
                        break;
                }
            }
        }

        if (goal is { IsHouse: true, IsActive: true } && stand.Win is null && OpenPlotsFor(goal, now) is var (open, expected)
            && form.Text(GoalWords.Plots(open, expected, state.Phase), open + expected > 0 ? "See them" : null, Theme.Muted))
        {
            FindPlotsFor(goal);
        }

        if (goal.IsActive && GoalWords.Unread(stand) is { Length: > 0 } unread)
        {
            form.Text(unread, null, Theme.Muted);
        }

        form.Y += form.Y > from ? 10 : 0;
    }

    /// <summary>What a goal costs, part by part, and how much of that is there.</summary>
    private void DrawGoalCosts(FormRows form, GoalStand stand)
    {
        var goal = stand.Goal;

        // Goals from before sizes were stored get theirs from the price.
        goal.Size ??= goal.GoalGil == HousingCosts.Apartment ? null : HousingCosts.SizeForPrice(goal.GoalGil);
        form.Group("What it costs");
        DrawGoalPurchase(form, stand);
        if (goal.IsHouse)
        {
            DrawGoalMove(form, stand);
            DrawGoalPermit(form, stand);
        }

        DrawGoalProjects(form, stand);
        DrawOtherCosts(form, goal);

        form.Y += 5;
        form.Rule();
        form.Y += 5;
        form.Sum("Needs", stand.Cost.Total, plugin.Fonts.Strong, Theme.Text);
        if (goal.IsActive && stand.Cost.Total > 0)
        {
            var body = plugin.Fonts.Body;
            form.Sum("There now", stand.Have, body, Theme.Text);
            if (stand.InDraw > 0)
            {
                form.Sum("In the lottery", stand.InDraw, body, Theme.Text);
            }

            if (stand.ToCollect > 0)
            {
                form.Sum("To collect", stand.ToCollect, body, Theme.Text);
            }

            if (stand.ToGo > 0)
            {
                form.Sum("To go", stand.ToGo, plugin.Fonts.Strong, HuntInk(HuntTone.Ask));
            }
        }

        form.Y += 12;
    }

    /// <summary>What the player buys, and at which of its prices.</summary>
    private void DrawGoalPurchase(FormRows form, GoalStand stand)
    {
        var goal = stand.Goal;
        form.Name("Buying");
        using (var list = form.List("buying", goal.Size is { } now ? $"{now} plot" : goal.GoalGil == HousingCosts.Apartment ? "Apartment" : "Something else"))
        {
            if (list)
            {
                foreach (var size in Enum.GetValues<PlotSize>())
                {
                    if (ImGui.Selectable($"{size} plot", goal.Size == size) && goal.Size != size)
                    {
                        HousingGoals.Change(goal, size, goal.Buyer);
                        GoalsChanged();
                    }
                }

                if (ImGui.Selectable("Apartment", goal.Size is null && goal.GoalGil == HousingCosts.Apartment))
                {
                    HousingGoals.Change(goal, null, BuyerType.Personal);
                    goal.GoalGil = HousingCosts.Apartment;
                    GoalsChanged();
                }
            }
        }

        if (stand.Win is not null)
        {
            form.Amount("Paid", Theme.Good);
        }
        else if (goal.Size is { } size)
        {
            // Plots are only ever listed at one of five prices, so the player picks one instead of typing it.
            ChoosePrice(form, "price", size, goal.GoalGil, atEnd: true, "A plot starts at its top price and drops 5% at a time.", price => goal.GoalGil = price);
        }
        else
        {
            var price = goal.GoalGil;
            if (form.GilBox("price", ref price))
            {
                goal.GoalGil = price;
                GoalsChanged();
            }
        }

        form.Next();
    }

    /// <summary>One of the five prices a plot of a size can have, at the end of the row or where the row is.</summary>
    private void ChoosePrice(FormRows form, string id, PlotSize size, long price, bool atEnd, string tip, Action<long> set)
    {
        var words = Figure(price) + Lettering.Coin;
        using var list = atEnd ? form.EndList(id, words) : form.List(id, words);
        if (!list)
        {
            Widgets.HoverTip(tip);
            return;
        }

        foreach (var tier in HousingCosts.PlotTiers(size))
        {
            if (ImGui.Selectable(Gil.Full(tier), tier == price))
            {
                set(tier);
                GoalsChanged();
            }
        }
    }

    /// <summary>The house that moves to the new plot, what comes back for its old one, and what to see to before it can move.</summary>
    private void DrawGoalMove(FormRows form, GoalStand stand)
    {
        var data = plugin.Store.Data;
        var goal = stand.Goal;
        var houses = plugin.Store.Estates.All.Where(e => e.Kind is EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse).ToList();
        var old = houses.FirstOrDefault(h => h.Id == goal.ReplacesEstateId);
        var before = stand.Moves && goal.ReplacesEstateId is null ? HousingGoals.LeadingTo(data.Budgets, goal) : null;
        var words = goal.ReplacesEstateId is not null ? old is null ? "One you no longer own" : HomeText.Name(old, brief: false) : before is not null ? $"The one from {before.Name}" : "None";
        var back = stand.Cost.Back > 0 ? $"-{Figure(stand.Cost.Back)}{Lettering.Coin}" : string.Empty;
        form.Name("Old house");
        using (var list = form.List("old-house", form.Fit(words, back)))
        {
            if (list)
            {
                if (ImGui.Selectable(before is null ? "None" : words, goal.ReplacesEstateId is null) && goal.ReplacesEstateId is not null)
                {
                    goal.ReplacesEstateId = null;
                    GoalsChanged();
                }

                foreach (var house in houses)
                {
                    if (ImGui.Selectable($"{HomeText.Name(house, brief: false)}##{house.Id}", house.Id == goal.ReplacesEstateId))
                    {
                        goal.ReplacesEstateId = house.Id;
                        MoveOf(data.Relocations, house.Id, goal);
                        GoalsChanged();
                    }
                }

                if (houses.Count == 0)
                {
                    Widgets.Hint("A house you own shows here once you've been there with EstateKeeper on.");
                }
            }
            else
            {
                Widgets.HoverTip("The house you give up for this one. It moves to the new plot, with everything in it.");
            }
        }

        form.Amount(back, Theme.Text);
        form.Next();
        if (goal.ReplacesEstateId is not { } moving)
        {
            return;
        }

        // What its plot cost, because a share of that comes off the new one.
        var move = MoveOf(data.Relocations, moving, goal);
        form.Name("Its plot");
        using (var list = form.List("old-size", move.FromSize.ToString()))
        {
            if (list)
            {
                foreach (var size in Enum.GetValues<PlotSize>())
                {
                    if (ImGui.Selectable(size.ToString(), size == move.FromSize) && size != move.FromSize)
                    {
                        (move.FromSize, move.FromPrice) = (size, RelocationMath.DefaultPrice(size));
                        GoalsChanged();
                    }
                }
            }
        }

        form.Words("for", Theme.Muted);
        ChoosePrice(form, "old-price", move.FromSize, move.FromPrice, atEnd: false, $"What you paid for it. {RelocationMath.RefundShare * 100:0}% of that comes off the new plot.", price => move.FromPrice = price);
        form.Next(3);

        form.Name("Pieces in it");
        var (inside, outside) = (move.IndoorItems, move.OutdoorItems);
        var counted = form.NumberBox("inside", ref inside, 10_000);
        form.Words("inside", Theme.Muted);
        counted |= form.NumberBox("outside", ref outside, 1_000);
        form.Words("outside", Theme.Muted);
        if (counted)
        {
            (move.IndoorItems, move.OutdoorItems) = (inside, outside);
            GoalsChanged();
        }

        form.Next(3);
        foreach (var (about, tone) in MoveWords.Before(move, goal.Size ?? move.TargetSize, goal.Buyer == BuyerType.FreeCompany))
        {
            form.Note(about, tone == HuntTone.Plain ? Theme.Muted : HuntInk(tone));
        }

        form.Y += 3;
    }

    // What the player said about a house that moves; it starts as a small one at the top price.
    private static RelocationPlan MoveOf(List<RelocationPlan> moves, Guid house, Budget goal)
    {
        if (moves.FirstOrDefault(m => m.EstateId == house) is not { } move)
        {
            move = new RelocationPlan { EstateId = house, FromSize = PlotSize.Small, FromPrice = RelocationMath.DefaultPrice(PlotSize.Small) };
            moves.Add(move);
        }

        // Release 16 and older read the new plot from here.
        (move.TargetSize, move.TargetPrice) = (goal.Size ?? move.TargetSize, goal.GoalGil);
        return move;
    }

    /// <summary>The construction permit, which a house that moves brings along.</summary>
    private void DrawGoalPermit(FormRows form, GoalStand stand)
    {
        var goal = stand.Goal;
        form.Name("Permit");
        if (stand.Moves)
        {
            form.Words("Not needed, the house brings its own", Theme.Muted);
        }
        else if (goal.Lines.FirstOrDefault(GoalPathMath.IsPermit) is { } permit)
        {
            form.Amount(Figure(permit.Amount) + Lettering.Coin, Theme.Text);
            if (form.Cross("permit", "Leave it out"))
            {
                HousingGoals.CountPermit(goal, false);
                GoalsChanged();
            }
        }
        else
        {
            form.Words("Not counted", Theme.Muted);
            if (form.Link("count-permit", "Count it"))
            {
                HousingGoals.CountPermit(goal, true);
                GoalsChanged();
            }
        }

        form.Next();
    }

    /// <summary>The goal's projects, with what they still cost.</summary>
    private void DrawGoalProjects(FormRows form, GoalStand stand)
    {
        const string Menu = "##goal-projects";
        var data = plugin.Store.Data;
        var goal = stand.Goal;
        var projects = data.DecorProjects.Where(p => p.GoalId == goal.Id).ToList();
        var loose = DecorProjects.ItemsOf(data.Wishlist, null, data.DecorProjects).Any(w => w.GoalId == goal.Id);
        var words = (projects.Count + (loose ? 1 : 0)) switch
        {
            0 => "No project yet",
            1 => loose ? "Unsorted wishlist" : projects[0].Name,
            var many => $"{Figure(many)} projects",
        };
        var amount = goal.IncludeWishlist ? Figure(stand.Cost.Furnishing) + Lettering.Coin : "Not counted";
        form.Name("Furnishings");
        if (form.Menu("projects", form.Fit(words, amount), ImGui.IsPopupOpen(Menu)))
        {
            ImGui.OpenPopup(Menu);
        }

        form.Amount(amount, goal.IncludeWishlist ? Theme.Text : Theme.Muted);
        form.Next();
        ImGui.SetNextWindowSizeConstraints(new Vector2(380, 0) * ImGuiHelpers.GlobalScale, new Vector2(380, 520) * ImGuiHelpers.GlobalScale);
        using var popup = Widgets.Popup(Menu);
        if (popup)
        {
            DrawGoalFurnishings(goal);
        }
    }

    /// <summary>The costs the player added, and a place for another.</summary>
    private void DrawOtherCosts(FormRows form, Budget goal)
    {
        BudgetLine? removed = null;
        foreach (var line in goal.Lines.Where(l => !GoalPathMath.IsPermit(l)))
        {
            var amount = Figure(line.Amount) + Lettering.Coin;
            form.Title(line.Title, amount);
            form.Amount(amount, Theme.Text);
            if (form.Cross($"cost-{line.Id}", "Remove this cost"))
            {
                removed = line;
            }

            form.Next();
        }

        if (removed is not null)
        {
            goal.Lines.Remove(removed);
            GoalsChanged();
        }

        if (addingCostTo != goal.Id)
        {
            if (form.Link("add-cost", "Add a cost", 0))
            {
                (addingCostTo, costTitle, costAmount) = (goal.Id, string.Empty, 0);
            }

            form.Next();
            return;
        }

        form.Y += 3;
        var done = form.CostBoxes(ref costTitle, ref costAmount);
        form.Next(3);
        if (done && costTitle.Trim().Length > 0 && costAmount > 0)
        {
            goal.Lines.Add(new BudgetLine { Title = costTitle.Trim(), Amount = costAmount });
            addingCostTo = null;
            GoalsChanged();
        }
    }

    /// <summary>What a goal is for: its name, who buys the house and where, whose gil pays for it, and what comes after it.</summary>
    private void DrawGoalDetails(FormRows form, Budget goal)
    {
        var goals = plugin.Store.Data.Budgets;
        form.Group("What it's for");
        form.Name("Name");
        var name = goal.Name;
        if (form.TextBox("name", ref name, 40))
        {
            goal.Name = name;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            goal.Name = goal.Name.Trim().Length == 0 ? HousingGoals.NameFor(goal.Size, goal.Buyer) : goal.Name.Trim();
            GoalsChanged();
        }

        form.Next(6);
        if (goal.IsHouse)
        {
            form.Name("For");
            var buyer = (int)goal.Buyer;
            if (form.Switch("buyer", ["Personal", "Free Company"], ref buyer))
            {
                HousingGoals.Change(goal, goal.Size, (BuyerType)buyer);
                GoalsChanged();
            }

            form.Next(6);
            form.Name("Districts");
            if (form.Chips(goal.Districts, Enum.GetValues<ResidentialDistrict>(), d => HousingInfo.ShortName(d), "Any"))
            {
                GoalsChanged();
            }

            form.Next();
            form.Name("World");
            using (var list = form.List("world", goal.World.Length == 0 ? "Your characters' home worlds" : goal.World))
            {
                if (list)
                {
                    ChooseGoalWorld(goal);
                }
            }

            form.Next();
        }

        form.Name("Whose gil");
        using (var list = form.List("gil", form.Fit(GilOf(goal), string.Empty)))
        {
            if (list)
            {
                ChooseGoalGil(goal);
            }
        }

        form.Next();
        var retainers = goal.IncludeRetainers;
        if (form.Checkbox("retainers", "What's on retainers too", ref retainers))
        {
            goal.IncludeRetainers = retainers;
            GoalsChanged();
        }

        form.Next();
        form.Name("After this");
        using (var list = form.List("after", form.Fit(goals.FirstOrDefault(g => g.Id == goal.NextGoalId)?.Name ?? "Nothing", string.Empty)))
        {
            if (list)
            {
                DrawNextGoals(goals, goal);
            }
            else
            {
                Widgets.HoverTip("The goal that follows once you have this one, such as a larger plot. A house bought for this goal then moves there.");
            }
        }

        form.Next();
    }

    private string GilOf(Budget goal) => goal.Scope switch
    {
        BudgetScope.Account => $"Account \"{goal.AccountTag}\"",
        BudgetScope.Character => plugin.Store.Characters.Find(goal.CharacterId)?.Name ?? "One character",
        _ => "All characters",
    };

    private void ChooseGoalGil(Budget goal)
    {
        var characters = plugin.Store.Characters.All;
        void Choose(BudgetScope scope, string? account = null, ulong character = 0)
        {
            goal.Scope = scope;
            goal.AccountTag = account ?? goal.AccountTag;
            goal.CharacterId = scope == BudgetScope.Character ? character : goal.CharacterId;
            GoalsChanged();
        }

        if (ImGui.Selectable("All characters", goal.Scope == BudgetScope.Everyone))
        {
            Choose(BudgetScope.Everyone);
        }

        foreach (var tag in characters.Select(c => c.AccountTag).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ImGui.Selectable($"Account \"{tag}\"", goal.Scope == BudgetScope.Account && goal.AccountTag == tag))
            {
                Choose(BudgetScope.Account, account: tag);
            }
        }

        foreach (var who in characters)
        {
            if (ImGui.Selectable($"{who.Name}##{who.ContentId}", goal.Scope == BudgetScope.Character && goal.CharacterId == who.ContentId))
            {
                Choose(BudgetScope.Character, character: who.ContentId);
            }
        }
    }

    private void ChooseGoalWorld(Budget goal)
    {
        void Choose(string world)
        {
            goal.World = world;
            GoalsChanged();
        }

        if (ImGui.Selectable("Your characters' home worlds", goal.World.Length == 0))
        {
            Choose(string.Empty);
        }

        foreach (var world in plugin.Store.Characters.All.Select(c => c.HomeWorldName).Concat(plugin.Configuration.WatchedWorlds)
            .Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.OrdinalIgnoreCase).Order())
        {
            if (ImGui.Selectable(world, string.Equals(goal.World, world, StringComparison.OrdinalIgnoreCase)))
            {
                Choose(world);
            }
        }
    }
}
