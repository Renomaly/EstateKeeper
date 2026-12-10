using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Dashboard;

/// <summary>Picks the one plot the Overview suggests: "Is there an opportunity worth looking at?"</summary>
public static class BestOpportunity
{
    /// <summary>
    /// Gets the single best open plot for the player, or null when nothing is worth a look. Only plots taking entries
    /// that the player's characters can buy count, and only when they look good: a favourable opportunity, or good or
    /// fair projected odds. Plots that fit a housing goal come first when the player has one; then reliable
    /// evidence, then the best projected odds, then the cheapest.
    /// </summary>
    public static Opportunity? Pick(IEnumerable<Opportunity> opportunities, bool hasHouseGoal)
    {
        ArgumentNullException.ThrowIfNull(opportunities);
        return opportunities
            .Where(o => o.Open && o.Eligibility.Status != EligibilityStatus.Ineligible)
            .Where(o => o.Tone != OpportunityTone.Caution)
            .Where(o => o.Indicators.HasFlag(OpportunityIndicators.Favourable) || o.Tier is OddsTier.Good or OddsTier.Fair)
            .Where(o => !hasHouseGoal || o.Goals.Count > 0 || o.Relocation is not null)
            .OrderByDescending(o => o.StrongOpportunity)
            .ThenByDescending(o => o.Indicators.HasFlag(OpportunityIndicators.Favourable))
            .ThenByDescending(o => o.RankingChance ?? o.Outlook?.CurrentChance ?? 0)
            .ThenBy(o => o.Plot.Price)
            .FirstOrDefault();
    }
}
