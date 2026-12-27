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

    // Fertilizer makes a crop ready sooner. One that was gone earlier than after this part of its time was removed.
    private const double Ripens = 0.7;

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
    /// <param name="yours">Whether the player says so, and EstateKeeper didn't see it.</param>
    /// <returns>What was written down, or null when nobody knows what grew there.</returns>
    public BedHarvest? Add(Guid home, Planter planter, Bed bed, int crops, int seed, DateTimeOffset now, bool yours = false)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        if (Gardening.Crops.Find(bed.Crop) is not { } crop)
        {
            return null;
        }

        var pot = planter.Kind == PlanterKind.Flowerpot;
        var harvest = Latest.Find(h => h.Home == home && h.Patch == planter.Number && h.Pot == pot && (now - h.At).Duration() <= SameVisit);
        if (harvest is null)
        {
            // One the player writes down later belongs between the others.
            var at = Latest.FindIndex(h => h.At <= now);
            Latest.Insert(at < 0 ? Latest.Count : at, harvest = new() { At = now, Home = home, Patch = planter.Number, Pot = pot });
            Latest.RemoveRange(Math.Min(KeptAtMost, Latest.Count), Math.Max(0, Latest.Count - KeptAtMost));
        }

        BedHarvest each = new() { Bed = bed.Number, At = now, Crop = crop.Id, Beside = bed.Beside, Soil = bed.Soil, Crops = crops, Seed = seed, Yours = yours, PlantedAt = bed.PlantedAt, ReadyAt = bed.ReadyAt };
        harvest.At = harvest.At > now ? harvest.At : now;
        harvest.Each.Add(each);
        harvest.Sum();
        Tally(each, 1);
        return each;
    }

    /// <summary>Gets the last harvest of a bed, or null when none is known.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed's number.</param>
    public BedHarvest? LastOf(Guid home, Planter planter, int bed)
    {
        ArgumentNullException.ThrowIfNull(planter);
        return Latest.Where(h => h.Home == home && h.Patch == planter.Number && h.Pot == (planter.Kind == PlanterKind.Flowerpot)).SelectMany(h => h.Each).Where(e => e.Bed == bed).MaxBy(e => e.At);
    }

    /// <summary>Gets what grew in a bed before and may have been harvested, when nothing is written down about that. Null when nobody knows of such a harvest.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    public BedPast? Missed(Guid home, Planter planter, Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Had is not { } had || Gardening.Crops.Find(had.Crop) is not { } crop || had.GoneAt - had.PlantedAt < crop.Grows * Ripens)
        {
            return null;
        }

        return LastOf(home, planter, bed.Number) is { } last && last.Crop == had.Crop && last.At >= (had.PlantedAt ?? had.GoneAt - SameVisit) ? null : had;
    }

    /// <summary>The player says that a bed gave something else than what's written down.</summary>
    /// <param name="each">What's written down.</param>
    /// <param name="crops">How many crops it gave.</param>
    /// <param name="seed">The crop whose seed it gave, or 0 for none.</param>
    /// <param name="yours">Whether the number is the player's from now on.</param>
    public void Correct(BedHarvest each, int crops, int seed, bool yours = true)
    {
        ArgumentNullException.ThrowIfNull(each);
        Tally(each, -1);
        (each.Crops, each.Seed, each.Yours) = (crops, seed, yours);
        Tally(each, 1);
        HarvestOf(each)?.Sum();
    }

    /// <summary>Takes something out again that the player wrote down.</summary>
    /// <param name="each">What's written down.</param>
    public void Remove(BedHarvest each)
    {
        ArgumentNullException.ThrowIfNull(each);
        Tally(each, -1);
        if (HarvestOf(each) is { } harvest)
        {
            harvest.Each.Remove(each);
            harvest.At = harvest.Each.Select(e => e.At).DefaultIfEmpty(harvest.At).Max();
            harvest.Sum();
            Latest.RemoveAll(h => h.Each.Count == 0);
        }
    }

    private Harvest? HarvestOf(BedHarvest each) => Latest.Find(h => h.Each.Contains(each));

    // Counts one bed in what's kept for good, or takes it out again.
    private void Tally(BedHarvest each, int one)
    {
        var yours = each.Yours ? one : 0;
        var tally = Crops.Find(c => c.Crop == each.Crop);
        if (tally is null)
        {
            Crops.Add(tally = new() { Crop = each.Crop });
        }

        (tally.Beds, tally.Gave, tally.Yours) = (tally.Beds + one, tally.Gave + (one * each.Crops), tally.Yours + yours);
        if (tally.Beds == 0)
        {
            Crops.Remove(tally);
        }

        // Only a crop with one other kind beside it says how often that cross works.
        if (!each.Crosses)
        {
            return;
        }

        var (least, most) = (Math.Min(each.Crop, each.Beside), Math.Max(each.Crop, each.Beside));
        var cross = Crosses.Find(c => c.One == least && c.Other == most && c.Soil == each.Soil);
        if (cross is null)
        {
            Crosses.Add(cross = new() { One = least, Other = most, Soil = each.Soil });
        }

        (cross.Tried, cross.Yours) = (cross.Tried + one, cross.Yours + yours);
        if (each.Seed != 0 && (cross.Gave[each.Seed] = cross.Gave.GetValueOrDefault(each.Seed) + one) == 0)
        {
            cross.Gave.Remove(each.Seed);
        }

        if (cross.Tried == 0)
        {
            Crosses.Remove(cross);
        }
    }

    /// <summary>
    /// Gets how often a cross gives a crop, from 0 to 1. Without any harvests of it that's what other players measured, and
    /// the more the player has of their own the more those count.
    /// </summary>
    public CrossOdds Odds()
    {
        // Others' numbers count like this many crosses of the player's own.
        const double Known = 14;

        // Read now: a harvest may add to them while a plan is worked out beside the game.
        var own = Crosses.GroupBy(c => (c.One, c.Other, c.Soil)).ToDictionary(
            c => c.Key,
            c => (Tried: c.Sum(t => t.Tried), Gave: c.SelectMany(t => t.Gave).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(t => t.Value))));
        return (pair, soil, gives) =>
        {
            var even = CrossOutlook.Even(pair, soil, gives);
            return own.TryGetValue((Math.Min(pair.One, pair.Other), Math.Max(pair.One, pair.Other), soil), out var mine)
                ? ((Known * even) + mine.Gave.GetValueOrDefault(gives)) / (Known + mine.Tried)
                : even;
        };
    }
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

    /// <summary>Gets the number that a growing plan knows it by (<see cref="Planter.Place"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Place => Pot ? -Patch : Patch;

    /// <summary>Gets or sets how many beds were harvested.</summary>
    public int Beds { get; set; }

    /// <summary>Gets or sets how many of each crop it gave (<see cref="Crop.Id"/>).</summary>
    public Dictionary<int, int> Crops { get; set; } = [];

    /// <summary>Gets or sets how many seeds of each crop it gave.</summary>
    public Dictionary<int, int> Seeds { get; set; } = [];

    /// <summary>Gets or sets what each bed gave.</summary>
    public List<BedHarvest> Each { get; set; } = [];

    // Adds up what its beds gave.
    internal void Sum()
    {
        Beds = Each.Count;
        Crops = Each.GroupBy(e => e.Crop).ToDictionary(g => g.Key, g => g.Sum(e => e.Crops));
        Seeds = Each.Where(e => e.Seed != 0).GroupBy(e => e.Seed).ToDictionary(g => g.Key, g => g.Count());
    }
}

