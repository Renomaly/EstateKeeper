using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Gardening;

/// <summary>One day of what the player is about to plant, such as "28 Dec: Old World Figs are ready first".</summary>
/// <param name="When">The day.</param>
/// <param name="What">What happens.</param>
/// <param name="More">What that means.</param>
public sealed record CrossDay(string When, string What, string More);

/// <summary>
/// A cross the player is about to choose for some beds: which seed, for what, in which soil, and whether each crop is planted again
/// once it's ready (mock-up 54, approved by Renomaly, 2026-12-26).
/// </summary>
/// <param name="Seed">The seed, with the beds where it crosses.</param>
/// <param name="Gives">The crop whose seeds it's for.</param>
/// <param name="Soil">The soil item.</param>
/// <param name="Again">Whether each crop is planted again when it's ready.</param>
public sealed record CrossChosen(CrossSeed Seed, Crop Gives, uint Soil, bool Again)
{
    /// <summary>Gets the beds beside them whose crops cross the same way when they're planted again. What someone else planted is theirs.</summary>
    public IReadOnlyList<(Planter Planter, Bed Bed)> Partners { get; } =
    [
        .. from patch in Seed.Spots.GroupBy(s => s.Planter)
           let own = patch.Select(s => s.Bed).ToHashSet()
           let near = patch.SelectMany(s => Garden.Beside(s.Planter.Kind, s.Bed.Number)).ToHashSet()
           from bed in patch.Key.Beds
           where near.Contains(bed.Number) && !own.Contains(bed) && CrossBeside.Lives(bed) && !bed.ByOthers && patch.Any(s => s.Partner == bed.Crop)
           select (patch.Key, bed),
    ];

    /// <summary>Chooses it: the beds get the seed, and with <see cref="Again"/> the crops beside them are planted again too.</summary>
    public void Choose()
    {
        foreach (var spot in Seed.Spots)
        {
            spot.Bed.Kept = false;
            spot.Bed.Choose(Seed.Crop.Id, Soil, Gives.Id, once: !Again);
        }

        foreach (var (_, bed) in Again ? Partners : [])
        {
            bed.Choose(bed.Crop, Soil, Gives.Id);
        }
    }

    /// <summary>Gets what happens on which day.</summary>
    /// <param name="page">The garden.</param>
    /// <param name="names">What the game calls the crops.</param>
    /// <param name="odds">How often a cross gives a crop.</param>
    public IReadOnlyList<CrossDay> Days(GardenPage page, CropNames names, CrossOdds odds)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(names);
        var clock = page.Clock;
        var count = Seed.Spots.Count;
        var (mine, first) = (clock.Now + Seed.Crop.Grows, Seed.Spots.Any(s => CrossBeside.Lives(s.Bed)));
        var sown = count == 1 ? names.One(Seed.Crop) : names.Many(Seed.Crop);
        List<(DateTimeOffset At, CrossDay Day)> days =
        [
            (clock.Now, new(HeaderWords.Capital(clock.Today), $"{(first ? "Harvest the beds and plant" : "Plant")} {count} {sown}", "Each cross is decided on planting.")),
            (mine, new(clock.ShortDate(mine), $"{sown} {(count == 1 ? "is" : "are")} ready", Likely(names, odds))),
        ];
        foreach (var crop in Seed.Spots.Select(s => s.Beside).Concat(Partners.Select(p => p.Bed)).Distinct().GroupBy(b => b.Crop))
        {
            var (kind, beds) = (Crops.Find(crop.Key)!, Partners.Count(p => p.Bed.Crop == crop.Key));
            var readings = crop.Select(b => BedReading.Of(b, clock.Now)).ToList();
            var ripe = readings.TrueForAll(r => r.State is BedState.Ready or BedState.Stays);
            var at = ripe ? clock.Now : readings.Max(r => r.ReadyAt is { } ready ? clock.Ripe(ready) : clock.Now + kind.Grows);
            var them = crop.Count() == 1 ? names.One(kind) : names.Many(kind);
            var (are, more) = (crop.Count() == 1 ? "is" : "are", beds == 1 ? "for another cross" : $"for {beds} more crosses");
            days.Add((at, new(
                ripe ? "Then" : clock.ShortDate(at),
                ripe ? $"Harvest the {them}" : $"{them} {are} ready{(at < mine ? " first" : string.Empty)}",
                Again && beds > 0 ? $"{(ripe ? "Plant" : "Harvest and plant")} {(crop.Count() == 1 ? "it" : "them")} again, {more}." : ripe ? "No cross is lost." : $"Harvest {(crop.Count() == 1 ? "it" : "them")}. The crosses aren't lost.")));
        }

