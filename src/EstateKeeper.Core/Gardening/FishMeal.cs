namespace EstateKeeper.Core.Gardening;

/// <summary>How a plan fertilises its crops. Saved as numbers: never renumber them.</summary>
public enum CrossFeeding
{
    /// <summary>Not at all.</summary>
    None = 0,

    /// <summary>Each crop gets a Fish Meal a day, when the player is there anyhow to plant, water or harvest.</summary>
    Daily = 1,

    /// <summary>Each crop gets ten of them right after it's planted, one an hour. That's when they save the most.</summary>
    Start = 2,

    /// <summary>One a day where that's worth its price, and otherwise none. The player leaves it to the plan, so no strategy has this one.</summary>
    Worth = 3,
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

    /// <summary>How long a plan waits before the same crop gets another one: with two visits a day it's one of them, so that its supplies last.</summary>
    public static readonly TimeSpan VisitsApart = TimeSpan.FromHours(20);

    /// <summary>With less than this left, one saves less than a quarter of an hour, and a plan does without.</summary>
    public static readonly TimeSpan LeastLeft = TimeSpan.FromHours(24);

    /// <summary>Gets after how many days a crop needs water again.</summary>
    /// <param name="crop">The crop.</param>
    public static int WaterEvery(Crop? crop) => Math.Max(1, (crop?.WiltHours ?? 48) / 24);

    /// <summary>Gets how long a crop takes until it's ripe when it's fertilised, and how many Fish Meals that takes.</summary>
    /// <param name="left">How many hours it has left without any.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="every">After how many days the player is there again.</param>
    /// <param name="next">In how many hours it gets the first one.</param>
    /// <param name="had">How many it had already.</param>
    public static (double Hours, int Meals) Grows(double left, CrossFeeding feeds, int every, double next = 0, int had = 0)
    {
        double passed = 0;
        var meals = 0;
        while (feeds != CrossFeeding.None && left - next > LeastLeft.TotalHours && (feeds != CrossFeeding.Start || had + meals < AtStart))
        {
            passed += next;
            left = (left - next) * (1 - Bed.FertilizerShare);
            meals++;
            next = feeds == CrossFeeding.Start ? 1 : every * 24;
        }

        return (passed + left, meals);
    }

    /// <summary>Gets when a crop that grows already is likely to be ripe, and how many Fish Meals it's still to get until then.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="every">After how many days the player is there again.</param>
    /// <param name="now">The time now.</param>
    public static (DateTimeOffset? Ready, int Meals) Left(Bed bed, CrossFeeding feeds, int every, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.ReadyAt is not { } ready || ready <= now || (feeds == CrossFeeding.Start && !(now - bed.PlantedAt < StartWithin)))
        {
            return (bed.ReadyAt, 0);
        }

        var rests = feeds == CrossFeeding.Start ? Bed.FertilizerRest : TimeSpan.FromDays(every);
        var next = bed.FertilizedAt + rests is { } again && again > now ? (again - now).TotalHours : 0;
        var (hours, meals) = Grows((ready - now).TotalHours, feeds, every, next, bed.Fertilized);
        return (meals == 0 ? ready : now + TimeSpan.FromHours(hours), meals);
    }

    /// <summary>Gets whether a crop of a plan gets one now, when the player is there.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="now">The time now.</param>
    public static bool Due(Bed bed, CrossFeeding feeds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return bed.Look is BedLook.Well or BedLook.Wilting && bed.TakesFertilizer(now) && bed.ReadyAt - now > LeastLeft && feeds switch
        {
            CrossFeeding.Daily => !(now - bed.FertilizedAt < VisitsApart),
            CrossFeeding.Start => bed.Fertilized < AtStart && now - bed.PlantedAt < StartWithin,
            _ => false,
        };
    }

    /// <summary>Gets after how many days the player is at a garden's patches again, because the first of its crops needs water.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="now">The time now.</param>
    public static int VisitsEvery(Garden garden, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(garden);
        return garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).SelectMany(p => p.Beds).Where(b => b.Growing is not null && b.ReadyAt > now).Select(b => WaterEvery(b.Growing)).DefaultIfEmpty(1).Min();
    }
}