/// <summary>What one bed gave. Saved.</summary>
public sealed class BedHarvest
{
    /// <summary>Gets or sets the bed's number.</summary>
    public int Bed { get; set; } = 1;

    /// <summary>Gets or sets when it was harvested.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets when it was planted, or null when nobody knows.</summary>
    public DateTimeOffset? PlantedAt { get; set; }

    /// <summary>Gets or sets when it was ripe, or null when nobody knows.</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the player wrote it down or corrected it themselves (<see cref="GardenCorrections"/>).</summary>
    public bool Yours { get; set; }

    /// <summary>Gets or sets the crop that grew in it.</summary>
    public int Crop { get; set; }

    /// <summary>Gets or sets the crop beside it when it was planted, or 0 when there was none, or more than one.</summary>
    public int Beside { get; set; }

    /// <summary>Gets or sets its soil, or 0 when nobody knows.</summary>
    public uint Soil { get; set; }

    /// <summary>Gets or sets how many crops it gave.</summary>
    public int Crops { get; set; }

    /// <summary>Gets or sets the crop whose seed it gave, or 0 for none.</summary>
    public int Seed { get; set; }

    /// <summary>Gets a value indicating whether it could cross: it had one other crop beside it, and a soil for that.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Crosses => Beside > 0 && Soils.ForCrossing.Any(s => s.Item == Soil);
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

    /// <summary>Gets or sets how many of those beds the player wrote down or corrected themselves.</summary>
    public int Yours { get; set; }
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

    /// <summary>Gets or sets how many of those beds the player wrote down or corrected themselves.</summary>
    public int Yours { get; set; }
}
