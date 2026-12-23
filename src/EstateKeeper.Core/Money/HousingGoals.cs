using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Money;

/// <summary>
/// Housing goals: a <see cref="Budget"/> that also says what the player wants (size, ownership, districts, world)
/// so the rest of EstateKeeper (plot browser, entry planner, furnishings, relocation) can reuse it.
/// </summary>
public static class HousingGoals
{
    /// <summary>Makes a goal for a house of <paramref name="size"/>, priced at the top tier with its permit added, or an apartment when size is null.</summary>
    public static Budget Create(PlotSize? size, BuyerType buyer)
    {
        if (size is not { } s)
        {
            return new Budget { Name = "Apartment", GoalGil = HousingCosts.Apartment, IncludeWishlist = false };
        }

        var (_, high) = HousingCosts.PlotPrice(s);
        return new Budget
        {
            Name = $"{s} {(buyer == BuyerType.FreeCompany ? "FC house" : "house")}",
            GoalGil = high,
            Size = s,
            Buyer = buyer,
            Lines = [new BudgetLine { Title = $"{s} construction permit", Amount = HousingCosts.Permit(s) }],
        };
    }

    /// <summary>Gets the wishlist items budgeted under <paramref name="goal"/>.</summary>
    public static IEnumerable<WishlistItem> ItemsFor(Budget goal, IEnumerable<WishlistItem> wishlist)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(wishlist);
        return wishlist.Where(w => w.GoalId == goal.Id);
    }

    /// <summary>
    /// Gives Unsorted wishlist items that belong to no goal (from before goals existed, or whose goal was removed) to
    /// the first goal. Items in a decorating project are left alone: they follow their project's goal, none included
    /// (<c>DecorProjects.SyncGoals</c>). Returns true when anything changed.
    /// </summary>
    public static bool AdoptLooseItems(IReadOnlyList<Budget> goals, IEnumerable<WishlistItem> wishlist)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(wishlist);
        if (goals.Count == 0)
        {
            return false;
        }

        var ids = goals.Select(g => g.Id).ToHashSet();
        var changed = false;
        foreach (var item in wishlist.Where(w => w.ProjectId is null && (w.GoalId is not { } id || !ids.Contains(id))))
        {
            item.GoalId = goals[0].Id;
            changed = true;
        }

        return changed;
    }

    /// <summary>Gets a plot filter for the plots this goal is after: its size, districts, buyers and price.</summary>
    public static PlotFilter FilterFor(Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return new PlotFilter
        {
            Sizes = goal.Size is { } size ? [size] : [],
            Districts = [.. goal.Districts],
            Buyer = goal.Buyer == BuyerType.FreeCompany ? BuyerFilter.FreeCompany : BuyerFilter.Personal,
            MaxPrice = goal.IsHouse ? goal.GoalGil : 0,
            EnterableOnly = true,
        };
    }

    /// <summary>Says whether a live plot is one this goal is after, including its world when one is set.</summary>
    public static bool Wants(Budget goal, LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(plot);
        return goal.IsHouse
            && FilterFor(goal).Matches(plot)
            && (goal.World.Length == 0 || string.Equals(goal.World, plot.World, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Copies the goal's preferences into an existing filter, keeping its sort order.</summary>
    public static void Apply(Budget goal, PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var wanted = FilterFor(goal);
        filter.Sizes = wanted.Sizes;
        filter.Districts = wanted.Districts;
        filter.Buyer = wanted.Buyer;
        filter.MaxPrice = wanted.MaxPrice;
        filter.EnterableOnly = true;
    }

    /// <summary>Describes the goal in a few words, such as "Personal, Mist or Goblet, Adamantoise".</summary>
    public static string Describe(Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        if (!goal.IsHouse)
        {
            return "Apartment";
        }

        var parts = new List<string> { goal.Buyer == BuyerType.FreeCompany ? "Free Company" : "Personal" };
        if (goal.Districts.Count > 0)
        {
            parts.Add(string.Join(" or ", goal.Districts.Select(d => HousingInfo.ShortName(d))));
        }

        parts.Add(goal.World.Length > 0 ? goal.World : "home world");
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Gets the goals being worked towards in the order they get their gil: the primary one first, then the player's order,
    /// with every step of a path after the steps before it.
    /// </summary>
    public static IReadOnlyList<Budget> Active(IEnumerable<Budget> goals)
    {
        ArgumentNullException.ThrowIfNull(goals);
        var all = goals.ToList();
        var order = new List<Budget>();
        var placed = new HashSet<Guid>();
        foreach (var goal in all.Where(g => g.IsActive).OrderByDescending(g => g.Primary))
        {
            Place(goal);
        }

        return order;

        void Place(Budget goal)
        {
            if (!placed.Add(goal.Id))
            {
                return;
            }

            if (LeadingTo(all, goal) is { } before)
            {
                Place(before);
            }

            if (goal.IsActive)
            {
                order.Add(goal);
            }
        }
    }

    /// <summary>
    /// Gets whether a goal can change places with the one above or below it. A step of a path stays after the steps before it.
    /// </summary>
    /// <param name="goals">Every goal.</param>
    /// <param name="goal">The goal.</param>
    /// <param name="up">Whether to move it up, to get its gil sooner.</param>
    public static bool CanMove(IReadOnlyList<Budget> goals, Budget goal, bool up)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        return Neighbour(goals, goal, up) is { } other && !(up ? IsStepBefore(goals, other, goal) : IsStepBefore(goals, goal, other));
    }

    /// <summary>Moves a goal one place up or down in the order the goals get their gil, if it can (see <see cref="CanMove"/>).</summary>
    /// <param name="goals">Every goal, in the player's order.</param>
    /// <param name="goal">The goal.</param>
    /// <param name="up">Whether to move it up.</param>
    public static void Move(List<Budget> goals, Budget goal, bool up)
    {
        if (!CanMove(goals, goal, up))
        {
            return;
        }

        var order = Active(goals).ToList();
        var at = order.IndexOf(goal);
        order.RemoveAt(at);
        order.Insert(up ? at - 1 : at + 1, goal);

        // The others keep their places in the list.
        var next = 0;
        for (var i = 0; i < goals.Count; i++)
        {
            if (goals[i].IsActive)
            {
                goals[i] = order[next++];
            }
        }

        SetPrimary(goals, order[0]);
    }

    private static Budget? Neighbour(IReadOnlyList<Budget> goals, Budget goal, bool up)
    {
        var order = Active(goals).ToList();
        var at = order.IndexOf(goal);
        return at < 0 || (up && at == 0) || (!up && at == order.Count - 1) ? null : order[up ? at - 1 : at + 1];
    }

    private static bool IsStepBefore(IEnumerable<Budget> goals, Budget goal, Budget later) =>
        Path(goals, later).TakeWhile(g => g.Id != later.Id).Any(g => g.Id == goal.Id);

    /// <summary>Gets the primary goal: the active goal marked primary, otherwise the first active goal, or null.</summary>
    public static Budget? PrimaryOf(IEnumerable<Budget> goals)
    {
        ArgumentNullException.ThrowIfNull(goals);
        var active = goals.Where(g => g.IsActive).ToList();
        return active.FirstOrDefault(g => g.Primary) ?? active.FirstOrDefault();
    }

    /// <summary>Makes <paramref name="goal"/> the only primary goal.</summary>
    public static void SetPrimary(IEnumerable<Budget> goals, Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        foreach (var other in goals)
        {
            other.Primary = ReferenceEquals(other, goal);
        }
    }

    /// <summary>
    /// Pauses, completes, archives or resumes a goal. A primary goal that stops being active hands primary on to the
    /// goal it leads to when that one is active, otherwise to the next active goal.
    /// </summary>
    public static void SetStatus(IReadOnlyList<Budget> goals, Budget goal, GoalStatus status, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        goal.Status = status;
        goal.StatusChangedAt = now;
        if (status == GoalStatus.Active || !goal.Primary)
        {
            return;
        }

        goal.Primary = false;
        var next = goals.FirstOrDefault(g => g.Id == goal.NextGoalId && g.IsActive) ?? goals.FirstOrDefault(g => g.IsActive);
        if (next is not null)
        {
            SetPrimary(goals, next);
        }
    }

    /// <summary>Removes a goal, unlinking any goal that led to it and handing primary on.</summary>
    public static void Remove(List<Budget> goals, Budget goal, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        SetStatus(goals, goal, GoalStatus.Archived, now);
        goals.Remove(goal);
        foreach (var other in goals.Where(g => g.NextGoalId == goal.Id))
        {
            other.NextGoalId = goal.NextGoalId;
        }
    }

    /// <summary>
    /// Makes <paramref name="goal"/> lead to <paramref name="next"/> (or to nothing). A goal follows at most one goal,
    /// so any other goal that led to <paramref name="next"/> is unlinked: otherwise it would sit on two paths that cost it
    /// differently (QA on PR 66). Returns the goal that was unlinked, or null.
    /// </summary>
    public static Budget? LeadTo(IEnumerable<Budget> goals, Budget goal, Budget? next)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        Budget? unlinked = null;
        if (next is not null)
        {
            foreach (var other in goals.Where(g => g.Id != goal.Id && g.NextGoalId == next.Id))
            {
                other.NextGoalId = null;
                unlinked = other;
            }
        }

        goal.NextGoalId = next?.Id;
        return unlinked;
    }

    /// <summary>Gets the goal that leads to <paramref name="goal"/>, or null.</summary>
    public static Budget? LeadingTo(IEnumerable<Budget> goals, Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        return goals.FirstOrDefault(g => g.Id != goal.Id && g.NextGoalId == goal.Id);
    }

    /// <summary>Gets whether <paramref name="goal"/> can lead to <paramref name="next"/> without making a loop.</summary>
    public static bool CanLeadTo(IEnumerable<Budget> goals, Budget goal, Budget next)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(next);
        if (goal.Id == next.Id)
        {
            return false;
        }

        var byId = goals.ToDictionary(g => g.Id);
        var seen = new HashSet<Guid> { goal.Id };
        for (Guid? id = next.Id; id is { } current && byId.TryGetValue(current, out var step); id = step.NextGoalId)
        {
            if (!seen.Add(current))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Gets the path a goal is part of, first step to last: goals that lead to it, the goal, and the goals it leads to.
    /// A goal on its own is a path of one.
    /// </summary>
    public static IReadOnlyList<Budget> Path(IEnumerable<Budget> goals, Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        var list = goals.ToList();
        var byId = list.ToDictionary(g => g.Id);
        var seen = new HashSet<Guid> { goal.Id };

        var first = goal;
        while (list.FirstOrDefault(g => g.NextGoalId == first.Id && !seen.Contains(g.Id)) is { } before)
        {
            seen.Add(before.Id);
            first = before;
        }

        var path = new List<Budget> { first };
        var visited = new HashSet<Guid> { first.Id };
        while (path[^1].NextGoalId is { } nextId && byId.TryGetValue(nextId, out var next) && visited.Add(next.Id))
        {
            path.Add(next);
        }

        return path;
    }

    /// <summary>
    /// Gets the other active goals that count some of the same characters' gil, so saving for one is saving for both.
    /// Goals on the same path count too: until the first step is bought, its gil is the next step's gil.
    /// </summary>
    public static IReadOnlyList<Budget> Competing(IEnumerable<Budget> goals, Budget goal, IEnumerable<TrackedCharacter> characters)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        var chars = characters.ToList();
        var mine = BudgetMath.CharactersIn(goal, chars).Select(c => c.ContentId).ToHashSet();
        return goals
            .Where(g => g.IsActive && g.Id != goal.Id)
            .Where(g => (goal.Scope == BudgetScope.Everyone && g.Scope == BudgetScope.Everyone)
                || BudgetMath.CharactersIn(g, chars).Any(c => mine.Contains(c.ContentId)))
            .OrderByDescending(g => g.Primary)
            .ToList();
    }

    /// <summary>Gets "New purchase" or "Relocation", for a goal that replaces a house the player owns.</summary>
    public static string PurchaseType(Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return goal.ReplacesEstateId is null ? "New purchase" : "Relocation";
    }

    /// <summary>Gets a goal's one-line summary, such as "Large, Adamantoise, Free Company" or "Large, Home world, Relocation".</summary>
    public static string Summary(Budget goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var size = goal.Size is { } s ? s.ToString() : "Apartment";
        var world = goal.World.Length > 0 ? goal.World : "Home world";
        var kind = goal.ReplacesEstateId is not null ? "Relocation"
            : !goal.IsHouse ? "Personal"
            : goal.Buyer == BuyerType.FreeCompany ? "Free Company" : "Personal";
        return $"{size}, {world}, {kind}";
    }
}
