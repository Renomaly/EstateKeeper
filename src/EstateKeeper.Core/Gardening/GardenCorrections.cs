using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a record of the player's says. Saved, so the numbers stay.</summary>
public enum OwnRecordKind
{
    /// <summary>Beds have been watered.</summary>
    Watered = 0,

    /// <summary>The crop, the soil or the planting date of a bed is another one.</summary>
    Changed = 1,

    /// <summary>Nothing grows in a bed.</summary>
    Emptied = 2,

    /// <summary>Beds have been planted.</summary>
    Planted = 3,

    /// <summary>A bed has been harvested, and EstateKeeper missed it.</summary>
    Harvested = 4,

    /// <summary>A harvest gave something else than EstateKeeper wrote down.</summary>
    Received = 5,
}

/// <summary>
/// What the player set right themselves: "Your records" on a bed's page. Each can be undone, and then what was known
/// before comes back, unless the game has shown something newer since. Saved.
/// </summary>
public sealed class OwnRecords
{
    /// <summary>How many of the latest ones are kept, and can be undone.</summary>
    public const int KeptAtMost = 20;

    /// <summary>Gets or sets them, newest first.</summary>
    public List<OwnRecord> Latest { get; set; } = [];
}

/// <summary>One of them. Saved.</summary>
public sealed class OwnRecord
{
    /// <summary>Gets or sets when the player said so.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets what it says.</summary>
    public OwnRecordKind Kind { get; set; }

    /// <summary>Gets or sets the home.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the beds it's about.</summary>
    public List<OwnBed> Beds { get; set; } = [];

    /// <summary>Gets or sets the harvest it's about, or null.</summary>
    public OwnHarvest? Harvest { get; set; }

    /// <summary>Gets whether it's about a bed. A neighbour that only follows from it doesn't count.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed's number.</param>
    public bool IsAbout(Guid home, Planter planter, int bed)
    {
        ArgumentNullException.ThrowIfNull(planter);
        return Home == home && (Beds.Exists(b => !b.Follows && b.IsIn(planter) && b.Bed == bed) || (Harvest is { } harvest && harvest.IsIn(planter) && harvest.Bed == bed));
    }
}

/// <summary>What was known about a bed before a record of the player's, and with it. Saved.</summary>
public sealed class OwnBed
{
    /// <summary>Gets or sets the number of the patch or flowerpot.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether it's a flowerpot.</summary>
    public bool Pot { get; set; }

    /// <summary>Gets or sets a value indicating whether only its neighbour was set right, and it's known to have been planted beside that.</summary>
    public bool Follows { get; set; }

    /// <summary>Gets or sets how long the patch has been in the storeroom since the record. The dates of both beds have moved by that (<see cref="Storeroom"/>).</summary>
    public TimeSpan Rested { get; set; }

    /// <summary>Gets or sets the bed as it was.</summary>
    public Bed Was { get; set; } = new();

    /// <summary>Gets or sets the bed as the record made it.</summary>
    public Bed Is { get; set; } = new();

    /// <summary>Gets the bed's number.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Bed => Is.Number;

    internal bool IsIn(Planter planter) => Patch == planter.Number && Pot == (planter.Kind == PlanterKind.Flowerpot);
}

/// <summary>What a record of the player's says about a harvest. Saved.</summary>
public sealed class OwnHarvest
{
    /// <summary>Gets or sets the number of the patch or flowerpot.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether it's a flowerpot.</summary>
    public bool Pot { get; set; }

    /// <summary>Gets or sets the bed's number.</summary>
    public int Bed { get; set; } = 1;

    /// <summary>Gets or sets when it was harvested.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the crop.</summary>
    public int Crop { get; set; }

    /// <summary>Gets or sets how many crops it gave.</summary>
    public int Crops { get; set; }

    /// <summary>Gets or sets the crop whose seed it gave, or 0 for none.</summary>
    public int Seed { get; set; }

    /// <summary>Gets or sets what was written down before, or null when nothing was.</summary>
    public OwnHarvest? Was { get; set; }