        return [.. days.OrderBy(d => d.At).Select(d => d.Day)];
    }

    /// <summary>Gets what's still to be bought for some beds, item by item, with how many it takes in all.</summary>
    /// <param name="beds">How many beds.</param>
    /// <param name="crop">The crop to plant in them.</param>
    /// <param name="soil">The soil item.</param>
    /// <param name="offers">What it costs, and how many the player has to spare.</param>
    public static (int Seeds, int Soils, long? Gil) ToBuy(int beds, Crop crop, uint soil, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(crop);
        ArgumentNullException.ThrowIfNull(offers);
        var (seed, earth) = (offers(crop.Seed), offers(soil));
        var (seeds, soils) = (Math.Max(0, beds - seed.Owned), Math.Max(0, beds - earth.Owned));
        return (seeds, soils, (seeds > 0 && seed.Costs is null) || (soils > 0 && earth.Costs is null) ? null : (seeds * (seed.Costs ?? 0)) + (soils * (earth.Costs ?? 0)));
    }

    private string Likely(CropNames names, CrossOdds odds)
    {
        var likely = Seed.Likely(Gives.Id, Soil, odds);
        var (low, high) = ((int)Math.Floor(likely + 0.05), (int)Math.Ceiling(likely - 0.05));
        return high < 1 || low < 1 ? $"With luck, they give {names.Seeds(Gives)}."
            : $"Likely with {(low >= high ? $"{low}" : $"{low} to {high}")} {names.Seeds(Gives)}.";
    }
}

/// <summary>What happens to a crop that's ready while the one it crosses with still grows.</summary>
public enum EarlyWay
{
    /// <summary>The player chose something else for its beds.</summary>
    Other,

    /// <summary>It's harvested and planted again, for another cross.</summary>
    Replant,

    /// <summary>It stays where it is, as a partner for the next seeds beside it.</summary>
    Keep,

    /// <summary>It's harvested, and its beds stay empty.</summary>
    Harvest,
}

/// <summary>
/// A crop that's ready before its partner (Renomaly, 2026-12-26: "Also some crops will naturally be ready for harvesting before their
/// cross partner"). Each cross was decided on planting, so nothing is lost whatever happens to it (mock-up 55).
/// </summary>
/// <param name="Crop">The ripe crop.</param>
/// <param name="Beds">Its beds.</param>
/// <param name="Partner">The crop beside them that still grows.</param>
/// <param name="Beside">Its beds.</param>
/// <param name="Pair">What the two give.</param>
public sealed record EarlyCrop(Crop Crop, IReadOnlyList<BedSpot> Beds, Crop Partner, IReadOnlyList<BedSpot> Beside, CrossPair Pair)
{
    /// <summary>Gets the crop whose seeds another cross is for: what the player chose, or what the pair gives first.</summary>
    public int Gives => Beds.Concat(Beside).Select(b => b.Bed.ThenGives).FirstOrDefault(Pair.Gives.Contains) is > 0 and var chosen ? chosen : Pair.Gives[0];

    /// <summary>Gets the soil item to plant them in again: a topsoil for crosses, as before if it was one.</summary>
    public uint Soil => Soils.Crossing(Beds[0].Bed.ThenGives > 0 ? Beds[0].Bed.ThenSoil : Beds[0].Bed.Soil)?.Item ?? Soils.Best.Item;

    /// <summary>Gets what happens to it as things stand.</summary>
    /// <param name="garden">Its garden.</param>
    public EarlyWay WayIn(Garden garden)
    {
        ArgumentNullException.ThrowIfNull(garden);
        var next = garden.NextIn(Beds[0].Bed);
        return Beds.All(b => b.Bed.Kept) ? EarlyWay.Keep
            : Beds.Any(b => b.Bed.Kept) || Beds.Select(b => garden.NextIn(b.Bed)).Distinct().Count() > 1 ? EarlyWay.Other
            : next.Crop is null ? EarlyWay.Harvest
            : next.Crop == Crop && Pair.Gives.Contains(next.Gives) ? EarlyWay.Replant
            : EarlyWay.Other;
    }

