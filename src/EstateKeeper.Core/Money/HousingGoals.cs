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
    /// Gives wishlist items that belong to no goal (from before goals existed, or whose goal was removed) to the first goal.
    /// Returns true when anything changed.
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
        foreach (var item in wishlist.Where(w => w.GoalId is not { } id || !ids.Contains(id)))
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

    /// <summary>Describes the goal in a few words, such as "Personal · Mist, Goblet · Adamantoise".</summary>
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
            parts.Add(string.Join(", ", goal.Districts.Select(d => HousingInfo.Name(d).Replace("The ", string.Empty, StringComparison.Ordinal))));
        }

        parts.Add(goal.World.Length > 0 ? goal.World : "home world");
        return string.Join(" · ", parts);
    }
}
