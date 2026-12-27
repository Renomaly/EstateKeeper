namespace EstateKeeper.Core.Gardening;

/// <summary>
/// What has been spent for a plan, or this month for one that keeps growing. What its shopping trips paid is known to the
/// gil. Whatever else it planted or has in the bags, and didn't have at the start, came another way and counts at today's
/// price.
/// </summary>
/// <param name="own">The plan, as it was when the course was made.</param>
/// <param name="offers">What a seed, a soil or a crop costs.</param>
/// <param name="seeds">How many seeds of a crop there are, whoever needs them.</param>
internal sealed class CrossSpending(CrossCourse.Case own, Func<uint, SeedOffer> offers, Func<int, int> seeds)
{
    // The seeds and soils that were planted, apart from the seeds it crossed itself and those that beds still lack.
    private readonly Lazy<Dictionary<uint, int>> planted = new(() => Count(own.Counted.Where(p => !p.Adopted).SelectMany(p => new[]
    {
        (p.Crossed ? 0 : Crops.Find(p.Crop)!.Seed, p.Beds.Count + p.Temporary.Count),
        (p.Soil, p.Beds.Count - p.Alone.Count),
        (Soils.Potting, p.Alone.Count + p.Temporary.Count),
        (TendPlan.Fertilizer, p.Fed.Values.Sum()),
    }).Concat(own.BareOfCounted.Select(i => (i, -1)))));

    // Those that are in the bags for what it was going to plant.
    private readonly Lazy<Dictionary<uint, int>> ready = new(() => Count(own.Takes
        .Where(t => !own.Whole.Crosses.Keys.Any(c => Crops.Find(c)!.Seed == t.Key))
        .Select(t => (t.Key, Math.Min(t.Value, own.Owned.GetValueOrDefault(t.Key))))));

    // What each item comes to by itself, and what's taken of it, while a way is counted.
    private readonly Dictionary<uint, Known> known = [];
    private readonly Dictionary<uint, int> taken = [];
    private long? spent;

    // How many of an item count already, how many are there for the plan, how many it had at the start, how many of those it also
    // grows were bought, and what the trips paid for how many.
    private sealed record Known(int Was, int There, int Had, int Also, int Bought, long Gil, long Price)
    {
        public long With(int takes) => Gil + (Math.Max(0, Math.Max(0, Was + Math.Max(takes, There) - Had) + Also - Bought) * Price);
    }

    /// <summary>Gets the item the plan is for.</summary>
    public uint Wanted => Crops.Find(own.Aim.Target) is { } crop ? own.Aim.Crops ? crop.Item : crop.Seed : 0;

    /// <summary>Gets what has been spent so far. What the player had at the start doesn't count.</summary>
    public long Spent => spent ??= planted.Value.Keys.Union(ready.Value.Keys).Union(extras.Value.Keys).Union(own.Paid.Keys).Sum(i => Of(i).With(0));

    // What was bought although the plan also grows it: seeds to start with, and the last crops.
    private readonly Lazy<Dictionary<uint, int>> extras = new(() => Count(own.Whole.Crosses.Keys
        .Select(c => (Crops.Find(c)!.Seed, Math.Min(StartsOf(own, c), own.Bought(c, seeds(c)))))
        .Append((own.Aim.Crops ? Crops.Find(own.Aim.Target)!.Item : 0, own.Whole.BuysLast - own.Last))));

    /// <summary>Gets how many seeds of a crop it was to buy from the start, with the last ones when it's seeds the player wants.</summary>
    /// <param name="crop">The crop.</param>
    public int StartsOf(int crop) => StartsOf(own, crop);

    /// <summary>Gets what something costs, however it's paid for.</summary>
    /// <param name="item">The item.</param>
    public long Price(uint item) => Of(item).Price;

    /// <summary>Gets what it has cost in all once it also takes this. What's in the bags for it and is no longer needed was spent all the same.</summary>
    /// <param name="more">What it still takes.</param>
    public long With(IEnumerable<(uint Item, int Count)> more)
    {
        taken.Clear();
        foreach (var (item, count) in more)
        {
            taken[item] = taken.GetValueOrDefault(item) + count;
        }

        // Each go at a plan is counted, and only what it takes differs from one to the next.
        var all = Spent;
        foreach (var (item, count) in taken)
        {
            all += item == 0 ? 0 : Of(item).With(count) - Of(item).With(0);
        }

        return all;
    }

    private Known Of(uint item)
    {
        if (!known.TryGetValue(item, out var found))
        {
            var (bought, gil) = own.Paid.GetValueOrDefault(item);
            known[item] = found = new(planted.Value.GetValueOrDefault(item), ready.Value.GetValueOrDefault(item), own.Had.GetValueOrDefault(item), extras.Value.GetValueOrDefault(item), bought, gil, offers(item).Costs ?? 0);
        }

        return found;
    }

    private static int StartsOf(CrossCourse.Case own, int crop) => own.Whole.Starts.GetValueOrDefault(crop) + (crop == own.Aim.Target && !own.Aim.Crops ? own.Whole.BuysLast : 0);

    private static Dictionary<uint, int> Count(IEnumerable<(uint Item, int Count)> items) => items.Where(i => i.Item != 0).GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.Sum(i => i.Count));
}
