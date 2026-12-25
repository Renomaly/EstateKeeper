using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Planning;

/// <summary>
/// What sets a plot apart for the player. A plot has every tag that applies: none of them takes another's place (Renomaly,
/// 2026-12-24). That it's right for a goal, who goes for it and that it's a favourite are badges of their own.
/// </summary>
public enum PlotTagKind
{
    /// <summary>None of the characters can enter for it.</summary>
    CantEnter,

    /// <summary>The player already has a confirmed entry on it this lottery.</summary>
    Entered,

    /// <summary>The player checked the plot and crossed one of their must-haves.</summary>
    MissingMustHave,

    /// <summary>Clearly less projected competition than comparable open plots.</summary>
    LowCompetition,

    /// <summary>Drawing, or known for, a lot of competition.</summary>
    HighDemand,
}

/// <summary>A plot's tag.</summary>
/// <param name="Kind">What it's about.</param>
/// <param name="Text">What it says.</param>
public readonly record struct PlotTag(PlotTagKind Kind, StatusText Text);

/// <summary>Finds a plot's tags.</summary>
public static class PlotTags
{
    /// <summary>Gets a plot's tags, those that decide the most first.</summary>
    /// <param name="o">The plot, with what is known about it for the player.</param>
    /// <param name="missingMustHave">The first must-have the player crossed on the plot, or null.</param>
    public static IReadOnlyList<PlotTag> Of(Opportunity o, string? missingMustHave = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        List<PlotTag> tags = [];
        void Add(PlotTagKind kind, StatusText text) => tags.Add(new(kind, text));
        if (o.Eligibility.Status == EligibilityStatus.Ineligible)
        {
            Add(PlotTagKind.CantEnter, o.Eligibility.Text);
        }

        if (o.Outlook?.Yours.Submitted > 0)
        {
            Add(PlotTagKind.Entered, new("Entered", Tone.Pending, "One of your characters entered for it in this lottery."));
        }

        if (missingMustHave is not null)
        {
            Add(PlotTagKind.MissingMustHave, new("Missing a must-have", Tone.Lost, $"You checked this plot and it doesn't have: {missingMustHave}."));
        }

        if (!o.Plot.IsLottery)
        {
            return tags;
        }

        var compared = o.ComparedWith >= Opportunities.MinimumComparable;
        if (compared && o.Relative <= Opportunities.ClearlyLower)
        {
            Add(PlotTagKind.LowCompetition, new("Low competition", Tone.Good, "Fewer entries expected than for other plots of its size and buyers."));
        }
        else if (o.Indicators.HasFlag(OpportunityIndicators.UnusuallyHigh) || o.Indicators.HasFlag(OpportunityIndicators.SoughtAfter) || (compared && o.Relative >= Opportunities.ClearlyHigher))
        {
            Add(PlotTagKind.HighDemand, new("High demand", Tone.Plain, "It gets, or usually gets, more entries than other plots like it."));
        }

        return tags;
    }
}
