namespace EstateKeeper.Core.Gardening;

/// <summary>
/// How a plan fertilises its crops. Up to 24 it's how many times a day: "input how much of a difference it makes if they choose
/// for the plan to fertilise once a day, twice a day etc" (Renomaly, 2026-12-27). Saved as numbers: never renumber them.
/// </summary>
public enum CrossFeeding
{
    /// <summary>Not at all.</summary>
    None = 0,

    /// <summary>Each crop gets a Fish Meal a day. The numbers after it are for more of them (<see cref="FishMeal.Times(int)"/>).</summary>
    Daily = 1,

    /// <summary>Each crop gets one an hour, as often as it takes them.</summary>
    Hourly = 24,

    /// <summary>Each crop gets ten of them right after it's planted, one an hour. That's when they save the most.</summary>
    Start = 100,

    /// <summary>The player leaves it to EstateKeeper: one a day, unless that costs too much for what's grown (<see cref="CrossFed"/>). No plan has this one.</summary>
    Worth = 101,
}

/// <summary>
/// What Fish Meal does for a crop: each one takes a hundredth off the time that's left, once an hour, as FFXIV Gardening
/// measured it. "Ensure you take these calculations into account when doing plans" (Renomaly, 2026-12-27).
/// </summary>
public static class FishMeal
{
    /// <summary>How many a crop gets right after it's planted when a plan fertilises then.</summary>
    public const int AtStart = 10;

    /// <summary>How long after a crop was planted the last of those is still worth going for.</summary>
    public static readonly TimeSpan StartWithin = TimeSpan.FromHours(12);

    // Nobody comes on the minute. A crop that gets one a day takes the next after 20 hours, and one that gets two after ten.
    private const double Early = 20.0 / 24;

    /// <summary>With less than this left, one saves less than a quarter of an hour, and a plan does without.</summary>
    public static readonly TimeSpan LeastLeft = TimeSpan.FromHours(24);

    /// <summary>Gets what the player can choose from: how often a day so that the visits are evenly apart, and ten at the start.</summary>
    public static IReadOnlyList<CrossFeeding> Choices { get; } = [CrossFeeding.None, .. new[] { 1, 2, 3, 4, 6, 8, 12, 24 }.Select(Times), CrossFeeding.Start];

    /// <summary>Gets the choice for so many times a day.</summary>
    /// <param name="times">How many, up to 24.</param>
    public static CrossFeeding Times(int times) => (CrossFeeding)Math.Clamp(times, 0, (int)CrossFeeding.Hourly);

    /// <summary>Gets how many times a day a choice is, or null when it's another one.</summary>
    /// <param name="feeds">The choice.</param>
    public static int? TimesOf(CrossFeeding feeds) => feeds is >= CrossFeeding.None and <= CrossFeeding.Hourly ? (int)feeds : null;

    /// <summary>Gets the choice that comes after another one when the player takes a step up or down, or types a number of their own.</summary>
    /// <param name="from">How many times a day it was.</param>
    /// <param name="to">How many they want.</param>
    public static int Step(int from, int to)
    {
        var all = Choices.Select(TimesOf).OfType<int>().ToList();
        return all.Contains(to) ? to : to > from ? all.Find(t => t > to) : all.FindLast(t => t < to);
    }

    /// <summary>Gets after how many days a crop needs water again.</summary>
    /// <param name="crop">The crop.</param>
    public static int WaterEvery(Crop? crop) => Math.Max(1, (crop?.WiltHours ?? 48) / 24);

    // How long one is from the next.
    private static TimeSpan Apart(CrossFeeding feeds) => feeds == CrossFeeding.Start ? Bed.FertilizerRest : TimeSpan.FromDays(1) / Math.Max(1, TimesOf(feeds) ?? 1);

    /// <summary>Gets how long a crop takes until it's ripe when it's fertilised, and how many Fish Meals that takes.</summary>
    /// <param name="left">How many hours it has left without any.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="next">In how many hours it gets the first one.</param>
    /// <param name="had">How many it had already.</param>
    public static (double Hours, int Meals) Grows(double left, CrossFeeding feeds, double next = 0, int had = 0)
    {
        double passed = 0, apart = Apart(feeds).TotalHours;
        var meals = 0;
        while (feeds != CrossFeeding.None && left - next > LeastLeft.TotalHours && (feeds != CrossFeeding.Start || had + meals < AtStart))
        {
            passed += next;
            left = (left - next) * (1 - Bed.FertilizerShare);
            meals++;
            next = apart;
        }

        return (passed + left, meals);
    }

    /// <summary>Gets when a crop that grows already is likely to be ripe, and how many Fish Meals it's still to get until then.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="now">The time now.</param>
    public static (DateTimeOffset? Ready, int Meals) Left(Bed bed, CrossFeeding feeds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.ReadyAt is not { } ready || ready <= now || (feeds == CrossFeeding.Start && !(now - bed.PlantedAt < StartWithin)))
        {
            return (bed.ReadyAt, 0);
        }

        var next = bed.FertilizedAt + Apart(feeds) is { } again && again > now ? (again - now).TotalHours : 0;
        var (hours, meals) = Grows((ready - now).TotalHours, feeds, next, bed.Fertilized);
        return (meals == 0 ? ready : now + TimeSpan.FromHours(hours), meals);
    }

    /// <summary>Gets whether a crop of a plan gets one now, when the player is there.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="now">The time now.</param>
    public static bool Due(Bed bed, CrossFeeding feeds, DateTimeOffset now) => Next(bed, feeds, now) <= now;

    /// <summary>Gets from when on a crop of a plan takes its next one, or null when it gets none any more.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="now">The time now.</param>
    public static DateTimeOffset? Next(Bed bed, CrossFeeding feeds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bed);
        var rests = feeds == CrossFeeding.Start || Apart(feeds) * Early < Bed.FertilizerRest ? Bed.FertilizerRest : Apart(feeds) * Early;
        var next = bed.FertilizedAt + rests is { } again && again > now ? again : now;
        return bed.Look is BedLook.Well or BedLook.Wilting && bed.ReadyAt - next > LeastLeft
            && (feeds == CrossFeeding.Start ? bed.Fertilized < AtStart && next - bed.PlantedAt < StartWithin : TimesOf(feeds) > 0) ? next : null;
    }
}
