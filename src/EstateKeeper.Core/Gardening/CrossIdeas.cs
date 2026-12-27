namespace EstateKeeper.Core.Gardening;

/// <summary>A seed that crosses to what the player wants, in some of the empty beds.</summary>
/// <param name="Crop">The seed's crop.</param>
/// <param name="Spots">The beds where it does, with the crops beside them.</param>
/// <param name="Sum">What it's likely to be worth in the best soil: what the seeds sell for by their chance, less the seeds and soil to buy.</param>
public sealed record CrossSeed(Crop Crop, IReadOnlyList<CrossSpot> Spots, double Sum)
{
    /// <summary>Gets everything it can give in those beds, in the game's order.</summary>
    public IReadOnlyList<int> Gives { get; } = [.. Spots.SelectMany(s => s.Pair.Gives).Distinct().Order()];

    /// <summary>Gets how many seeds of a crop are likely to come out of all its beds together.</summary>
    /// <param name="gives">The crop.</param>
    /// <param name="soil">The soil item.</param>
    /// <param name="odds">How often a cross gives a crop.</param>
    public double Likely(int gives, uint soil, CrossOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        return Spots.Sum(s => odds(s.Pair, soil, gives));
    }
}

/// <summary>Something the empty beds can give, with every seed that gives it: the one that's worth the most first.</summary>
/// <param name="Gives">What comes out.</param>
/// <param name="Seeds">The seeds to plant for it.</param>
/// <param name="Needed">Whether one of the player's plans still needs its seeds.</param>
public sealed record CrossResult(Crop Gives, IReadOnlyList<CrossSeed> Seeds, bool Needed)
{
    /// <summary>Gets the seed to plant when the player doesn't choose.</summary>
    public CrossSeed Best => Seeds[0];

    /// <summary>Gets everything that can come out with a seed, what's wanted first. Where a pair can give two seeds, both are named.</summary>
    /// <param name="seed">The seed.</param>
    public IReadOnlyList<Crop> With(CrossSeed seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        return [Gives, .. seed.Gives.Where(g => g != Gives.Id).Select(g => Crops.Find(g)!)];
    }
}

/// <summary>
/// What the empty beds of a garden can give beside the crops that already grow there: every seed that crosses with them, and every
/// result (mock-ups 53 and 54, approved by Renomaly, 2026-12-26). The most useful comes first: what a plan still needs, then what's
/// worth the most by its chance, less the seeds and soil it takes.
/// </summary>
public static class CrossIdeas
{
    /// <summary>Gets everything the beds can give.</summary>
    /// <param name="free">The beds to plant, with their patches: empty ones, or some that are harvested first.</param>
    /// <param name="table">Which crops give which.</param>
    /// <param name="odds">How often a cross gives a crop.</param>
    /// <param name="offers">What a seed or soil costs, and how many the player has to spare.</param>
    /// <param name="needed">The crops whose seeds a plan still needs, or null for none.</param>
    /// <param name="owned">Whether only seeds count that the player has.</param>
    public static IReadOnlyList<CrossResult> Of(IReadOnlyCollection<(Planter Planter, Bed Bed)> free, CrossTable table, CrossOdds odds, Func<uint, SeedOffer> offers, IReadOnlySet<int>? needed = null, bool owned = false)
    {
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(odds);
        ArgumentNullException.ThrowIfNull(offers);
        var soil = Soils.Best.Item;
        var gone = free.Select(f => f.Bed).ToHashSet();
        return
        [
            .. from crop in Crops.All
               where !crop.PotOnly && (!owned || offers(crop.Seed).Owned > 0)
               let spots = free.Select(f => CrossBeside.Of(f.Planter, f.Bed, crop.Id, table, gone)).OfType<CrossSpot>().ToList()
               from gives in spots.SelectMany(s => s.Pair.Gives).Distinct()
               let its = spots.Where(s => s.Pair.Gives.Contains(gives)).ToList()
               group new CrossSeed(crop, its, Sum(crop, its)) by gives into seeds
               let result = new CrossResult(Crops.Find(seeds.Key)!, [.. seeds.OrderByDescending(s => s.Sum).ThenBy(s => s.Crop.Id)], needed?.Contains(seeds.Key) == true)
               orderby result.Needed descending, result.Best.Sum descending, result.Gives.Id
               select result,
        ];

        double Sum(Crop crop, List<CrossSpot> its) =>
            its.Sum(s => s.Pair.Gives.Sum(g => odds(s.Pair, soil, g) * (offers(Crops.Find(g)!.Seed).Price ?? 0))) - Costs(crop.Seed, its.Count, offers) - Costs(soil, its.Count, offers);
    }

    /// <summary>Gets what it costs to have enough of something, with what the player has already. What nobody sells counts as nothing.</summary>
    /// <param name="item">The item.</param>
    /// <param name="count">How many it takes.</param>
    /// <param name="offers">What it costs, and how many the player has to spare.</param>
    public static long Costs(uint item, int count, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(offers);
        var offer = offers(item);
        return Math.Max(0, count - offer.Owned) * (offer.Costs ?? 0);
    }

    /// <summary>Gets the results and seeds that a search finds. A result is found by its own name, or by a seed that gives it.</summary>
    /// <param name="results">Everything there is.</param>
    /// <param name="search">What the player typed.</param>
    /// <param name="nameOf">What the game calls a crop.</param>
    public static IReadOnlyList<CrossResult> Find(IReadOnlyList<CrossResult> results, string search, Func<Crop, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(nameOf);
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? results
            : [.. results
                .Select(r => Fits(r.Gives) ? r : r with { Seeds = [.. r.Seeds.Where(s => Fits(s.Crop))] })
                .Where(r => r.Seeds.Count > 0)];

        bool Fits(Crop crop) => Array.TrueForAll(words, w => nameOf(crop).Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }
}
