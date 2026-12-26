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
/// Which rule counts when there are several: a bed the player wants left alone, then a crossbreeding plan that uses the bed,
/// then the bed's own rule, then its garden's, and Settings last.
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

        // A temporary seed is the plan's own from the first moment to the last.
        if (job is TendJob.Lend or TendJob.Remove)
        {
            return inPlan && bed.Rule != TendRule.LeaveAlone;
        }

        // Looking at a bed changes nothing in it.
        if (job == TendJob.Look)
        {
            return true;
        }

        if (bed.Rule == TendRule.LeaveAlone)
        {
            return false;
        }

        // A plan only works when its beds are watered, harvested and planted. Fertilizer is up to the player.
        if (inPlan)
        {
            return job != TendJob.Fertilize || choices.Fertilize;
        }

        return (bed.Rule ?? garden.Rule ?? TendRule.Everything) switch
        {
            TendRule.LeaveAlone => false,
            TendRule.OnlyWater => job == TendJob.Water,
            TendRule.HarvestOnly => job == TendJob.Harvest,
            TendRule.WaterAndFertilize => job is TendJob.Water or TendJob.Fertilize,
            _ => job switch { TendJob.Water => choices.Water, TendJob.Harvest => choices.Harvest, TendJob.Plant => choices.Plant, _ => choices.Fertilize },
        };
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

    /// <summary>Gets whether a plan may grow at a home: a garden follows Settings, and has everything done there, as long as the player says nothing else.</summary>
    /// <param name="home">The home.</param>
    public static bool Plants(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Garden is { Rule: null or TendRule.Everything } && !Asks(home);
    }
}