    /// <summary>Gets or sets a value indicating whether that was the player's as well.</summary>
    public bool Yours { get; set; }

    // The number that a growing plan knows it by.
    internal int Place => Pot ? -Patch : Patch;

    internal bool IsIn(Planter planter) => Patch == planter.Number && Pot == (planter.Kind == PlanterKind.Flowerpot);
}

/// <summary>A harvest that EstateKeeper missed, as the player remembers it.</summary>
/// <param name="Crop">The crop.</param>
/// <param name="At">When it was harvested.</param>
/// <param name="Crops">How many crops it gave.</param>
/// <param name="Seed">The crop whose seed it gave, or 0 for none.</param>
/// <param name="Now">What has been planted in the bed since, or null when it's empty.</param>
public sealed record MissedHarvest(Crop Crop, DateTimeOffset At, int Crops, int Seed = 0, Crop? Now = null);

/// <summary>
/// Sets right what EstateKeeper missed or got wrong: "What EstateKeeper missed can be set right … nobody has to start a
/// plan anew" (specification approved by Renomaly, 2026-12-26). What the game shows always wins over it.
/// </summary>
/// <param name="records">The player's records.</param>
/// <param name="log">What their harvests gave.</param>
/// <param name="uses">Their plans.</param>
/// <param name="homes">Their homes, and those shared with them.</param>
/// <param name="now">The time now.</param>
public sealed class GardenCorrections(OwnRecords records, HarvestLog log, IReadOnlyCollection<CrossUse> uses, IReadOnlyCollection<Estate> homes, DateTimeOffset now)
{
    // Planting comes after the harvest, also when both were on the same visit.
    private static readonly TimeSpan Visit = TimeSpan.FromMinutes(1);

    private readonly List<(CrossUse Use, CrossSowing Sowing)> counted = [];

    /// <summary>Gets the plans' harvests that were counted anew.</summary>
    public IReadOnlyList<(CrossUse Use, CrossSowing Sowing)> Counted => counted;

    /// <summary>Beds have been watered, and their time counts from now.</summary>
    /// <param name="home">The home.</param>
    /// <param name="beds">The beds.</param>
    public OwnRecord? Watered(Estate home, IReadOnlyCollection<Bed> beds)
    {
        ArgumentNullException.ThrowIfNull(beds);
        return Record(home, OwnRecordKind.Watered, beds, _ =>
        {
            foreach (var bed in beds)
            {
                bed.Water(now);
            }
        });
    }

    /// <summary>Something else grows in a bed than was known, or it was planted in another soil or at another time.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="crop">The crop.</param>
    /// <param name="soil">The soil item, or 0 when the player doesn't know.</param>
    /// <param name="planted">When it was planted, or null when the player doesn't know, or doesn't say anything else than was known.</param>
    public OwnRecord? Changed(Estate home, Planter planter, Bed bed, Crop crop, uint soil, DateTimeOffset? planted)
    {
        ArgumentNullException.ThrowIfNull(crop);
        ArgumentNullException.ThrowIfNull(bed);
        return Record(home, OwnRecordKind.Changed, [bed], _ => Set(planter, bed, crop, soil, planted));
    }

    /// <summary>Several beds were planted at the same time, whatever grows in them.</summary>
    /// <param name="home">The home.</param>
    /// <param name="beds">The beds, with their patches or flowerpots.</param>
    /// <param name="planted">When they were planted.</param>
    public OwnRecord? Dated(Estate home, IReadOnlyList<(Planter Planter, Bed Bed)> beds, DateTimeOffset planted)
    {
        ArgumentNullException.ThrowIfNull(beds);
        return Record(home, OwnRecordKind.Changed, [.. beds.Select(b => b.Bed)], _ =>
        {
            foreach (var (planter, bed) in beds.Where(b => b.Bed.Growing is not null))
            {
                Set(planter, bed, bed.Growing!, bed.Soil, planted);
            }
        });
    }

    /// <summary>Nothing grows in a bed.</summary>
    /// <param name="home">The home.</param>
    /// <param name="bed">The bed.</param>
    public OwnRecord? Emptied(Estate home, Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return Record(home, OwnRecordKind.Emptied, [bed], _ => bed.Clear(now, shown: false));
    }

