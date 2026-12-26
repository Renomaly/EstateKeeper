using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What automatic gardening does with one bed, or with one garden. Saved as numbers: never renumber them.</summary>
public enum TendRule
{
    /// <summary>All that the player lets it do in general.</summary>
    Everything = 0,

    /// <summary>It's watered, and nothing else.</summary>
    OnlyWater = 1,

    /// <summary>It's watered and fertilized, and nothing else.</summary>
    WaterAndFertilize = 2,

    /// <summary>Nothing is done there.</summary>
    LeaveAlone = 3,

    /// <summary>It's harvested, and nothing else.</summary>
    HarvestOnly = 4,
}

/// <summary>
/// Which rule counts when there are several: Settings and a bed the player wants left alone first, then a crossbreeding plan
/// that uses the bed, then the bed's own rule, and its garden's last. What EstateKeeper may not do stays the player's task
/// (<see cref="Left"/>).
/// </summary>
public static class TendRules
{
    /// <summary>Gets the rules in the order they're offered.</summary>
    public static IReadOnlyList<TendRule> All { get; } = [TendRule.Everything, TendRule.OnlyWater, TendRule.WaterAndFertilize, TendRule.HarvestOnly, TendRule.LeaveAlone];

    /// <summary>Gets what a rule is called.</summary>
    /// <param name="rule">The rule.</param>
    public static string NameOf(TendRule rule) => rule switch
    {
        TendRule.OnlyWater => "Water only",
        TendRule.WaterAndFertilize => "Water and fertilise",
        TendRule.HarvestOnly => "Harvest only",
        TendRule.LeaveAlone => "Exclude from automation",
        _ => "Everything",
    };

    /// <summary>Gets whether a job may be done at a bed.</summary>
    /// <param name="job">The job.</param>
    /// <param name="garden">The garden.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="inPlan">Whether a crossbreeding plan uses the bed.</param>
    /// <param name="choices">What the player allows in general.</param>
    public static bool Allow(TendJob job, Garden garden, Bed bed, bool inPlan, TendChoices choices)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(choices);

        // Looking at a bed changes nothing in it.
        if (job == TendJob.Look)
        {
            return true;
        }

        // Whether a crop is really dead is for the player to see.
        if (job == TendJob.Clear)
        {
            return choices.Self;
        }

        // A temporary seed is the plan's own, and part of planting its bed.
        if (job is TendJob.Lend or TendJob.Remove && !inPlan)
        {
            return false;
        }

        var chosen = job switch { TendJob.Water => choices.Water, TendJob.Harvest => choices.Harvest, TendJob.Fertilize => choices.Fertilize, _ => choices.Plant };
        if (choices.Self)
        {
            return chosen || (job == TendJob.Fertilize && inPlan);
        }

        // A bed's own rule can go further than Settings: the player said it for that bed alone. Its plan needs more than that.
        var rule = bed.Rule == TendRule.LeaveAlone ? TendRule.LeaveAlone : (inPlan ? null : bed.Rule) ?? garden.Rule ?? TendRule.Everything;
        return rule switch
        {
            TendRule.LeaveAlone => false,
            TendRule.OnlyWater => job == TendJob.Water,
            TendRule.HarvestOnly => job == TendJob.Harvest,
            TendRule.WaterAndFertilize => job is TendJob.Water or TendJob.Fertilize,
            _ => chosen,
        };
    }

    /// <summary>
    /// Gets what's left for the player when EstateKeeper does the rest: "an action you switched off, such as planting, stays
    /// your task" (the specification Renomaly approved, 2026-12-26).
    /// </summary>
    /// <param name="all">What there is to do when the player does everything.</param>
    /// <param name="own">What EstateKeeper does of it.</param>
    public static IReadOnlyList<TendStep> Left(IReadOnlyList<TendStep> all, IReadOnlyList<TendStep> own)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(own);
        var done = own.Select(s => (s.Bed, s.Job)).ToHashSet();
        return [.. all.Where(s => !done.Contains((s.Bed, s.Job)))];
    }

    /// <summary>
    /// Gets whether the player is still to say what may be done at a home. Others may have planted in a garden that's shared
    /// or a Free Company's, so nothing is done there before that.
    /// </summary>
    /// <param name="home">The home.</param>
    public static bool Asks(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Garden is { Rule: null } && (home.Shared || home.Kind == EstateKind.FreeCompanyHouse);
    }

    /// <summary>
    /// Gets whether a new plan may grow at a home. A garden follows Settings, and has everything done there, as long as the
    /// player says nothing else. Players who garden themselves say with the plan where it may grow.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="byHand">Whether the player gardens themselves.</param>
    public static bool Plants(Estate home, bool byHand)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Garden is { } garden && (byHand || (garden.Rule is null or TendRule.Everything && !Asks(home)));
    }
}
