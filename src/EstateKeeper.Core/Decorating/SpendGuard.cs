namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Interim spending safeguards for the shopping run (Renomaly approved the plan, 2026-12-13): a hard total limit of
/// the estimate plus the price tolerance, and a gil balance the run never spends below. The full SpendGuard with
/// per-run overrides comes with the Shopping Planner.
/// </summary>
public static class SpendGuard
{
    /// <summary>The market board tax the estimate assumes, in percent (the most a city charges).</summary>
    public const int MarketTaxPercent = 5;

    /// <summary>Gets what a run is expected to cost: merchant prices plus market prices with the market tax.</summary>
    /// <param name="merchants">Gil at merchants (no tax).</param>
    /// <param name="market">Gil on the market board before tax.</param>
    /// <returns>The estimate in gil.</returns>
    public static long Estimate(long merchants, long market) =>
        Math.Max(0, merchants) + Math.Max(0, market) + (long)Math.Ceiling(Math.Max(0, market) * MarketTaxPercent / 100.0);

    /// <summary>Gets the most a run may spend in total: the estimate plus the price tolerance.</summary>
    /// <param name="estimate">The run's estimate.</param>
    /// <param name="tolerancePercent">The price tolerance in percent.</param>
    /// <returns>The limit in gil.</returns>
    public static long Limit(long estimate, int tolerancePercent) => MarketRun.Cap(estimate, tolerancePercent);

    /// <summary>Gets why a purchase must not go ahead, or null when it may.</summary>
    /// <param name="price">What the purchase costs, tax included.</param>
    /// <param name="spent">What the run has spent so far.</param>
    /// <param name="limit">The run's total limit.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="keep">Gil to keep.</param>
    /// <returns>A reason, or null.</returns>
    public static string? Refuse(long price, long spent, long limit, long gil, long keep)
    {
        if (spent + price > limit)
        {
            return $"buying it would take the run to {spent + price:N0} gil, over its limit of {limit:N0}";
        }

        if (gil - price < keep)
        {
            return gil < price
                ? $"you have {gil:N0} gil and it costs {price:N0}"
                : $"buying it would leave you under the {keep:N0} gil you keep";
        }

        return null;
    }

    /// <summary>Gets how many at <paramref name="unit"/> each fit under the limit and above the gil to keep.</summary>
    /// <param name="unit">Price for one.</param>
    /// <param name="spent">What the run has spent so far.</param>
    /// <param name="limit">The run's total limit.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="keep">Gil to keep.</param>
    /// <returns>How many may be bought; 0 when none.</returns>
    public static long Affordable(long unit, long spent, long limit, long gil, long keep)
    {
        if (unit <= 0)
        {
            return long.MaxValue;
        }

        var room = Math.Min(limit - spent, gil - keep);
        return room <= 0 ? 0 : room / unit;
    }

    /// <summary>Gets why a run must not start, or null when it may.</summary>
    /// <param name="estimate">The run's estimate.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="keep">Gil to keep.</param>
    /// <returns>A reason, or null.</returns>
    public static string? RefuseStart(long estimate, long gil, long keep) =>
        gil - estimate < keep
            ? $"The shopping run costs about {estimate:N0} gil, you have {gil:N0} and keep at least {keep:N0}."
            : null;
}
