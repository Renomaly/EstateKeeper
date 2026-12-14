namespace EstateKeeper.Core.Decorating;

/// <summary>How many of an item the run buys from a merchant in one purchase, or why it stops.</summary>
/// <param name="Amount">Pieces to buy now; 0 when the run must stop.</param>
/// <param name="Reason">Why the run stops, when it does.</param>
public sealed record MerchantDecision(int Amount, string? Reason)
{
    /// <summary>The most a shop window sells in one purchase.</summary>
    public const int MostPerPurchase = 99;

    /// <summary>
    /// Decides one merchant purchase (moved out of the run for testing, plan Phase 5): as many as are still needed,
    /// no more than a stack or the shop's 99, and never past the run's limit or the gil to keep.
    /// </summary>
    /// <param name="left">Pieces still needed.</param>
    /// <param name="unit">Price for one.</param>
    /// <param name="stack">The item's stack size.</param>
    /// <param name="spent">What the run has spent so far.</param>
    /// <param name="limit">The run's total limit.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="keep">Gil to keep.</param>
    /// <returns>The decision.</returns>
    public static MerchantDecision Decide(int left, long unit, int stack, long spent, long limit, long gil, long keep)
    {
        var affordable = SpendGuard.Affordable(unit, spent, limit, gil, keep);
        if (affordable <= 0)
        {
            return new MerchantDecision(0, SpendGuard.Refuse(unit, spent, limit, gil, keep) ?? "not enough gil");
        }

        var amount = (int)Math.Min(Math.Min(Math.Max(0, left), Math.Max(1, stack)), Math.Min(MostPerPurchase, affordable));
        return new MerchantDecision(amount, null);
    }
}
