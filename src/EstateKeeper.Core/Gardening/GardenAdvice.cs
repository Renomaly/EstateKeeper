using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Gardening;

/// <summary>What the Guide can suggest. A player who doesn't want one has its name saved, so the names stay.</summary>
public enum AdviceKind
{
    /// <summary>Beds of a patch that nothing grows in.</summary>
    Beds,

    /// <summary>Flowerpots that nothing grows in.</summary>
    Pots,

    /// <summary>A yard with room for another patch.</summary>
    Patch,

    /// <summary>Ripe crops that wait for days.</summary>
    Harvest,

    /// <summary>Crops that would be ready sooner with fertiliser.</summary>
    Fertilise,

    /// <summary>A full yard with a patch that could be a larger one.</summary>
    Larger,
}

/// <summary>Everything the suggestions follow from.</summary>
/// <param name="Homes">The player's homes, and those shared with them.</param>
/// <param name="Shares">Their plans, with the beds that are kept for them.</param>
/// <param name="Space">How well their beds were used of late.</param>
/// <param name="Now">The time now.</param>
public sealed record AdviceFacts(IReadOnlyCollection<Estate> Homes, CrossShares Shares, GardenSpace Space, DateTimeOffset Now)
{
    /// <summary>Gets whether a plan may grow at a home.</summary>
    public Func<Estate, bool> Plants { get; init; } = _ => true;

    /// <summary>Gets the free patches at a home that a plan could use as well, if it may grow there.</summary>
    public Func<CrossUse, Guid, IReadOnlyList<CrossPatch>> PatchesAt { get; init; } = (_, _) => [];

    /// <summary>Gets how large a house is, or null for a room or when nobody knows.</summary>
    public Func<Estate, PlotSize?> SizeOf { get; init; } = _ => null;

    /// <summary>Gets what a deluxe patch costs, or null when nobody sells one right now.</summary>
    public long? PatchGil { get; init; }

    /// <summary>Gets a value indicating whether the player has a deluxe patch that isn't placed, or has one on a shopping list.</summary>
    public bool PatchComes { get; init; }

    /// <summary>Gets whether the player has a deluxe patch in their bags that they could place at a home.</summary>
    public Func<Estate, bool> PatchFor { get; init; } = _ => false;

    /// <summary>Gets what one Fish Meal costs at a merchant, or null when nobody knows.</summary>
    public long? MealGil { get; init; }

    /// <summary>Gets a value indicating whether automatic gardening is on and leaves fertilising out.</summary>
    public bool SkipsFertiliser { get; init; }

    /// <summary>Gets a value indicating whether the player is reminded when a crop is ready.</summary>
    public bool RemindsOfHarvest { get; init; }
}

/// <summary>One thing the player could change to get more from their gardens (the Guide Renomaly approved, 2026-12-26).</summary>
/// <param name="Kind">What it's about.</param>
/// <param name="Home">The home it's about.</param>
public sealed record GardenAdvice(AdviceKind Kind, Estate Home)
{
    /// <summary>Gets what it's remembered by when the player doesn't want it.</summary>
    public string Key => $"{Kind}-{Home.Id:N}";

    /// <summary>Gets how many beds, flowerpots or crops it's about.</summary>
    public int Count { get; init; }

    /// <summary>Gets for how many days they've been empty.</summary>
    public int Days { get; init; }

    /// <summary>Gets a value indicating whether nothing at all grows in the garden.</summary>
    public bool Whole { get; init; }

    /// <summary>Gets the plan it helps, or null when it's good for any crop.</summary>
    public CrossUse? Use { get; init; }

    /// <summary>Gets the patches that plan would also have.</summary>
    public IReadOnlyList<CrossPatch> Patches { get; init; } = [];

    /// <summary>Gets what the plan gains, once that has been worked out.</summary>
    public CrossGain? Gain { get; init; }

    /// <summary>Gets how large the house is, and how many patches it has and has room for.</summary>
    public (PlotSize Size, int Has, int Room) Yard { get; init; }

    /// <summary>Gets the patch that a larger one takes the place of, or null.</summary>
    public Planter? Old { get; init; }

    /// <summary>Gets how long until the last crop in that one is ready, or null when nobody knows. With nothing in it that's no time at all.</summary>
    public TimeSpan? Free { get; init; }

    /// <summary>Gets a value indicating whether the player has the larger patch already, so that it only has to be placed.</summary>
    public bool Here { get; init; }

    /// <summary>Gets how long ripe crops waited on average.</summary>
    public TimeSpan Waited { get; init; }

