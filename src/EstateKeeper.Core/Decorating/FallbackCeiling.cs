namespace EstateKeeper.Core.Decorating;

/// <summary>What another world may charge when the listing a piece was planned on is gone.</summary>
public enum FallbackRule
{
    /// <summary>Never more than the planned price plus the price tolerance.</summary>
    KeepCeiling,

    /// <summary>Up to a set percentage above the planned price.</summary>
    Limited,

    /// <summary>Any price the run's total limit still covers.</summary>
    AnyWithinLimit,
}

/// <summary>
/// The price ceiling for a piece bought on a fallback world (Renomaly approved estatekeeper/continue-run-concept.png,
/// 2026-12-15). It is always counted from the price the piece was first planned at, never from an earlier fallback,
/// so it can't creep up from world to world. The run's total limit applies on top, whatever the rule.
/// </summary>
public static class FallbackCeiling
{
    /// <summary>The rules in the order the settings list them.</summary>
    public static readonly string[] Labels = ["Keep the planned price ceiling", "Allow a limited increase", "Allow any price within the run's limit"];

    /// <summary>Gets the most one piece may cost on a fallback world, before tax; null when only the run's limit applies.</summary>
    /// <param name="planned">The price the piece was first planned at, before tax.</param>
    /// <param name="tolerancePercent">The price tolerance every listing gets.</param>
    /// <param name="rule">The fallback rule.</param>
    /// <param name="fallbackPercent">How far above the planned price a fallback may go under <see cref="FallbackRule.Limited"/>.</param>
    /// <returns>The ceiling, or null.</returns>
    public static long? Of(long planned, int tolerancePercent, FallbackRule rule, int fallbackPercent) => rule switch
    {
        FallbackRule.KeepCeiling => MarketRun.Cap(planned, tolerancePercent),

        // Never tighter than the tolerance a planned listing gets.
        FallbackRule.Limited => MarketRun.Cap(planned, Math.Max(Math.Max(0, tolerancePercent), Math.Max(0, fallbackPercent))),
        _ => null,
    };

    /// <summary>
    /// Gets the pieces of a continued run whose price today is above the ceiling they were first authorised with:
    /// the run may not buy them at that price unless the player says so again (Renomaly, 2026-12-15).
    /// </summary>
    /// <param name="today">Each item's price for one today: a market price before tax, or a merchant's price with <c>Market</c> false.</param>
    /// <param name="first">The price for one each item was first authorised at.</param>
    /// <param name="ceilingFor">The fallback ceiling for a first price; null for none.</param>
    /// <returns>The items over their ceiling, with today's price and the ceiling, both as the player pays them.</returns>
    public static IReadOnlyList<(uint ItemId, long Now, long Ceiling)> Over(
        IEnumerable<(uint ItemId, long Price, bool Market)> today,
        IReadOnlyDictionary<uint, long> first,
        Func<long, long?> ceilingFor)
    {
        ArgumentNullException.ThrowIfNull(today);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(ceilingFor);
        var over = new List<(uint, long, long)>();
        foreach (var group in today.GroupBy(t => t.ItemId))
        {
            if (!first.TryGetValue(group.Key, out var was) || was <= 0 || ceilingFor(was) is not { } ceiling)
            {
                continue;
            }

            var most = MarketRun.WithTax(ceiling);
            var now = group.Max(t => t.Market ? MarketRun.WithTax(t.Price) : t.Price);
            if (now > most)
            {
                over.Add((group.Key, now, most));
            }
        }

        return over;
    }
}
