namespace EstateKeeper.Core.Money;

/// <summary>Which listings to buy for one item, and what they cost with tax.</summary>
/// <param name="Picked">Indexes into the listings given.</param>
/// <param name="Quantity">Pieces the picked stacks hold.</param>
/// <param name="Cost">Gil with tax.</param>
/// <param name="Short">Pieces still missing (0 when the need is met).</param>
/// <param name="OnlyLargerStacks">True when the need could be met, but only by going over the excess limit.</param>
public sealed record ListingSelection(IReadOnlyList<int> Picked, int Quantity, long Cost, int Short, bool OnlyLargerStacks)
{
    /// <summary>Gets an empty selection for a need of <paramref name="need"/>.</summary>
    /// <param name="need">Pieces needed.</param>
    /// <param name="onlyLarger">Whether only larger stacks were available.</param>
    /// <returns>The selection.</returns>
    public static ListingSelection Nothing(int need, bool onlyLarger = false) => new([], 0, 0, Math.Max(0, need), onlyLarger);
}

/// <summary>
/// Picks whole market board listings for one item (plan: Pricing, ListingSelector). Stacks can't be split, so this is a
/// bounded 0/1 knapsack over quantity 0 to need + maxExcess that minimises cost with tax. Exact for the listings
/// given; with at most 100 listings and furnishing quantities it is fast.
/// </summary>
public static class ListingSelector
{
    /// <summary>Picks the cheapest whole listings that cover <paramref name="need"/> without buying more than <paramref name="maxExcess"/> extra.</summary>
    /// <param name="listings">The listings to choose from.</param>
    /// <param name="need">Pieces needed.</param>
    /// <param name="maxExcess">Most extra pieces allowed (Renomaly's default 0).</param>
    /// <returns>The cheapest full cover, or when none fits, the most pieces that can be bought up to the need, cheapest.</returns>
    public static ListingSelection Choose(IReadOnlyList<MarketListing> listings, int need, int maxExcess = 0)
    {
        ArgumentNullException.ThrowIfNull(listings);
        if (need <= 0)
        {
            return new ListingSelection([], 0, 0, 0, false);
        }

        var usable = Enumerable.Range(0, listings.Count).Where(i => listings[i].Quantity > 0 && listings[i].Unit > 0).ToList();

        // No selection can hold more than every listing together, so large needs (999 ore, 9,999 crystals) only cost
        // what is for sale (general shopping, 2026-12-17). One row of costs plus one bit per listing and quantity
        // replaces the full table, which needed 80 MB for a 99,999-piece line.
        var total = usable.Sum(i => (long)listings[i].Quantity);
        var cap = (int)Math.Min(need + (long)Math.Max(0, maxExcess), total);
        var n = usable.Count;

        // dp[q] = cheapest cost to hold exactly q pieces using the listings seen so far; took[k][q] = listing k was used for it.
        var dp = new long[cap + 1];
        for (var q = 1; q <= cap; q++)
        {
            dp[q] = long.MaxValue;
        }

        var took = new System.Collections.BitArray[n];
        for (var k = 0; k < n; k++)
        {
            var listing = listings[usable[k]];
            took[k] = new System.Collections.BitArray(cap + 1);
            for (var q = cap; q >= listing.Quantity; q--)
            {
                var before = dp[q - listing.Quantity];
                if (before != long.MaxValue && before + listing.Cost < dp[q])
                {
                    dp[q] = before + listing.Cost;
                    took[k][q] = true;
                }
            }
        }

        var target = -1;
        for (var q = need; q <= cap; q++)
        {
            if (dp[q] != long.MaxValue && (target < 0 || dp[q] < dp[target]))
            {
                target = q;
            }
        }

        var onlyLarger = false;
        if (target < 0)
        {
            onlyLarger = total >= need;
            for (var q = Math.Min(need - 1, cap); q > 0; q--)
            {
                if (dp[q] != long.MaxValue)
                {
                    target = q;
                    break;
                }
            }

            if (target < 0)
            {
                return ListingSelection.Nothing(need, onlyLarger);
            }
        }

        var picked = new List<int>();
        var left = target;
        for (var k = n - 1; k >= 0 && left > 0; k--)
        {
            if (took[k][left])
            {
                picked.Add(usable[k]);
                left -= listings[usable[k]].Quantity;
            }
        }

        picked.Reverse();
        var quantity = picked.Sum(i => listings[i].Quantity);
        var cost = picked.Sum(i => listings[i].Cost);
        return new ListingSelection(picked, quantity, cost, Math.Max(0, need - quantity), onlyLarger);
    }
}
