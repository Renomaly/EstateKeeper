namespace EstateKeeper.Core.Gardening;

/// <summary>What a plan would do after it was worked out again. Saved as part of a <see cref="CrossAsked"/>.</summary>
public class CrossChange
{
    /// <summary>Gets or sets what it would cost in all: what has been spent for it and what it still takes.</summary>
    public long Gil { get; set; }

    /// <summary>Gets or sets the price of the dearest seed or soil it would still buy.</summary>
    public long Dearest { get; set; }

    /// <summary>Gets or sets the homes it would grow in.</summary>
    public List<Guid> Homes { get; set; } = [];

    /// <summary>Gets or sets when it would likely be done at the earliest.</summary>
    public DateTimeOffset Early { get; set; }

    /// <summary>Gets or sets when it would likely be done at the latest.</summary>
    public DateTimeOffset DoneBy { get; set; }

    /// <summary>Gets or sets what it would take that's kept for another plan.</summary>
    public List<CrossTake> Takes { get; set; } = [];
}

/// <summary>A change that's put to the player when it goes beyond what they allowed. Saved while it waits for their OK.</summary>
public sealed class CrossAsked : CrossChange
{
    /// <summary>Gets or sets the same without another garden, which takes longer, or null when it grows in its own gardens alone.</summary>
    public CrossChange? Slower { get; set; }
}

/// <summary>Something a plan would take from another one. Saved.</summary>
public sealed class CrossTake
{
    /// <summary>Gets or sets the seed or soil.</summary>
    public uint Item { get; set; }

    /// <summary>Gets or sets how many of them.</summary>
    public int Count { get; set; }

    /// <summary>Gets or sets the crop the other plan is for.</summary>
    public int From { get; set; }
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

    /// <summary>When a plan that keeps growing has to be done.</summary>
    public static readonly DateTimeOffset Never = new(9000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Gets or sets the most it may cost in all, or in a month when it keeps growing.</summary>
    public long Gil { get; set; }

    /// <summary>Gets or sets the most one seed or soil may cost.</summary>
    public long Each { get; set; }

    /// <summary>Gets or sets the homes it may grow in.</summary>
    public List<Guid> Homes { get; set; } = [];

    /// <summary>Gets or sets when it has to be done, or <see cref="Never"/>.</summary>
    public DateTimeOffset DoneBy { get; set; }

    /// <summary>Gets a value indicating whether they've been worked out. Before that there's only the gil, when the player said how much.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Known => DoneBy < DateTimeOffset.MaxValue;

    /// <summary>
    /// Gets the gil a new plan may take until the player says something else: a third more than it's likely to cost. With a
    /// tenth more, every third plan would have to ask, and like this one in ten.
    /// </summary>
    /// <param name="gil">What it's likely to cost.</param>
    public static long Room(long gil)
    {
        // To a half of the second digit, such as 295,000.
        var most = Math.Max(0, gil) * 4 / 3.0;
        var step = Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, most))) - 1)) / 2;
        return step < 1 ? (long)Math.Ceiling(most) : (long)(Math.Ceiling((most / step) - 1e-9) * step);
    }

    /// <summary>Gets the limit that lets a plan spend so much, in a figure one can think in, such as 210,000.</summary>
    /// <param name="gil">What it has to cover.</param>
    public static long Covering(long gil) => Up(gil, 2);

    /// <summary>
    /// Gets the limit once the player has agreed to more gil: a figure one can think in, with at least a fiftieth to spare. What
    /// a plan is likely to cost is never the same twice, and with the limit on the gil it asked again for 12 (DalamudQA on PR 168).
    /// </summary>
    /// <param name="gil">What the player agreed to.</param>
    public static long Agreed(long gil) => Up(gil * 1.02, 2);

    /// <summary>Gets what a new plan may do until the player says something else: a third more gil, and a week more.</summary>
    /// <param name="plan">The plan as the player starts it.</param>
    /// <param name="gil">The gil it may take, when the player said so.</param>
    public static CrossLimits For(CrossChange plan, long? gil = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new() { Gil = gil ?? Room(plan.Gil), Each = Up(plan.Dearest * 1.25, 1), Homes = [.. plan.Homes.Distinct()], DoneBy = plan.DoneBy + Later };
    }

    /// <summary>Gets what a new plan that keeps growing may do until the player says something else: a third more gil than it's likely to take in a month, in the homes they chose.</summary>
    /// <param name="monthly">What it's likely to take in its dearest month.</param>
    /// <param name="dearest">The price of the dearest seed or soil it buys.</param>
    /// <param name="homes">The homes it may grow in.</param>
    /// <param name="gil">The gil it may take in a month, when the player said so.</param>
    public static CrossLimits Keeping(double monthly, long dearest, IEnumerable<Guid> homes, long? gil = null) =>
        new() { Gil = gil ?? Room((long)monthly), Each = Up(dearest * 1.25, 1), Homes = [.. homes], DoneBy = Never };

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
            (CrossAsk.Plan, change.Takes.Count > 0),
            (CrossAsk.Date, change.DoneBy > DoneBy),
        ];
        return [.. all.Where(a => a.Is).Select(a => a.Why)];
    }

    /// <summary>Works a change into a plan: within the limits it simply goes on, and beyond them it waits for the player.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="change">The plan as it would be now.</param>
    /// <returns>Whether it may go on.</returns>
    public static bool Try(CrossUse use, CrossAsked change)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(change);
        use.Asks = use.Limits is not { } limits || limits.Beyond(change).Count == 0 ? null : change;
        return use.Asks is null;
    }

    /// <summary>The player changed the limits: a change that's within them now needn't wait any longer.</summary>
    /// <param name="use">The plan.</param>
    public static void Recheck(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        if (use is { Limits: { } limits, Asks: { } change } && (limits.Beyond(change).Count == 0 || (change.Slower is { } slower && limits.Beyond(slower).Count == 0)))
        {
            use.Asks = null;
        }
    }

    /// <summary>The player agrees to the change that waits. Only what it goes beyond is raised, and gil not much further than it needs (<see cref="Agreed"/>). A later date gets as many days to spare as a new plan, or every crop that's a day late would be asked about again.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="slower">Whether they'd rather have it slower and in its own gardens.</param>
    /// <param name="behind">How much later than expected it goes on, because it has waited for the answer.</param>
    public static void Allow(CrossUse use, bool slower = false, TimeSpan behind = default)
    {
        ArgumentNullException.ThrowIfNull(use);
        if (use.Asks is { } asked)
        {
            Raise(use, slower && asked.Slower is { } without ? without : asked, behind);
        }

        use.Asks = null;
    }

    /// <summary>Raises what a plan may do as far as a change needs it, and not much further.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="change">The change the player agreed to.</param>
    /// <param name="behind">How much later than expected it goes on.</param>
    internal static void Raise(CrossUse use, CrossChange change, TimeSpan behind)
    {
        if (use.Limits is { } limits)
        {
            limits.Gil = change.Gil > limits.Gil ? Agreed(change.Gil) : limits.Gil;
            limits.Each = change.Dearest > limits.Each ? Agreed(change.Dearest) : limits.Each;
            limits.Homes = [.. limits.Homes.Union(change.Homes)];
            limits.DoneBy = change.DoneBy + behind > limits.DoneBy ? change.DoneBy + behind + Later : limits.DoneBy;
        }
    }

    // Rounded up to so many digits, because nobody thinks in 209,347 gil.
    private static long Up(double gil, int digits)
    {
        var step = Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, gil))) + 1 - digits));
        return (long)(Math.Ceiling((gil / step) - 1e-9) * step);
    }
}
