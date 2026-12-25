namespace EstateKeeper.Core.Gardening;

/// <summary>What a plan would do after it was worked out again. Saved while it waits for the player's OK.</summary>
public sealed class CrossChange
{
    /// <summary>Gets or sets what it would cost in all: what has been spent for it and what it still takes.</summary>
    public long Gil { get; set; }

    /// <summary>Gets or sets the price of the dearest seed or soil it would still buy.</summary>
    public long Dearest { get; set; }

    /// <summary>Gets or sets the homes it would grow in.</summary>
    public List<Guid> Homes { get; set; } = [];

    /// <summary>Gets or sets when it would likely be done at the latest.</summary>
    public DateTimeOffset DoneBy { get; set; }

    /// <summary>Gets or sets a value indicating whether it would take something that's kept for another plan.</summary>
    public bool TakesFromPlans { get; set; }
}

/// <summary>Why a plan needs the player's OK.</summary>
public enum CrossAsk
{
    /// <summary>It would cost more than they allowed.</summary>
    Gil,

    /// <summary>It would buy something dearer than they allowed.</summary>
    Dear,

    /// <summary>It would grow in a garden that isn't one of its own.</summary>
    Home,

    /// <summary>It would take what's kept for another plan.</summary>
    Plan,

    /// <summary>It would be done later than they allowed.</summary>
    Date,
}

/// <summary>
/// What a plan may change by itself after a harvest: "it should require confirmation if the revised plan would: Exceed the
/// approved spending limit. Use additional expensive materials. Take over another garden. Consume supplies reserved for
/// another plan. Substantially extend the completion date" (Renomaly, 2026-12-26). A change is always held against what the
/// player allowed and never against the change before it, so that small ones can't add up unnoticed. Saved.
/// </summary>
public sealed class CrossLimits
{
    /// <summary>How much later than expected it may be done, as long as the player says nothing else.</summary>
    public static readonly TimeSpan Later = TimeSpan.FromDays(7);

    /// <summary>Gets or sets the most it may cost in all.</summary>
    public long Gil { get; set; }

    /// <summary>Gets or sets the most one seed or soil may cost.</summary>
    public long Each { get; set; }

    /// <summary>Gets or sets the homes it may grow in.</summary>
    public List<Guid> Homes { get; set; } = [];

    /// <summary>Gets or sets when it has to be done.</summary>
    public DateTimeOffset DoneBy { get; set; }

    /// <summary>Gets what a new plan may do until the player says something else: a tenth more gil, and a week more.</summary>
    /// <param name="plan">The plan as the player starts it.</param>
    public static CrossLimits For(CrossChange plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new() { Gil = Up(plan.Gil * 1.1, 2), Each = Up(plan.Dearest * 1.25, 1), Homes = [.. plan.Homes.Distinct()], DoneBy = plan.DoneBy + Later };
    }

    /// <summary>Gets what the player has to agree to first, or nothing when the plan may simply go on.</summary>
    /// <param name="change">The plan as it would be now.</param>
    public IReadOnlyList<CrossAsk> Beyond(CrossChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        (CrossAsk Why, bool Is)[] all =
        [
            (CrossAsk.Gil, change.Gil > Gil),
            (CrossAsk.Dear, change.Dearest > Each),
            (CrossAsk.Home, change.Homes.Exists(h => !Homes.Contains(h))),
            (CrossAsk.Plan, change.TakesFromPlans),
            (CrossAsk.Date, change.DoneBy > DoneBy),
        ];
        return [.. all.Where(a => a.Is).Select(a => a.Why)];
    }

    /// <summary>Works a change into a plan: within the limits it simply goes on, and beyond them it waits for the player.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="change">The plan as it would be now.</param>
    /// <returns>Whether it may go on.</returns>
    public static bool Try(CrossUse use, CrossChange change)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(change);
        use.Asks = use.Limits is not { } limits || limits.Beyond(change).Count == 0 ? null : change;
        return use.Asks is null;
    }

    /// <summary>The player agrees to the change that waits. Only what it goes beyond is raised, and no further than it needs.</summary>
    /// <param name="use">The plan.</param>
    public static void Allow(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        if (use is { Limits: { } limits, Asks: { } change })
        {
            (limits.Gil, limits.Each) = (Math.Max(limits.Gil, change.Gil), Math.Max(limits.Each, change.Dearest));
            limits.Homes = [.. limits.Homes.Union(change.Homes)];
            limits.DoneBy = change.DoneBy > limits.DoneBy ? change.DoneBy : limits.DoneBy;
        }

        use.Asks = null;
    }

    // Rounded up to so many digits, because nobody thinks in 209,347 gil.
    private static long Up(double gil, int digits)
    {
        var step = Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, gil))) + 1 - digits));
        return (long)(Math.Ceiling((gil / step) - 1e-9) * step);
    }
}