    /// <summary>Gets the crop that gains the most, and how many hours sooner it's ready.</summary>
    public (Crop Crop, double Hours)? Sooner { get; init; }

    /// <summary>Gets what it costs, in all or a day, or null when that isn't known or there's nothing to pay.</summary>
    public long? Gil { get; init; }

    /// <summary>Gets how many more crops a month it's worth at a guess. It's only there to put the most helpful first.</summary>
    public double More { get; init; }
}

/// <summary>Finds what the player could do better in their gardens.</summary>
public static class GardenAdvices
{
    /// <summary>Beds that have been empty for less than this are none the player forgot, while the others beside them are in use.</summary>
    public static readonly TimeSpan EmptyFor = TimeSpan.FromDays(2);

    /// <summary>A plan has to be done this much sooner, in days, for something to be worth suggesting.</summary>
    public const double LeastDays = 1;

    /// <summary>One that keeps growing has to give this many more a week.</summary>
    public const double LeastWeekly = 0.1;

    /// <summary>How many crops a bed gives in a month. Most take five days or more.</summary>
    private const double AMonth = 4;

    /// <summary>Ripe crops wait half a day on average for anyone. It's worth a word from here on.</summary>
    public static readonly TimeSpan WaitsLong = TimeSpan.FromHours(24);

    /// <summary>From fewer harvests than this nothing follows.</summary>
    public const int LeastHarvests = 3;

    // Without a plan that gains by it, a patch isn't replaced for fewer more beds than this.
    private const int LeastBeds = 4;

    // More beds are no help to someone who leaves theirs empty.
    private const double UsesThem = 0.6;

    /// <summary>Gets what there is to suggest. What it's worth to a plan still has to be worked out (<see cref="Weigh"/>).</summary>
    /// <param name="facts">What it follows from.</param>
    public static IReadOnlyList<GardenAdvice> Find(AdviceFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        List<GardenAdvice> all = [];
        foreach (var home in facts.Homes)
        {
            all.AddRange(Empty(facts, home));
            if ((RoomFor(facts, home) ?? LargerFor(facts, home)) is { } patch)
            {
                all.Add(patch);
            }

            if (Waiting(facts, home) is { } harvest)
            {
                all.Add(harvest);
            }
        }

        if (Unfertilised(facts) is { } meals)
        {
            all.Add(meals);
        }

        return all;
    }

    /// <summary>
    /// Works out what each suggestion is worth, and puts the most helpful first. One that a plan doesn't gain anything by is
    /// either good for another crop, or it's left out. This takes a while and reads nothing that the game may change meanwhile.
    /// </summary>
    /// <param name="all">What was found.</param>
    /// <param name="gainOf">What a plan gains by more patches, or null when nobody can tell.</param>
    /// <param name="share">How much of the time something grows in the player's beds, from 0 to 1.</param>
    public static IReadOnlyList<GardenAdvice> Weigh(IReadOnlyList<GardenAdvice> all, Func<CrossUse, IReadOnlyList<CrossPatch>, CrossGain?> gainOf, double share)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(gainOf);
        List<GardenAdvice> weighed = [];
        foreach (var one in all)
        {
            var advice = one.Use is not { } use ? one
                : gainOf(use, one.Patches) is { } gain && (use.Keeps ? gain.Weekly >= LeastWeekly : gain.Days >= LeastDays) && Pays(one, gain) ? one with { Gain = gain }
                : one with { Use = null };
            if (advice.Kind is not (AdviceKind.Patch or AdviceKind.Larger) || advice.Here || advice.Gain is not null || (share >= UsesThem && !all.Any(a => a.Kind == AdviceKind.Beds) && (advice.Kind == AdviceKind.Patch || advice.Count >= LeastBeds)))
            {
                weighed.Add(advice);
            }
        }

