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
}