    /// <summary>The player chooses what happens to it.</summary>
    /// <param name="way">What.</param>
    public void Choose(EarlyWay way)
    {
        var (soil, gives) = (Soil, Gives);
        foreach (var bed in Beds.Select(b => b.Bed))
        {
            bed.Kept = way == EarlyWay.Keep;
            if (way == EarlyWay.Replant)
            {
                bed.Choose(Crop.Id, soil, gives, once: bed is not { Then: > 0, ThenOnce: false });
            }
            else if (way != EarlyWay.Other)
            {
                bed.Choose(way == EarlyWay.Harvest ? 0 : null);
            }
        }

        // The crops beside a partner that's kept are planted again, unless the player chose something for them.
        foreach (var bed in way == EarlyWay.Keep ? Beside.Select(b => b.Bed).Where(b => b.Then is null) : [])
        {
            bed.Choose(Partner.Id, soil, gives);
        }
    }

    /// <summary>Gets the crops of a garden that are ready before their partners.</summary>
    /// <param name="page">The garden.</param>
    /// <param name="table">Which crops give which.</param>
    /// <param name="own">Whether a patch isn't a plan's.</param>
    public static IReadOnlyList<EarlyCrop> Of(GardenPage page, CrossTable table, Func<Planter, bool> own)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(own);
        var spots = page.Spots.Where(s => !s.Pot && s.Bed is { ByOthers: false, Growing: not null } && own(s.Planter)).ToList();
        return
        [
            .. from ripe in spots
               where ripe.Reading.State is BedState.Ready or BedState.Stays
               from other in spots
               where other.Planter == ripe.Planter && Garden.Beside(ripe.Planter.Kind, ripe.Bed.Number).Contains(other.Bed.Number) && other.Reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting
               let pair = table.Of(ripe.Bed.Crop, other.Bed.Crop)
               where pair is not null
               group (ripe, other) by (ripe.Bed.Crop, Partner: other.Bed.Crop) into beds
               select new EarlyCrop(Crops.Find(beds.Key.Crop)!, [.. beds.Select(b => b.ripe).Distinct()], Crops.Find(beds.Key.Partner)!, [.. beds.Select(b => b.other).Distinct().OrderBy(b => b.Planter.Number).ThenBy(b => b.Bed.Number)], table.Of(beds.Key.Crop, beds.Key.Partner)!),
        ];
    }
}

/// <summary>What's to be planted in beds outside the plans, for the list of what there is to do in a garden.</summary>
public static class OwnPlanting
{
    /// <summary>Gets one line for all beds that get the same.</summary>
    /// <param name="page">The garden.</param>
    /// <param name="own">Whether a patch isn't a plan's.</param>
    /// <param name="steps">What can be done now.</param>
    /// <param name="has">How many of an item the player has for it.</param>
    /// <param name="cropName">What the game calls a crop.</param>
    /// <param name="itemName">What it calls an item.</param>
    public static IReadOnlyList<GardenJob> Of(GardenPage page, Func<Planter, bool> own, IReadOnlyList<TendStep> steps, Func<uint, int> has, Func<Crop, string> cropName, Func<uint, string> itemName)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(has);
        ArgumentNullException.ThrowIfNull(cropName);
        ArgumentNullException.ThrowIfNull(itemName);
        var plants = steps.Where(s => s.Job == TendJob.Plant).Select(s => s.Bed).ToHashSet();
        return
        [
            .. from spot in page.Spots
               where !spot.Pot && spot.Reading.State is BedState.Empty or BedState.Ready && own(spot.Planter)
               let next = page.Garden.NextIn(spot.Bed)
               where next.Crop is not null
               let when = plants.Contains(spot.Bed) ? spot.Reading.State == BedState.Empty ? new StatusText("now", Tone.Pending) : new("then", Tone.Pending)
                   : has(next.Crop!.Seed) == 0 || has(next.Soil) == 0 ? new("needs supplies", Tone.Attention)
                   : new StatusText(next.Gives > 0 ? "waits for a partner" : "later", Tone.Plain)
               group spot by (next, when) into beds
               select new GardenJob([.. beds], $"Plant {page.Where([.. beds])}", $"{cropName(beds.Key.next.Crop!)}, {itemName(beds.Key.next.Soil)}", beds.Key.when) { Plants = beds.Key.next.Crop },
        ];
    }

    /// <summary>Gets the days of a garden with what's to be planted there among today's jobs.</summary>
    /// <param name="page">The garden.</param>
    /// <param name="plants">What's to be planted.</param>
    public static IReadOnlyList<GardenDay> With(GardenPage page, IReadOnlyList<GardenJob> plants)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(plants);
        var today = HeaderWords.Capital(page.Clock.Today);
        return plants.Count == 0 ? page.Days
            : page.Days.Count > 0 && page.Days[0].Name == today ? [page.Days[0] with { Jobs = [.. page.Days[0].Jobs, .. plants] }, .. page.Days.Skip(1)]
            : [new(today, plants), .. page.Days];
    }
}