        // One more yard is enough to think about at a time: the one that helps the most.
        var yards = weighed.Where(a => a.Kind is AdviceKind.Patch or AdviceKind.Larger).OrderByDescending(Worth).Skip(1).ToHashSet();
        return [.. weighed.Where(a => !yards.Contains(a)).OrderByDescending(a => a.Gain is not null).ThenByDescending(Worth)];
    }

    // A larger patch replaces one that was paid for. What the plan gains has to be worth half of its price, as later plans have it too.
    private static bool Pays(GardenAdvice advice, CrossGain gain) =>
        advice.Kind != AdviceKind.Larger || advice.Here || (advice.Use!.Keeps ? gain.Weekly >= 2 * LeastWeekly : gain.Days * advice.Use.DayWorth >= (advice.Gil ?? 0) / 2.0);

    private static double Worth(GardenAdvice advice) => advice.Gain is { } gain ? advice.Use!.Keeps ? gain.Weekly * 10 : gain.Days : advice.More;

    // The first plan that could use another garden, or null.
    private static CrossUse? PlanFor(AdviceFacts facts, Estate home, bool there) =>
        facts.Shares.Plans.Select(p => p.Use).FirstOrDefault(u => u is { DoneAt: null, Rests: false, Asks: null, Limits: { Known: true } limits } && u.Fork?.Stops != true && (!there || !limits.Homes.Contains(home.Id)));

    // Beds and flowerpots where nothing grows, and nothing is going to.
    private static IEnumerable<GardenAdvice> Empty(AdviceFacts facts, Estate home)
    {
        if (home.Garden is not { } garden || !facts.Plants(home))
        {
            yield break;
        }

        // With most of them empty there's no need to wait: whoever opens the Guide then wants to start, or has only just
        // begun (DalamudQA on PR 165: one of eight beds was planted, and it had nothing to suggest for the seven others).
        var bare = garden.Planters.GroupBy(p => p.Kind == PlanterKind.Flowerpot).Where(g => g.SelectMany(p => p.Beds).ToList() is var beds && 2 * beds.Count(b => b.Look == BedLook.Empty) > beds.Count).Select(g => g.Key).ToHashSet();
        var free = (from planter in garden.Planters
                    where facts.Shares.Queue(home.Id, planter.Place).Count == 0
                    from bed in planter.Beds
                    where bed.Look == BedLook.Empty && (facts.Now - bed.EmptySince >= EmptyFor || bare.Contains(planter.Kind == PlanterKind.Flowerpot)) && garden.NextIn(bed).Crop is null
                    select (Pot: planter.Kind == PlanterKind.Flowerpot, Days: (int)(facts.Now - (bed.EmptySince ?? facts.Now)).TotalDays)).ToList();
        var whole = garden.Planters.TrueForAll(p => p.Beds.TrueForAll(b => b.Look == BedLook.Empty));
        foreach (var kind in free.GroupBy(b => b.Pot).OrderBy(g => g.Key))
        {
            GardenAdvice advice = new(kind.Key ? AdviceKind.Pots : AdviceKind.Beds, home) { Count = kind.Count(), Days = kind.Min(b => b.Days), Whole = whole, More = kind.Count() * AMonth };
            yield return !kind.Key && PlanFor(facts, home, there: true) is { } use && facts.PatchesAt(use, home.Id) is { Count: > 0 } patches ? advice with { Use = use, Patches = patches } : advice;
        }
    }

    // A yard with room for another patch. Whoever shares a home doesn't furnish it.
    private static GardenAdvice? RoomFor(AdviceFacts facts, Estate home)
    {
        if (facts.PatchComes || home is not { Kind: EstateKind.PersonalHouse, Shared: false, NotListedSince: null, Garden: { YardSeenAt: not null } garden } || facts.SizeOf(home) is not { } size)
        {
            return null;
        }

        var (has, room) = (garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot), PatchesIn(size));
        if (has >= room || garden.Stored.Count > 0)
        {
            return null;
        }

        // Its number is one that no other patch there has.
        CrossPatch patch = new(home, PlanterKind.Deluxe, garden.Planters.Select(p => p.Number).DefaultIfEmpty(0).Max() + 1);
        var beds = Garden.BedsIn(PlanterKind.Deluxe);
        return new(AdviceKind.Patch, home) { Count = beds, Yard = (size, has, room), Gil = facts.PatchGil, Use = PlanFor(facts, home, there: false), Patches = [patch], More = beds * AMonth };
    }

    /// <summary>
    /// Gets the suggestion to have a larger patch in the place of the smallest one, or null. That's for a yard that's full: a house
    /// has room for a number of patches, whatever their size ("Build it as drawn", Renomaly, 2026-12-27).
    /// </summary>
    /// <param name="facts">What it follows from.</param>
    /// <param name="home">The home.</param>
    public static GardenAdvice? LargerFor(AdviceFacts facts, Estate home)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(home);
        if (home is not { Kind: EstateKind.PersonalHouse, Shared: false, NotListedSince: null, Garden: { YardSeenAt: not null } garden } || facts.SizeOf(home) is not { } size
            || garden.Stored.Exists(p => p.Kind == PlanterKind.Deluxe) || garden.Planters.Where(p => p.Kind is PlanterKind.Round or PlanterKind.Oblong).MinBy(p => p.Beds.Count) is not { } small)
        {
            return null;
        }

        var (has, room, here) = (garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot), PatchesIn(size), facts.PatchFor(home));
        if (has < room || (facts.PatchComes && !here))
        {
            return null;
        }

        // The best day is the one of the harvest. In the storeroom crops don't grow.
        var free = small.Beds.TrueForAll(b => b.Look is BedLook.Empty or BedLook.Dead) ? TimeSpan.Zero
            : small.Beds.Exists(b => b.Look is not (BedLook.Empty or BedLook.Dead) && b.ReadyAt is null) ? default(TimeSpan?)
            : small.Beds.Max(b => b.ReadyAt) - facts.Now;
        var beds = Garden.BedsIn(PlanterKind.Deluxe) - Garden.BedsIn(small.Kind);
        CrossPatch patch = new(home, PlanterKind.Deluxe, garden.Planters.Select(p => p.Number).Max() + 1, free > TimeSpan.Zero ? facts.Now + free : null) { Instead = small.Place };
        return new(AdviceKind.Larger, home)
        {
            Count = beds,
            Yard = (size, has, room),
            Old = small,
            Free = free < TimeSpan.Zero ? TimeSpan.Zero : free,
            Here = here,
            Gil = here ? null : facts.PatchGil,
            Use = PlanFor(facts, home, there: false) is { Limits.Homes: { } homes } use && homes.Contains(home.Id) ? use : null,
            Patches = [patch],
            More = beds * AMonth,
        };
    }

    // Ripe crops that wait, while no reminder says so.
    private static GardenAdvice? Waiting(AdviceFacts facts, Estate home) =>
        facts.Space.Homes.FirstOrDefault(h => h.Home == home) is { } space && space.Harvests >= LeastHarvests && space.Wait >= WaitsLong
            && (!facts.RemindsOfHarvest || home.Garden!.NoReminders) && Math.Round(Monthly(space, facts)) is >= 1 and var more
            ? new(AdviceKind.Harvest, home) { Waited = space.Wait, Count = space.Waits, More = more } : null;

    private static double Monthly(HomeSpace space, AdviceFacts facts) => space.More * GardenSpace.DaysAtMost / Math.Max(GardenSpace.DaysAtLeast, facts.Space.Days);

    // Crops that automatic gardening leaves without fertiliser. The garden with the most of them stands for all.
    private static GardenAdvice? Unfertilised(AdviceFacts facts)
    {
        if (!facts.SkipsFertiliser)
        {
            return null;
        }

        var crops = (from home in facts.Homes
                     where home.Garden is { } garden && (garden.Rule ?? TendRule.Everything) is TendRule.Everything or TendRule.WaterAndFertilize && facts.Plants(home)
                     from bed in home.Garden!.Planters.SelectMany(p => p.Beds)
                     where bed is { Growing: not null, Look: BedLook.Well or BedLook.Wilting } && bed.ReadyAt - facts.Now > FishMeal.LeastLeft
                     select (Home: home, Crop: bed.Growing!)).ToList();
        if (crops.Count == 0)
        {
            return null;
        }

        var best = crops.Select(c => c.Crop).Distinct().Select(c => (Crop: c, Hours: SoonerBy(c, CrossFeeding.Daily))).MaxBy(c => c.Hours);
        return new(AdviceKind.Fertilise, crops.GroupBy(c => c.Home).MaxBy(g => g.Count())!.Key)
        {
            Count = crops.Count,
            Sooner = best,
            Gil = facts.MealGil * crops.Count,
            More = crops.Sum(c => SoonerBy(c.Crop, CrossFeeding.Daily) / c.Crop.GrowHours * 30 * 24 / c.Crop.GrowHours),
        };
    }

    /// <summary>Gets how many hours sooner a crop is ready when it's fertilised from the day it's planted.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="feeds">How it's fertilised.</param>
    public static double SoonerBy(Crop crop, CrossFeeding feeds)
    {
        ArgumentNullException.ThrowIfNull(crop);
        return crop.GrowHours - FishMeal.Grows(crop.GrowHours, feeds).Hours;
    }

    /// <summary>Gets how many garden patches a yard has room for.</summary>
    /// <param name="size">How large the house is.</param>
    public static int PatchesIn(PlotSize size) => size switch { PlotSize.Small => 1, PlotSize.Medium => 2, _ => 3 };
}
