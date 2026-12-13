namespace EstateKeeper.Core.Decorating;

/// <summary>A furnishing to buy from a merchant on a shopping run.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Quantity">How many to buy.</param>
/// <param name="UnitPrice">The merchant's price for one, in gil.</param>
public sealed record ShoppingNeed(uint ItemId, string Name, int Quantity, long UnitPrice)
{
    /// <summary>Gets what the whole line costs.</summary>
    public long Total => UnitPrice * Quantity;
}

/// <summary>One merchant to visit and what to buy there.</summary>
/// <typeparam name="TVendor">How the plugin describes a merchant.</typeparam>
/// <param name="Vendor">The merchant.</param>
/// <param name="Items">What to buy from them.</param>
public sealed record ShoppingStop<TVendor>(TVendor Vendor, IReadOnlyList<ShoppingNeed> Items)
{
    /// <summary>Gets the stop's total in gil.</summary>
    public long Total => Items.Sum(i => i.Total);

    /// <summary>Gets how many pieces the stop buys.</summary>
    public int Pieces => Items.Sum(i => i.Quantity);
}

/// <summary>The merchants to visit, in order, and anything no reachable merchant sells.</summary>
/// <typeparam name="TVendor">How the plugin describes a merchant.</typeparam>
/// <param name="Stops">The stops in visiting order.</param>
/// <param name="Unreachable">Needs that only merchants EstateKeeper can't travel to sell.</param>
public sealed record ShoppingRoute<TVendor>(IReadOnlyList<ShoppingStop<TVendor>> Stops, IReadOnlyList<ShoppingNeed> Unreachable)
{
    /// <summary>Gets the whole run's total in gil.</summary>
    public long Total => Stops.Sum(s => s.Total);
}

/// <summary>
/// Plans a shopping run (Renomaly, 2026-12-13: "automatically go and buy it from the merchant"): as few merchants
/// as possible, preferring ones that are easier to reach.
/// </summary>
public static class ShoppingPlan
{
    /// <summary>Plans the run.</summary>
    /// <typeparam name="TVendor">How the plugin describes a merchant; equal values are the same merchant.</typeparam>
    /// <param name="needs">What to buy.</param>
    /// <param name="sellers">The merchants selling an item.</param>
    /// <param name="cost">How hard a merchant is to reach: lower is easier, null means EstateKeeper can't get there.</param>
    /// <returns>The route.</returns>
    public static ShoppingRoute<TVendor> Plan<TVendor>(IEnumerable<ShoppingNeed> needs, Func<uint, IEnumerable<TVendor>> sellers, Func<TVendor, int?> cost)
        where TVendor : notnull
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(sellers);
        ArgumentNullException.ThrowIfNull(cost);

        var unreachable = new List<ShoppingNeed>();
        var options = new List<(ShoppingNeed Need, List<TVendor> Vendors)>();
        foreach (var need in needs.Where(n => n.Quantity > 0))
        {
            var vendors = sellers(need.ItemId).Distinct().Where(v => cost(v) is not null).ToList();
            if (vendors.Count == 0)
            {
                unreachable.Add(need);
            }
            else
            {
                options.Add((need, vendors));
            }
        }

        // Greedy set cover: the merchant who sells the most remaining items, the easier one on a tie.
        var stops = new List<ShoppingStop<TVendor>>();
        while (options.Count > 0)
        {
            var best = options
                .SelectMany(o => o.Vendors)
                .Distinct()
                .Select(v => (Vendor: v, Count: options.Count(o => o.Vendors.Contains(v)), Cost: cost(v) ?? int.MaxValue))
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Cost)
                .First();
            var bought = options.Where(o => o.Vendors.Contains(best.Vendor)).ToList();
            stops.Add(new ShoppingStop<TVendor>(best.Vendor, bought.Select(o => o.Need).ToList()));
            options.RemoveAll(o => o.Vendors.Contains(best.Vendor));
        }

        // Visit the easiest merchant first.
        return new ShoppingRoute<TVendor>(stops.OrderBy(s => cost(s.Vendor) ?? int.MaxValue).ToList(), unreachable);
    }
}
