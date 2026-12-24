using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>
/// The one tag a plot card or row shows, in Renomaly's priority order (2026-12-11). That it's right for a goal and that it's
/// a favourite are badges of their own (2026-12-24).
/// </summary>
public enum PlotTagKind
{
    /// <summary>None of the characters can enter for it (only shown when the player asks to see such plots).</summary>
    CantEnter,

    /// <summary>The player already has a confirmed entry on it this lottery.</summary>
    Entered,

    /// <summary>The player checked the plot and crossed one of their must-haves.</summary>
    MissingMustHave,

    /// <summary>Clearly less projected competition than comparable open plots.</summary>
    LowCompetition,

    /// <summary>Drawing, or known for, a lot of competition.</summary>
    HighDemand,

    /// <summary>The entry count is stale.</summary>
    OutdatedCount,
}

/// <summary>A plot's tag: what it is, its words and a one-line explanation.</summary>
public sealed record PlotTag(PlotTagKind Kind, string Text, string Description);

/// <summary>Picks the single tag a plot shows. The first that applies wins.</summary>
public static class PlotTags
{
    /// <summary>Gets the tag for an opportunity, or null when nothing applies.</summary>
    /// <param name="o">The opportunity.</param>
    /// <param name="missingMustHave">The first must-have the player crossed on the plot, or null.</param>
    public static PlotTag? Pick(Opportunity o, string? missingMustHave = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        var outlook = o.Outlook;
        if (o.Eligibility.Status == EligibilityStatus.Ineligible)
        {
            return new(PlotTagKind.CantEnter, "Can't enter", o.Eligibility.Reason.Length > 0 ? $"{o.Eligibility.Reason}." : "None of your characters can enter for this plot.");
        }

        if (outlook?.Yours.Submitted > 0)
        {
            return new(PlotTagKind.Entered, "Entered", "One of your characters entered for it in this lottery.");
        }

        if (missingMustHave is not null)
        {
            return new(PlotTagKind.MissingMustHave, "Missing a must-have", $"You checked this plot and it doesn't have: {missingMustHave}.");
        }

        if (o.Plot.IsLottery && o.Relative is { } relative && relative <= Opportunities.ClearlyLower && o.ComparedWith >= Opportunities.MinimumComparable)
        {
            return new(PlotTagKind.LowCompetition, "Low competition", "Fewer entries expected than for other plots of its size and buyers.");
        }

        if (o.Plot.IsLottery && (o.Indicators.HasFlag(OpportunityIndicators.UnusuallyHigh) || o.Indicators.HasFlag(OpportunityIndicators.SoughtAfter)
            || (o.Relative is { } busy && busy >= Opportunities.ClearlyHigher && o.ComparedWith >= Opportunities.MinimumComparable)))
        {
            return new(PlotTagKind.HighDemand, "High demand", "It gets, or usually gets, more entries than other plots like it.");
        }

        if (o.Plot.IsLottery && outlook is { Count.EntriesOpen: true, Freshness: CountFreshness.Stale })
        {
            return new(PlotTagKind.OutdatedCount, "Count may be outdated", "Nobody has opened its placard for a while, so more entries may have come in.");
        }

        return null;
    }
}
