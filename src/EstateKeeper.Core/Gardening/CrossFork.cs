using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Gardening;

/// <summary>A way on from the middle of a plan. Saved as a number: never renumber them.</summary>
public enum CrossOnward
{
    /// <summary>It goes on as it is: the same cross is repeated.</summary>
    Same = 0,

    /// <summary>Another pair is crossed for the same seed.</summary>
    Pair = 1,

    /// <summary>It gets to the crop on another route.</summary>
    Route = 2,

    /// <summary>The missing seeds are bought, or the crops themselves.</summary>
    Buy = 3,
}

/// <summary>One of the ways on, with what it would cost and when it would be done. Saved.</summary>
public sealed class CrossOption : CrossChange
{
    /// <summary>Gets or sets what it is.</summary>
    public CrossOnward Kind { get; set; }

    /// <summary>Gets or sets how the plan would go on.</summary>
    public CrossStrategy Strategy { get; set; } = new();

    /// <summary>Gets or sets what it costs from here on.</summary>
    public long Left { get; set; }

    /// <summary>Gets or sets how many of the missing seeds are likely to be bought, or of the crops themselves. With 0 there are likely enough without that cross.</summary>
    public int Buys { get; set; }

    /// <summary>Gets or sets an item it needs that nobody is known to sell, or 0. Then it doesn't work.</summary>
    public uint Lacks { get; set; }
}

/// <summary>
/// The ways on from here, for a plan whose cross keeps failing or that would be better off with another one. A different cross
/// is always the player's choice. Saved.
/// </summary>
public sealed class CrossFork
{
    /// <summary>Gets or sets when it was worked out.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the crop whose seeds are missing.</summary>
    public int Gives { get; set; }

    /// <summary>Gets or sets the one crop of the cross that was to give them.</summary>
    public int One { get; set; }

    /// <summary>Gets or sets the other one.</summary>
    public int Other { get; set; }

    /// <summary>Gets or sets the soil item it was crossed in.</summary>
    public uint Soil { get; set; }

    /// <summary>Gets or sets how many beds could cross so far.</summary>
    public int Tried { get; set; }

    /// <summary>Gets or sets how many of the seeds they gave.</summary>
    public int Got { get; set; }

    /// <summary>Gets or sets in how many harvests.</summary>
    public int Harvests { get; set; }

    /// <summary>Gets or sets a value indicating whether the plan has stopped planting and buying for that cross until the player has chosen. Otherwise it goes on, and this is only a suggestion.</summary>
    public bool Stops { get; set; }

    /// <summary>Gets or sets what has been spent for the plan so far.</summary>
    public long Spent { get; set; }

    /// <summary>Gets or sets the ways on.</summary>
    public List<CrossOption> Ways { get; set; } = [];

    /// <summary>Gets or sets the one to go for, or null when none of them works within what the player allowed.</summary>
    public CrossOnward? Best { get; set; }

    /// <summary>Gets or sets a value indicating whether the player has seen the suggestion and goes on as before.</summary>
    public bool Seen { get; set; }

    /// <summary>The player chose a way on. What they allowed is raised as far as that way needs, and what's planted next is worked out again.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="way">The way.</param>
    /// <param name="now">The time now.</param>
    /// <param name="behind">How much later than expected it goes on, because it has waited for the answer.</param>
    public static void Choose(CrossUse use, CrossOption way, DateTimeOffset now, TimeSpan behind = default)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(way);
        if (use.Fork is not { } fork)
        {
            return;
        }

        if (way.Kind == CrossOnward.Same)
        {
            // Only what comes out from now on counts against it.
            use.Again.RemoveAll(a => a.Gives == fork.Gives);
            use.Again.Add(new() { Gives = fork.Gives, From = now });
        }
        else
        {
            use.Strategy = way.Strategy.Copy();
        }

        CrossLimits.Raise(use, way, behind);
        (use.Fork, use.Asks, use.Early, use.Late) = (null, null, null, null);
        use.Plantings.RemoveAll(p => p.PlantedAt is null);
    }

    /// <summary>Gets a value indicating whether a planting is of the cross that has stopped.</summary>
    /// <param name="planting">The planting.</param>
    internal bool Holds(CrossPlanting planting) =>
        Stops && planting is { Grows: false, PlantedAt: null } && planting.Gives == Gives && planting.Soil == Soil && ((planting.Crop, planting.Beside) == (One, Other) || (planting.Crop, planting.Beside) == (Other, One));
}

/// <summary>A cross that the player chose to repeat although it kept failing. Its earlier harvests no longer count. Saved.</summary>
public sealed class CrossAgain
{
    /// <summary>Gets or sets the crop that's wanted from it.</summary>
    public int Gives { get; set; }

    /// <summary>Gets or sets when the player chose that.</summary>
    public DateTimeOffset From { get; set; }
}

/// <summary>How a cross has done in a plan so far.</summary>
/// <param name="Harvests">How many harvests there were.</param>
/// <param name="Tried">How many beds could cross.</param>
/// <param name="Got">How many of the seeds the plan wants they gave.</param>
/// <param name="Chance">How often a bed gives one by the game's own rule.</param>
public sealed record CrossRecord(int Harvests, int Tried, int Got, double Chance)
{
    /// <summary>One harvest is never reason enough to doubt a cross.</summary>
    public const int LeastHarvests = 2;

    /// <summary>Poorer than this part of all plans, and other ways are worth a look.</summary>
    public const double Poor = 0.05;

    /// <summary>Poorer than this part, and the plan stops spending on it.</summary>
    public const double Failing = 0.01;

    /// <summary>Gets how likely it is to get so few seeds, or fewer, when nothing is wrong.</summary>
    [JsonIgnore]
    public double Tail
    {
        get
        {
            // The binomial distribution, one term after another.
            double term = Math.Pow(1 - Chance, Tried), sum = term;
            for (var n = 1; n <= Got && n <= Tried; n++)
            {
                term *= (Tried - n + 1) * Chance / (n * (1 - Chance));
                sum += term;
            }

            return Math.Min(1, sum);
        }
    }

    /// <summary>Gets a value indicating whether other ways are worth a look.</summary>
    public bool Doubtful => Harvests >= LeastHarvests && Tail <= Poor;

    /// <summary>Gets a value indicating whether the plan stops spending on it.</summary>
    public bool Fails => Harvests >= LeastHarvests && Tail <= Failing;

    /// <summary>Counts how the cross for a crop has done in a plan.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="gives">The crop.</param>
    public static CrossRecord Of(CrossUse use, int gives)
    {
        ArgumentNullException.ThrowIfNull(use);
        if (!use.Strategy.Crosses.TryGetValue(gives, out var rule))
        {
            return new(0, 0, 0, 1);
        }

        var from = use.Again.FindLast(a => a.Gives == gives)?.From ?? DateTimeOffset.MinValue;
        var harvests = CrossSowing.Of(use.Plantings.Where(p => p is { Grows: false, PlantedAt: not null, Adopted: false } && p.Gives == gives && p.Soil == rule.Soil && rule.Crosses(p.Crop, p.Beside) && p.PlantedAt >= from))
            .Where(s => s.HarvestedAt is not null && s.Got is not null && s.Parts.Sum(p => p.Tried) > 0)
            .ToList();

        // The halves of a patch that went in on one visit are one harvest, however many days apart they're ripe.
        return new(harvests.DistinctBy(s => (s.Step, s.Home, s.Patch)).Count(), harvests.Sum(s => s.Parts.Sum(p => p.Tried)), harvests.Sum(s => s.Got ?? 0), CrossOutlook.Even(rule.Pair, rule.Soil, gives));
    }
}
