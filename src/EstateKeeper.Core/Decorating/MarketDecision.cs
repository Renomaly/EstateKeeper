using EstateKeeper.Core.Money;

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
    /// Gets a value indicating whether the listing is a fallback: nothing was within the planned price's tolerance,
    /// so another seller's dearer listing on the same board was taken, within the fallback ceiling.
    /// </summary>
    public bool Fallback { get; init; }

    /// <summary>
    /// Decides what to do with a market board's listings (moved out of the run for testing, plan Phase 5): the
    /// listings within the price tolerance are chosen as the planner chooses them (<see cref="ListingSelector"/>:
    /// the cheapest whole stacks that cover what's left, within the extra pieces allowed), then the run's limit and
    /// the gil to keep. One listing is bought at a time and the board is read again, so the choice is remade each time.
    /// </summary>
    /// <param name="listings">Each listing's quantity, price for one before tax, and total with tax. Unusable ones have quantity 0.</param>
    /// <param name="left">Pieces still needed.</param>
    /// <param name="planned">The price for one the plan was made at, before tax.</param>
    /// <param name="tolerancePercent">How far over the planned price a listing may be.</param>
    /// <param name="spent">What the run has spent so far.</param>
    /// <param name="limit">The run's total limit.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="keep">Gil to keep.</param>
    /// <param name="maxExcess">Most extra pieces a stack may bring, as the plan allowed.</param>
    /// <param name="ceiling">The most one may cost before tax on a fallback world, counted from the price first planned; 0 for none.</param>
    /// <param name="reach">
    /// How far another seller's listing on this board may go, before tax, when nothing is within the tolerance: the
    /// fallback ceiling counted from the price first planned, and no dearer than the next world would be. 0 for none.
    /// The same rule as for another world, so a dearer source is treated alike wherever it is (Renomaly, 2026-12-15).
    /// </param>
    /// <returns>The decision.</returns>
    public static MarketDecision Decide(
        IReadOnlyList<(int Quantity, long Unit, long Paid)> listings,
        int left,
        long planned,
        int tolerancePercent,
        long spent,
        long limit,
        long gil,
        long keep,
        int maxExcess = 0,
        long ceiling = 0,
        long reach = 0)
    {
        var first = Within(listings, left, planned, tolerancePercent, spent, limit, gil, keep, maxExcess, ceiling, 0);
        if (first.Action != MarketAction.SkipItem || first.Index >= 0 || first.Price > 0 || reach <= 0)
        {
            return first;
        }

        var wider = Within(listings, left, planned, tolerancePercent, spent, limit, gil, keep, maxExcess, 0, reach);
        return wider.Action == MarketAction.Buy ? wider with { Fallback = true } : first;
    }

    private static MarketDecision Within(
        IReadOnlyList<(int Quantity, long Unit, long Paid)> listings,
        int left,
        long planned,
        int tolerancePercent,
        long spent,
        long limit,
        long gil,
        long keep,
        int maxExcess,
        long ceiling,
        long reach)
    {
        // Universalis prices (and so the cap) are before tax; listings are compared before tax too, then paid with tax.
        var cap = MarketRun.Cap(planned, tolerancePercent);
        var capped = ceiling > 0 && ceiling < cap;
        if (capped)
        {
            cap = ceiling;
        }

        if (reach > cap)
        {
            cap = reach;
        }

        // The same selection the planner made its estimate with (follow-up review, 2026-12-15): a combination of
        // whole stacks, not the single cheapest listing, so the run doesn't pass over a stack the plan counted on.
        var within = Enumerable.Range(0, listings.Count).Where(i => listings[i].Quantity > 0 && listings[i].Unit > 0 && listings[i].Unit <= cap).ToList();
        var chosen = ListingSelector.Choose(
            [.. within.Select(i => new MarketListing(string.Empty, listings[i].Quantity, listings[i].Unit, false, Math.Max(0, listings[i].Paid - (listings[i].Unit * listings[i].Quantity)), default))],
            left,
            Math.Max(0, maxExcess));
        var pick = chosen.Picked.Count == 0 ? -1 : chosen.Picked.Select(i => within[i]).OrderBy(i => listings[i].Unit).ThenBy(i => i).First();
        if (pick < 0)
        {
            var anyCheap = listings.Any(o => o.Quantity > 0 && o.Unit <= cap);
            return new MarketDecision(MarketAction.SkipItem, -1, 0, anyCheap
                ? $"only stacks bigger than the {left} still needed at up to {MarketRun.WithTax(cap):N0} with tax"
                : capped ? $"every listing was above {MarketRun.WithTax(cap):N0} gil with tax, the most another world may charge for it"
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