    /// <summary>A patch has been planted as its guide says.</summary>
    /// <param name="home">The home.</param>
    /// <param name="guide">The guide.</param>
    public OwnRecord? Planted(Estate home, PlantGuide guide)
    {
        ArgumentNullException.ThrowIfNull(guide);
        return Record(home, OwnRecordKind.Planted, guide.Places, _ => guide.Mark(now));
    }

    /// <summary>A bed has been harvested, and EstateKeeper missed it.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="harvest">What the player remembers.</param>
    public OwnRecord? Harvested(Estate home, Planter planter, Bed bed, MissedHarvest harvest)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(harvest);
        var had = Had(home.Id, planter, bed, harvest.Crop);
        var stands = had is null && Stands(bed, harvest.Crop);
        var (from, to) = Span(home.Id, planter, bed, harvest.Crop);
        var at = harvest.At > to ? to : harvest.At < from && from <= to ? from : harvest.At;
        at = harvest.Now is null || now - at >= Visit ? at : now - Visit;
        var grew = stands ? bed.Copy() : new() { Number = bed.Number, Crop = harvest.Crop.Id, Soil = had?.Soil ?? 0, Beside = had?.Beside ?? 0, PlantedAt = had?.PlantedAt };
        return Record(home, OwnRecordKind.Harvested, [bed], record =>
        {
            var each = log.Add(home.Id, planter, grew, harvest.Crops, harvest.Seed, at, yours: true)!;
            record.Harvest = Of(planter, each);
            if (stands)
            {
                bed.Clear(at, shown: false);
                if (harvest.Now is { } next)
                {
                    // It was planted again on the same visit, as far as anyone knows.
                    Set(planter, bed, next, 0, at + Visit);
                }
            }

            // It's written down now.
            bed.Had = null;
        });
    }

    /// <summary>A harvest gave something else than was written down. The right numbers replace the old ones everywhere.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="each">What was written down.</param>
    /// <param name="crops">How many crops it gave.</param>
    /// <param name="seed">The crop whose seed it gave, or 0 for none.</param>
    public OwnRecord? Received(Estate home, Planter planter, BedHarvest each, int crops, int seed)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(each);
        if ((each.Crops, each.Seed) == (crops, seed))
        {
            return null;
        }

        return Record(home, OwnRecordKind.Received, [], record =>
        {
            var was = Of(planter, each);
            log.Correct(each, crops, seed);
            record.Harvest = Of(planter, each);
            record.Harvest.Was = was;
        });
    }

    /// <summary>
    /// Takes a record back. What was known before comes back, except where the game has shown something newer since, or
    /// something else has been recorded about the same thing.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <returns>Whether everything it's about is again as it was.</returns>
    public bool Undo(OwnRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var at = records.Latest.IndexOf(record);
        if (at < 0)
        {
            return false;
        }

        var all = true;
        if (homes.FirstOrDefault(h => h.Id == record.Home) is { Garden: { } garden } home)
        {
            foreach (var patch in record.Beds.GroupBy(b => (b.Patch, b.Pot)))
            {
                if (garden.Planters.Find(patch.First().IsIn) is not { } planter)
                {
                    all = false;
                    continue;
                }

                var before = Copies(planter);
                foreach (var own in patch)
                {
                    // What a later record of the player's says about the same bed isn't something the game has shown.
                    var told = records.Latest.Take(at + 1).SelectMany(r => r.Beds).Where(b => b.IsIn(planter) && b.Bed == own.Bed).Select(b => b.Is.PlantedAt).ToHashSet();
                    all &= (planter.Beds.Find(b => b.Number == own.Bed) is { } bed && Back(bed, own.Was, own.Is, told)) || own.Follows;

                    // Later records of the same bed were made on top of this one, and may be undone as well.
                    foreach (var later in records.Latest.Take(at).SelectMany(r => r.Beds).Where(b => b.IsIn(planter) && b.Bed == own.Bed))
                    {
                        Back(later.Was, own.Was, own.Is, told);
                        Back(later.Is, own.Was, own.Is, told);
                    }
                }

                Moved(home, planter, before);
            }

            if (record.Harvest is { } said && garden.Planters.Find(said.IsIn) is { } where)
            {
                all &= Back(home, where, said);
            }
        }

        records.Latest.Remove(record);
        return all;
    }

    /// <summary>How many days ago a harvest was at most that the player writes down.</summary>
    public const int MostDays = 30;

    /// <summary>Gets when a harvest that EstateKeeper missed can have been.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="crop">The crop that was harvested.</param>
    public (DateTimeOffset From, DateTimeOffset To) Span(Guid home, Planter planter, Bed bed, Crop crop)
    {
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(crop);

        // It stood when it was last seen. One that's gone was harvested before that.
        var had = Had(home, planter, bed, crop);
        var from = had is not null ? had.PlantedAt : Stands(bed, crop) ? Later(bed.PlantedAt, bed.SeenAt) : null;
        return (from ?? now.AddDays(-MostDays), had?.GoneAt ?? now);
    }

    /// <summary>Gets a value indicating whether a harvest the player writes down is of the crop that still stands in the bed, as far as EstateKeeper knows.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="crop">The crop that was harvested.</param>
    public bool Took(Guid home, Planter planter, Bed bed, Crop crop)
    {
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(crop);
        return Had(home, planter, bed, crop) is null && Stands(bed, crop);
    }

    /// <summary>Gets the crops whose seeds a harvest can have given, in the game's order.</summary>
    /// <param name="table">What two crops give.</param>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="crop">The crop that was harvested.</param>
    /// <param name="each">What's written down about the harvest, or null when nothing is.</param>
    public IReadOnlyList<int> SeedsOf(CrossTable table, Guid home, Planter planter, Bed bed, Crop crop, BedHarvest? each = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(crop);
        if (planter.Kind == PlanterKind.Flowerpot)
        {
            return [];
        }

        var beside = each?.Beside ?? Had(home, planter, bed, crop)?.Beside ?? (Stands(bed, crop) ? bed.Beside : 0);
        IEnumerable<int> gives = table.Of(crop.Id, beside)?.Gives ?? [];
        if (beside == 0)
        {
            // Nobody saw what stood beside it. Most likely that's what stands there still.
            var near = Garden.Beside(planter.Kind, bed.Number);
            gives = planter.Beds.Where(b => near.Contains(b.Number)).SelectMany(b => table.Of(crop.Id, b.Crop)?.Gives ?? []);
            gives = gives.Any() ? gives : table.With(crop.Id).SelectMany(p => p.Gives);
        }

        return [.. gives.Concat(each is { Seed: > 0 } ? [each.Seed] : []).Distinct().Order()];
    }

    // The crop that was gone when the bed was last seen, and that nobody has written a harvest down for.
    private BedPast? Had(Guid home, Planter planter, Bed bed, Crop crop) => log.Missed(home, planter, bed) is { } had && had.Crop == crop.Id ? had : null;

    // As far as EstateKeeper knows, the crop still stands there.
    private static bool Stands(Bed bed, Crop crop) => bed.Look is not (BedLook.Empty or BedLook.Unseen) && bed.Crop == crop.Id;

    private void Set(Planter planter, Bed bed, Crop crop, uint soil, DateTimeOffset? day)
    {
        // The crop's time counts without the days its patch was in the storeroom.
        var planted = day is { } really ? planter.Counted(really) : day;
        // The game shows that something grows before it says what. Then the player only adds its name.
        var had = bed.Had;
        if (bed.Crop == 0 && bed.Look is not (BedLook.Empty or BedLook.Unseen))
        {
            bed.Crop = crop.Id;
            bed.ReadyAt ??= bed.Look == BedLook.Ready ? now : (bed.LookedAt ?? now) + crop.Grows;
        }

        var other = !Stands(bed, crop);
        var sooner = !other && bed is { Fertilized: > 0, PlantedAt: { } since, ReadyAt: { } ready } ? since + crop.Grows - ready : TimeSpan.Zero;
        if (other || (planted is { } at && at != bed.PlantedAt))
        {
            if (!other && bed.Look is BedLook.Ready or BedLook.Dead)
            {
                // The game has shown how it does. Only its date is another one.
                bed.PlantedAt = planted;
            }
            else
            {
                bed.Tell(crop, planted, now);
                bed.ReadyAt = Later(bed.ReadyAt - sooner, other ? null : bed.SeenAt + Bed.GameUpdate);
            }
        }

        // What was thought to grow there wasn't harvested either.
        (bed.Soil, bed.Had) = (soil, had);
        if (other || bed.Beside == 0)
        {
            bed.Beside = planter.BesideOf(bed, bed.PlantedAt ?? now);
        }

        // A neighbour that was planted after it was planted beside this crop, and not beside the one that was thought to be there.
        var near = Garden.Beside(planter.Kind, bed.Number);
        foreach (var next in planter.Beds.Where(b => other && near.Contains(b.Number) && b.Crop != 0 && b.PlantedAt > bed.PlantedAt))
        {
            next.Beside = planter.BesideOf(next, next.PlantedAt!.Value);
        }
    }

    // Does something, and writes down what it changed. Null when that's nothing.
    private OwnRecord? Record(Estate home, OwnRecordKind kind, IReadOnlyCollection<Bed> about, Action<OwnRecord> change)
    {
        ArgumentNullException.ThrowIfNull(home);
        var planters = home.Garden?.Planters.FindAll(p => p.Beds.Exists(about.Contains)) ?? [];
        var before = planters.ToDictionary(p => p, Copies);
        OwnRecord record = new() { At = now, Kind = kind, Home = home.Id };
        change(record);
        foreach (var (planter, was) in before)
        {
            foreach (var bed in planter.Beds)
            {
                // The game hasn't shown any of it.
                bed.SeenAt = was[bed.Number].SeenAt;
                if (!Same(bed, was[bed.Number]))
                {
                    record.Beds.Add(new() { Patch = planter.Number, Pot = planter.Kind == PlanterKind.Flowerpot, Follows = !about.Contains(bed), Was = was[bed.Number], Is = bed.Copy() });
                }
            }

            Moved(home, planter, was);
        }

        if (record.Harvest is { } harvest)
        {
            Recount(home.Id, harvest);
        }

        if (record.Beds.Count == 0 && record.Harvest is null)
        {
            return null;
        }

        records.Latest.Insert(0, record);
        records.Latest.RemoveRange(Math.Min(OwnRecords.KeptAtMost, records.Latest.Count), Math.Max(0, records.Latest.Count - OwnRecords.KeptAtMost));
        return record;
    }

    // Puts a bed back as it was. What the game or a later record says about it stays.
    private static bool Back(Bed bed, Bed was, Bed made, HashSet<DateTimeOffset?> told)
    {
        var seen = bed.SeenAt != made.SeenAt;
        static (int Crop, bool Empty) What(Bed b) => (b.Crop, b.Look == BedLook.Empty);
        if (What(bed) != What(made) || (seen && (What(was) != What(made) || !told.Contains(bed.PlantedAt))))
        {
            return false;
        }

        if (What(was) != What(made))
        {
            // Another crop, or none: all that was known about it goes with it.
            (bed.Crop, bed.Soil, bed.Beside, bed.ByOthers, bed.Had) = (was.Crop, was.Soil, was.Beside, was.ByOthers, was.Had);
            (bed.PlantedAt, bed.ReadyAt, bed.WateredAt, bed.FertilizedAt, bed.Fertilized) = (was.PlantedAt, was.ReadyAt, was.WateredAt, was.FertilizedAt, was.Fertilized);
            (bed.Look, bed.LookedAt, bed.WiltingFrom, bed.EmptySince, bed.WateredSince) = (was.Look, was.LookedAt, was.WiltingFrom, was.EmptySince, was.WateredSince);
            return true;
        }

        var all = true;
        bed.Soil = One(b => b.Soil);
        bed.Beside = One(b => b.Beside);
        bed.ByOthers = One(b => b.ByOthers);
        bed.Had = One(b => b.Had);
        bed.PlantedAt = One(b => b.PlantedAt);
        bed.ReadyAt = One(b => b.ReadyAt);
        bed.WateredAt = One(b => b.WateredAt);
        bed.WateredSince = One(b => b.WateredSince);
        bed.FertilizedAt = One(b => b.FertilizedAt);
        bed.Fertilized = One(b => b.Fertilized);
        if (!seen && (bed.Look, bed.LookedAt) == (made.Look, made.LookedAt))
        {
            (bed.Look, bed.LookedAt, bed.WiltingFrom) = (was.Look, was.LookedAt, was.WiltingFrom);
        }

        return all;

        T One<T>(Func<Bed, T> fact)
        {
            var (then, set, stands) = (fact(was), fact(made), fact(bed));
            var same = EqualityComparer<T>.Default;
            if (same.Equals(then, set))
            {
                return stands;
            }

            all &= same.Equals(stands, set);
            return same.Equals(stands, set) ? then : stands;
        }
    }

    // Takes a harvest out again, or puts the numbers back that were there before.
    private bool Back(Estate home, Planter planter, OwnHarvest said)
    {
        var each = log.Latest.Where(h => h.Home == home.Id && h.Patch == planter.Number && h.Pot == said.Pot).SelectMany(h => h.Each)
            .FirstOrDefault(e => (e.Bed, e.Crop, e.At) == (said.Bed, said.Crop, said.At));
        if (each is null || (said.Was is not null && (each.Crops, each.Seed) != (said.Crops, said.Seed)))
        {
            return false;
        }

        if (said.Was is { } was)
        {
            log.Correct(each, was.Crops, was.Seed, was.Yours);
        }
        else
        {
            log.Remove(each);
        }

        Recount(home.Id, said);
        return true;
    }

    // The plans' crops keep their beds when only their planting date was another one.
    private void Moved(Estate home, Planter planter, Dictionary<int, Bed> before)
    {
        if (planter.Beds.TrueForAll(b => Same(b, before[b.Number])))
        {
            return;
        }

        foreach (var use in uses.Where(u => u.Plantings.Exists(p => p.IsIn(home.Id, planter.Place) && p.HarvestedAt is null)))
        {
            new CrossProgress(use, homes, now).Moved(home.Id, planter, number => before[number]);
            Again(use, null);
        }
    }

    private void Recount(Guid home, OwnHarvest harvest)
    {
        foreach (var use in uses)
        {
            if (new CrossProgress(use, homes, now).Recount(home, harvest.Place, harvest.Bed, harvest.Crop, harvest.At, log) is { } sowing)
            {
                Again(use, sowing);
            }
        }
    }

    private void Again(CrossUse use, CrossSowing? sowing)
    {
        use.Corrected = true;
        if (sowing is not null)
        {
            counted.Add((use, sowing));
        }
    }

    private static OwnHarvest Of(Planter planter, BedHarvest each) => new()
    {
        Patch = planter.Number,
        Pot = planter.Kind == PlanterKind.Flowerpot,
        Bed = each.Bed,
        At = each.At,
        Crop = each.Crop,
        Crops = each.Crops,
        Seed = each.Seed,
        Yours = each.Yours,
    };

    private static Dictionary<int, Bed> Copies(Planter planter) => planter.Beds.ToDictionary(b => b.Number, b => b.Copy());

    private static bool Same(Bed one, Bed other) =>
        (one.Crop, one.Soil, one.Beside, one.ByOthers, one.Had, one.Look, one.LookedAt) == (other.Crop, other.Soil, other.Beside, other.ByOthers, other.Had, other.Look, other.LookedAt)
        && (one.PlantedAt, one.ReadyAt, one.WateredAt, one.WateredSince, one.FertilizedAt, one.Fertilized, one.WiltingFrom, one.EmptySince) == (other.PlantedAt, other.ReadyAt, other.WateredAt, other.WateredSince, other.FertilizedAt, other.Fertilized, other.WiltingFrom, other.EmptySince);

    private static DateTimeOffset? Later(DateTimeOffset? one, DateTimeOffset? other) => one is null || other > one ? other : one;
}
