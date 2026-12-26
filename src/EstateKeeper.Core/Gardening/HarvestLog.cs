namespace EstateKeeper.Core.Gardening;

/// <summary>
/// What the player's gardens gave, from the first harvest EstateKeeper sees. Every crop and every cross is counted for
/// good, and the latest harvests are kept one by one. Saved.
/// </summary>
public sealed class HarvestLog
{
    /// <summary>How many of the latest harvests are kept one by one.</summary>
    public const int KeptAtMost = 200;

    /// <summary>How soon after another a harvest of the same patch counts as the same one: its beds are harvested one by one.</summary>
    public static readonly TimeSpan SameVisit = TimeSpan.FromHours(1);

    /// <summary>Gets or sets the latest harvests, newest first.</summary>
    public List<Harvest> Latest { get; set; } = [];

    /// <summary>Gets or sets what each crop gave in all.</summary>
    public List<CropTally> Crops { get; set; } = [];

    /// <summary>Gets or sets what each cross gave in all.</summary>
    public List<CrossTally> Crosses { get; set; } = [];

    /// <summary>Writes down one bed.</summary>
    /// <param name="home">The home it's at.</param>
    /// <param name="planter">Its patch or flowerpot, as it was before the harvest.</param>
    /// <param name="bed">The bed, as it was before the harvest.</param>
    /// <param name="crops">How many crops it gave.</param>
    /// <param name="seed">The crop whose seed it gave, or 0 for none.</param>
    /// <param name="now">When it was harvested.</param>
    public void Add(Guid home, Planter planter, Bed bed, int crops, int seed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        if (Gardening.Crops.Find(bed.Crop) is not { } crop)
        {
            return;
        }

        var harvest = Latest.Find(h => h.Home == home && h.Patch == planter.Number && h.Pot == (planter.Kind == PlanterKind.Flowerpot) && now - h.At <= SameVisit);
        if (harvest is null)
        {
            harvest = new() { Home = home, Patch = planter.Number, Pot = planter.Kind == PlanterKind.Flowerpot };
            Latest.Insert(0, harvest);
            Latest.RemoveRange(Math.Min(KeptAtMost, Latest.Count), Math.Max(0, Latest.Count - KeptAtMost));
        }

        harvest.At = now;
        harvest.Beds++;
        Count(harvest.Crops, crop.Id, crops);
        var tally = Crops.Find(c => c.Crop == crop.Id);
        if (tally is null)
        {
            Crops.Add(tally = new() { Crop = crop.Id });
        }

        (tally.Beds, tally.Gave) = (tally.Beds + 1, tally.Gave + crops);
        if (seed != 0)
        {
            Count(harvest.Seeds, seed, 1);
        }

        // Only a crop with one other kind beside it says how often that cross works.
        if (bed.Beside is not (> 0 and var other) || Soils.ForCrossing.All(s => s.Item != bed.Soil))
        {
            return;
        }

        var (one, two) = (Math.Min(crop.Id, other), Math.Max(crop.Id, other));
        var cross = Crosses.Find(c => c.One == one && c.Other == two && c.Soil == bed.Soil);
        if (cross is null)
        {
            Crosses.Add(cross = new() { One = one, Other = two, Soil = bed.Soil });
        }

        cross.Tried++;
        if (seed != 0)
        {
            Count(cross.Gave, seed, 1);
        }
    }

    /// <summary>
    /// Gets how often a cross gives a crop, from 0 to 1. Without any harvests of it that's what other players measured, and
    /// the more the player has of their own the more those count.
    /// </summary>
    /// <param name="soil">The soil it's planted in.</param>
    public Func<CrossPair, int, double> Chance(Soil soil)
    {
        ArgumentNullException.ThrowIfNull(soil);

        // Others' numbers count like this many crosses of the player's own.
        const double Known = 14;
        var even = CrossOutlook.Even(soil);

        // Read now: a harvest may add to them while a plan is worked out beside the game.
        var own = Crosses.Where(c => c.Soil == soil.Item).GroupBy(c => (c.One, c.Other)).ToDictionary(
            c => c.Key,
            c => (Tried: c.Sum(t => t.Tried), Gave: c.SelectMany(t => t.Gave).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(t => t.Value))));
        return (pair, gives) => own.TryGetValue((Math.Min(pair.One, pair.Other), Math.Max(pair.One, pair.Other)), out var mine)
            ? ((Known * even(pair, gives)) + mine.Gave.GetValueOrDefault(gives)) / (Known + mine.Tried)
            : even(pair, gives);
    }

    private static void Count(Dictionary<int, int> counts, int what, int more) => counts[what] = counts.GetValueOrDefault(what) + more;
}

/// <summary>One harvest of a patch or a flowerpot. Saved.</summary>
public sealed class Harvest
{
    /// <summary>Gets or sets when its last bed was harvested.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the home.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the number of the patch or flowerpot there.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether it was a flowerpot.</summary>
    public bool Pot { get; set; }

    /// <summary>Gets or sets how many beds were harvested.</summary>
    public int Beds { get; set; }

    /// <summary>Gets or sets how many of each crop it gave (<see cref="Crop.Id"/>).</summary>
    public Dictionary<int, int> Crops { get; set; } = [];

    /// <summary>Gets or sets how many seeds of each crop it gave.</summary>
    public Dictionary<int, int> Seeds { get; set; } = [];
}

/// <summary>What one crop gave in all. Saved.</summary>
public sealed class CropTally
{
    /// <summary>Gets or sets the crop (<see cref="Gardening.Crop.Id"/>).</summary>
    public int Crop { get; set; }

    /// <summary>Gets or sets how many beds of it were harvested.</summary>
    public int Beds { get; set; }

    /// <summary>Gets or sets how many crops they gave.</summary>
    public int Gave { get; set; }
}

/// <summary>What one cross gave in all, in one soil. Saved.</summary>
public sealed class CrossTally
{
    /// <summary>Gets or sets the crop with the lower number.</summary>
    public int One { get; set; }

    /// <summary>Gets or sets the crop with the higher number.</summary>
    public int Other { get; set; }

    /// <summary>Gets or sets the soil item.</summary>
    public uint Soil { get; set; }

    /// <summary>Gets or sets how many beds could cross.</summary>
    public int Tried { get; set; }

    /// <summary>Gets or sets how many seeds of each crop they gave.</summary>
    public Dictionary<int, int> Gave { get; set; } = [];
}
