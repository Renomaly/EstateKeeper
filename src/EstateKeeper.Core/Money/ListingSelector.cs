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

        var cap = need + Math.Max(0, maxExcess);
        var usable = Enumerable.Range(0, listings.Count).Where(i => listings[i].Quantity > 0 && listings[i].Unit > 0).ToList();

        // dp[k, q] = cheapest cost to hold exactly q pieces using only the first k usable listings.
        var n = usable.Count;
        var dp = new long[n + 1, cap + 1];
        for (var q = 1; q <= cap; q++)
        {
            dp[0, q] = long.MaxValue;
        }

        for (var k = 1; k <= n; k++)
        {
            var listing = listings[usable[k - 1]];
            for (var q = 0; q <= cap; q++)
            {
                var without = dp[k - 1, q];
                var with = q >= listing.Quantity && dp[k - 1, q - listing.Quantity] != long.MaxValue
                    ? dp[k - 1, q - listing.Quantity] + listing.Cost
                    : long.MaxValue;
                dp[k, q] = Math.Min(without, with);
            }
        }

        var target = -1;
        for (var q = need; q <= cap; q++)
        {
            if (dp[n, q] != long.MaxValue && (target < 0 || dp[n, q] < dp[n, target]))
            {
                target = q;
            }
        }

        var onlyLarger = false;
        if (target < 0)
        {
            onlyLarger = usable.Sum(i => listings[i].Quantity) >= need;
            for (var q = need - 1; q > 0; q--)
            {
                if (dp[n, q] != long.MaxValue)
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
        for (var k = n; k >= 1 && left > 0; k--)
        {
            if (dp[k, left] != dp[k - 1, left])
            {
                picked.Add(usable[k - 1]);
                left -= listings[usable[k - 1]].Quantity;
            }
        }

        picked.Reverse();
        var quantity = picked.Sum(i => listings[i].Quantity);
        var total = picked.Sum(i => listings[i].Cost);
        return new ListingSelection(picked, quantity, total, Math.Max(0, need - quantity), onlyLarger);
    }
}
