using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>The one tag a plot card or row shows, in Renomaly's priority order (2026-12-11).</summary>
public enum PlotTagKind
{
    /// <summary>None of the characters can buy it (only shown when the player asks to see such plots).</summary>
    CantBuy,

    /// <summary>The player already has a confirmed entry on it this lottery.</summary>
    EntrySubmitted,

    /// <summary>A favourite on the player's watchlist.</summary>
    DreamPlot,

    /// <summary>Meets an active housing goal, price included.</summary>
    MatchesGoal,

    /// <summary>Clearly less projected competition than comparable open plots.</summary>
    LowCompetition,

    /// <summary>Drawing, or known for, a lot of competition.</summary>
    HighDemand,

    /// <summary>The entry count is stale.</summary>
    OutdatedReport,

    /// <summary>The player checked the plot and crossed one of their must-haves (after Dream plot: the rating wins).</summary>
    MissingMustHave,
}

/// <summary>A plot's tag: what it is, its words, a one-line explanation and its tone.</summary>
public sealed record PlotTag(PlotTagKind Kind, string Text, string Description, OpportunityTone Tone);

/// <summary>Picks the single tag a plot shows. The first that applies wins.</summary>
public static class PlotTags
{
    /// <summary>Gets the tag for an opportunity, or null when nothing applies.</summary>
    /// <param name="o">The opportunity.</param>
    /// <param name="favourite">Whether the plot is a favourite on the watchlist.</param>
    /// <param name="missingMustHave">The first must-have the player crossed on the plot, or null.</param>
    public static PlotTag? Pick(Opportunity o, bool favourite, string? missingMustHave = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        var outlook = o.Outlook;
        if (o.Eligibility.Status == EligibilityStatus.Ineligible)
        {
            return new(PlotTagKind.CantBuy, "Can't buy", o.Eligibility.Reason.Length > 0 ? o.Eligibility.Reason : "None of your characters can buy this plot.", OpportunityTone.Caution);
        }

        if (outlook?.Yours.Submitted > 0)
        {
            return new(PlotTagKind.EntrySubmitted, "Entry submitted", "You already have an active lottery entry.", OpportunityTone.Good);
        }

        if (favourite)
        {
            return new(PlotTagKind.DreamPlot, "Dream plot", "A favourite on your watchlist.", OpportunityTone.Neutral);
        }

        if (missingMustHave is not null)
        {
            return new(PlotTagKind.MissingMustHave, "Missing a must-have", $"You checked this plot and it doesn't have: {missingMustHave}.", OpportunityTone.Caution);
        }

        if (o.Goals.Count > 0 && o.Budget.Fits != false)
        {
            return new(PlotTagKind.MatchesGoal, "Matches your goal", $"Meets your housing goal: {string.Join(", ", o.Goals)}.", OpportunityTone.Neutral);
        }

        if (o.Plot.IsLottery && o.Relative is { } relative && relative <= Opportunities.ClearlyLower && o.ComparedWith >= Opportunities.MinimumComparable)
        {
            return new(PlotTagKind.LowCompetition, "Low competition", "Favourable competition relative to comparable plots.", OpportunityTone.Good);
        }

        if (o.Plot.IsLottery && (o.Indicators.HasFlag(OpportunityIndicators.UnusuallyHigh) || o.Indicators.HasFlag(OpportunityIndicators.SoughtAfter)
            || (o.Relative is { } busy && busy >= Opportunities.ClearlyHigher && o.ComparedWith >= Opportunities.MinimumComparable)))
        {
            return new(PlotTagKind.HighDemand, "High demand", "Attracting significant competition.", OpportunityTone.Caution);
        }

        if (o.Plot.IsLottery && outlook is { Count.EntriesOpen: true, Freshness: CountFreshness.Stale })
        {
            return new(PlotTagKind.OutdatedReport, "Outdated report", "The reported entry count may no longer be representative.", OpportunityTone.Caution);
        }

        return null;
    }
}
