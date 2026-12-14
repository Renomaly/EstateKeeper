namespace EstateKeeper.Core.Decorating;

/// <summary>What the run does with the listings it sees for one item.</summary>
public enum MarketAction
{
    /// <summary>Buy the listing at <see cref="MarketDecision.Index"/>.</summary>
    Buy,

    /// <summary>Leave this item on this world and carry on; a cheaper world may still supply it.</summary>
    SkipItem,

    /// <summary>Stop the run: buying would go below the gil the player keeps.</summary>
    StopRun,
}

/// <summary>The run's decision on one item's listings.</summary>
/// <param name="Action">What to do.</param>
/// <param name="Index">The listing to buy; -1 otherwise.</param>
/// <param name="Price">What that listing costs, tax included.</param>
/// <param name="Reason">Why not, in words for the report.</param>
public sealed record MarketDecision(MarketAction Action, int Index, long Price, string? Reason)
{
    /// <summary>
    /// Decides what to do with a market board's listings (moved out of the run for testing, plan Phase 5): the
    /// cheapest listing within the price tolerance that doesn't buy more than needed, then the run's limit and the
    /// gil to keep.
    /// </summary>
    /// <param name="listings">Each listing's quantity, price for one before tax, and total with tax. Unusable ones have quantity 0.</param>
    /// <param name="left">Pieces still needed.</param>
    /// <param name="planned">The price for one the plan was made at, before tax.</param>
    /// <param name="tolerancePercent">How far over the planned price a listing may be.</param>
    /// <param name="spent">What the run has spent so far.</param>
    /// <param name="limit">The run's total limit.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="keep">Gil to keep.</param>
    /// <returns>The decision.</returns>
    public static MarketDecision Decide(
        IReadOnlyList<(int Quantity, long Unit, long Paid)> listings,
        int left,
        long planned,
        int tolerancePercent,
        long spent,
        long limit,
        long gil,
        long keep)
    {
        // Universalis prices (and so the cap) are before tax; listings are compared before tax too, then paid with tax.
        var cap = MarketRun.Cap(planned, tolerancePercent);
        var pick = MarketRun.PickListing([.. listings.Select(l => (l.Quantity, l.Unit))], left, cap);
        if (pick < 0)
        {
            var anyCheap = listings.Any(o => o.Quantity > 0 && o.Unit <= cap);
            return new MarketDecision(MarketAction.SkipItem, -1, 0, anyCheap
                ? $"only stacks bigger than the {left} still needed at up to {MarketRun.WithTax(cap):N0} with tax"
                : $"every listing was above {MarketRun.WithTax(cap):N0} gil with tax ({tolerancePercent}% over {MarketRun.WithTax(planned):N0})");
        }

        var price = listings[pick].Paid;
        if (SpendGuard.Refuse(price, spent, limit, gil, keep) is { } refused)
        {
            // Over the run's limit: skip this item and carry on with cheaper ones. Below the gil to keep: stop.
            return spent + price > limit && gil - price >= keep
                ? new MarketDecision(MarketAction.SkipItem, -1, price, $"the cheapest listing, {price:N0} with tax, would take the run to {spent + price:N0} gil, over its limit of {limit:N0}")
                : new MarketDecision(MarketAction.StopRun, -1, price, refused);
        }

        return new MarketDecision(MarketAction.Buy, pick, price, null);
    }
}
