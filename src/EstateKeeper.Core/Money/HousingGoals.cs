using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Money;

/// <summary>
/// Housing goals: a <see cref="Budget"/> that also says what the player wants (size, ownership, districts, world)
/// so the rest of EstateKeeper (plot browser, entry planner, furnishings, relocation) can reuse it.
/// </summary>
public static class HousingGoals
{
    /// <summary>Makes a goal for a house of <paramref name="size"/>, at the most one costs and with its permit added, or for an apartment when size is null.</summary>
    public static Budget Create(PlotSize? size, BuyerType buyer)
    {
        var goal = new Budget { Name = string.Empty, IncludeWishlist = size is not null };
        Price(goal, size);
        Change(goal, size, size is null ? BuyerType.Personal : buyer);
        return goal;
    }

    /// <summary>Gets what a goal is called until the player names it, such as "A small house for the Free Company".</summary>
    public static string NameFor(PlotSize? size, BuyerType buyer) =>
        size is not { } s ? "An apartment" : $"A {s.ToString().ToLowerInvariant()} house{(buyer == BuyerType.FreeCompany ? " for the Free Company" : string.Empty)}";

    /// <summary>
    /// Changes what a goal is for. Its price and its permit go with the size, and so does its name as long as the player hasn't
    /// given it one.
    /// </summary>
    /// <param name="goal">The goal.</param>
    /// <param name="size">The size of the house, or null for an apartment.</param>
    /// <param name="buyer">Who buys it.</param>
    public static void Change(Budget goal, PlotSize? size, BuyerType buyer)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var unnamed = goal.Name.Length == 0 || goal.Name == NameFor(goal.Size, goal.Buyer);
        if (goal.Size != size)
        {
            Price(goal, size);
        }

        goal.Buyer = buyer;
        if (unnamed)
        {
            goal.Name = NameFor(size, buyer);
        }
    }

    /// <summary>Counts the construction permit in what a goal costs, or leaves it out.</summary>
    public static void CountPermit(Budget goal, bool counted)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var at = goal.Lines.FindIndex(GoalPathMath.IsPermit);
        goal.Lines.RemoveAll(GoalPathMath.IsPermit);
        if (counted && goal.Size is { } size)
        {
            goal.Lines.Insert(Math.Max(0, at), new BudgetLine { Title = $"{size} construction permit", Amount = HousingCosts.Permit(size) });
        }
    }

    private static void Price(Budget goal, PlotSize? size)
    {
        goal.Size = size;
        goal.GoalGil = size is { } s ? HousingCosts.PlotTiers(s)[0] : HousingCosts.Apartment;
        CountPermit(goal, true);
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

    /// <summary>
    /// Says whether owning a plot would reach this goal, going by its world, district and size. Its price doesn't matter: a
    /// plot that somebody has entered for is one they are ready to pay for.
    /// </summary>
    /// <param name="goal">The goal.</param>
    /// <param name="world">The plot's world.</param>
    /// <param name="district">The plot's district.</param>
    /// <param name="size">The plot's size, or null when it isn't known, which fits every goal.</param>
    public static bool Fits(Budget goal, string world, ResidentialDistrict district, PlotSize? size)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return goal.IsHouse
            && (size is null || size == goal.Size)
            && (goal.Districts.Count == 0 || goal.Districts.Contains(district))
            && (goal.World.Length == 0 || string.Equals(goal.World, world, StringComparison.OrdinalIgnoreCase));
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
        filter.FewerThan = 0;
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

}
