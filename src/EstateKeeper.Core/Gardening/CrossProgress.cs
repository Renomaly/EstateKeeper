using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a plan has Tend the garden do in one garden.</summary>
/// <param name="Patches">The numbers of the patches that are the plan's, until it's done with them.</param>
/// <param name="Steps">What to do now for the beds it plants, in order.</param>
/// <param name="Lacks">The first item that's missing for a patch whose turn it is, or 0.</param>
public sealed record CrossTending(IReadOnlySet<int> Patches, IReadOnlyList<TendStep> Steps, uint Lacks)
{
    /// <summary>Gets a garden that no plan uses.</summary>
    public static CrossTending None { get; } = new(new HashSet<int>(), [], 0);

    /// <summary>Gets how many of an item its beds take.</summary>
    public int Takes(uint item) => Steps.Where(s => s.Job is TendJob.Plant or TendJob.Lend).Sum(s => (s.Crop!.Seed == item ? 1 : 0) + (s.Soil == item ? 1 : 0));
}

/// <summary>How far a plan in use is. That follows from what grows in its patches, whoever planted and harvested it.</summary>
/// <param name="use">The plan.</param>
/// <param name="homes">The player's homes, and those shared with them.</param>
/// <param name="now">The time now.</param>
public sealed class CrossProgress(CrossUse use, IReadOnlyCollection<Estate> homes, DateTimeOffset now)
{
    private const int LeastBeds = 2;

    /// <summary>Gets the time it's worked out for.</summary>
    public DateTimeOffset Now => now;

    /// <summary>Gets a value indicating whether the player has what they wanted.</summary>
    public bool Done => use.DoneAt is not null;

    /// <summary>Gets everything it planted and is likely to plant, patch by patch and visit by visit.</summary>
    public IReadOnlyList<CrossSowing> Sowings => CrossSowing.Of(use.Plantings);

    /// <summary>Gets what's in the ground and is harvested once it's ripe, the patch that's ready first in front.</summary>
    public IReadOnlyList<CrossSowing> Growing => [.. Sowings.Where(s => s.PlantedAt is not null && s.Parts.Any(p => !Over(p) && !Keeps(p))).OrderBy(ReadyAt)];

    /// <summary>Gets what comes next, in order.</summary>
    public IReadOnlyList<CrossSowing> Later => [.. Sowings.Where(s => s.PlantedAt is null)];

    /// <summary>Gets whether some cross isn't harvested yet. Until then nobody knows how many crops are missing in the end.</summary>
    public bool Crossing => Sowings.Any(s => !s.Grows && s.HarvestedAt is null);

    /// <summary>Gets the step it's at: the one that grows, else the next one, or the last one when it's done.</summary>
    public int Step => (Growing.OrderByDescending(s => s.Step).FirstOrDefault() ?? Later.FirstOrDefault() ?? Sowings.LastOrDefault())?.Step ?? 1;

    /// <summary>Gets how many steps it's likely to have. Growing the wanted crops themselves comes after them.</summary>
    public int Steps => Math.Max(1, use.Plantings.Where(p => !p.Grows).Select(p => p.Step).DefaultIfEmpty(use.Plantings.Count == 0 ? 1 : use.Plantings.Max(p => p.Step)).Max());

    /// <summary>Gets the first patch that can be planted now, or null when all of them have to wait for a harvest.</summary>
    public CrossSowing? Next => Later.FirstOrDefault(s => Turn(s.Home, s.Patch) is { PlantedAt: null } turn && turn.Parts[0] == s.Parts[0]);

    /// <summary>Gets the patches it isn't done with yet, and whether something of it grows there.</summary>
    public IReadOnlyList<(Guid Home, int Patch, bool Grows)> Patches =>
        [.. use.Plantings.Where(p => !Over(p)).GroupBy(p => (p.Home, p.Patch)).Select(g => (g.Key.Home, g.Key.Patch, g.Any(p => p.PlantedAt is not null)))];

    /// <summary>
    /// Gets the beds of a patch that are its own: those its crops stand in, and the free ones. Where something else still
    /// grows, the plan waits for the harvest.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public IReadOnlySet<int> BedsOf(Guid home, int patch)
    {
        var there = use.Plantings.FindAll(p => p.IsIn(home, patch) && !Over(p));
        return there is not [var any, ..] || PlanterOf(any) is not { } planter ? new HashSet<int>()
            : planter.Beds.Where(b => b.Look is BedLook.Empty or BedLook.Unseen || there.Exists(p => Stands(p, b))).Select(b => b.Number).ToHashSet();
    }

    /// <summary>Gets how many seeds and soils everything takes that it still plants, and the seeds it's for.</summary>
    public IReadOnlyDictionary<uint, int> Takes
    {
        get
        {
            Dictionary<uint, int> takes = [];
            foreach (var planting in use.Plantings.Where(p => !Over(p) && use.Fork?.Holds(p) != true))
            {
                var crop = Crops.Find(planting.Crop)!;
                foreach (var bed in PlanterOf(planting)?.Beds.Where(b => Open(planting, b)) ?? [])
                {
                    Add(crop.Seed, 1);
                    Add(planting.SoilOf(bed.Number), 1);
                    if (planting.PlantedAt is null && planting.Temporary.Contains(bed.Number))
                    {
                        Add(crop.Seed, 1);
                        Add(Soils.Potting, 1);
                    }
                }
            }

            if (!Done && !use.Crops && Crops.Find(use.Target) is { } target)
            {
                Add(target.Seed, use.Wanted);
            }

            return takes;

            void Add(uint item, int count) => takes[item] = takes.GetValueOrDefault(item) + count;
        }
    }

    /// <summary>Gets what it plants next in each of its patches, for the week ahead. What a harvest gives can still change that.</summary>
    public IReadOnlyList<PlannedPatch> Ahead
    {
        get
        {
            var goes = !use.Paused && use.Asks is null && !Done;
            return
            [
                .. from place in use.Plantings.Where(p => !Over(p)).Select(p => (p.Home, p.Patch)).Distinct()
                   let next = goes ? Later.FirstOrDefault(s => (s.Home, s.Patch) == place && use.Fork?.Holds(s.Parts[0]) != true) : null
                   let stays = use.Plantings.Where(p => p.IsIn(place.Home, place.Patch) && Keeps(p)).SelectMany(p => p.Beds).ToHashSet()
                   where next is not null || stays.Count > 0
                   select new PlannedPatch(place.Home, place.Patch, next is null ? DateTimeOffset.MaxValue : next.From > now ? next.From : now, next?.Step ?? 0, b => next?.CropOf(b), b => next?.SoilOf(b) ?? 0) { Stays = stays },
            ];
        }
    }

    /// <summary>
    /// Gets how much later than expected it goes on, because something is ripe or could be planted and the player hasn't been
    /// there yet. Its dates move by that.
    /// </summary>
    public TimeSpan Behind
    {
        get
        {
            var due = Growing.Select(s => ReadyAt(s) + CrossOutlook.Waits).Append(Next?.From).OfType<DateTimeOffset>().DefaultIfEmpty(now).Min();
            return use.Paused || Done || due >= now ? TimeSpan.Zero : now - due;
        }
    }

    /// <summary>Gets when the last crop of a patch is ready that's harvested then, or null when nobody knows.</summary>
    /// <param name="sowing">What was planted there.</param>
    public DateTimeOffset? ReadyAt(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        return sowing.Parts.Where(p => !Keeps(p)).SelectMany(Standing).Max(b => b.ReadyAt);
    }

    /// <summary>Gets the beds of a patch that haven't been harvested yet.</summary>
    /// <param name="sowing">What was planted there.</param>
    public IReadOnlyList<Bed> Standing(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        return [.. sowing.Parts.SelectMany(Standing)];
    }

    /// <summary>Gets the beds of a crop that haven't been harvested yet.</summary>
    /// <param name="planting">The crop.</param>
    public IReadOnlyList<Bed> Standing(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return planting is { PlantedAt: not null, HarvestedAt: null } ? PlanterOf(planting)?.Beds.FindAll(b => Stands(planting, b)) ?? [] : [];
    }

    /// <summary>Gets the beds of a crop that was begun and still lacks seeds or soils for them.</summary>
    /// <param name="planting">The crop.</param>
    public IReadOnlyList<Bed> Bare(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return planting.PlantedAt is not null && !Over(planting) ? PlanterOf(planting)?.Beds.FindAll(b => Open(planting, b)) ?? [] : [];
    }

    /// <summary>Gets whether some of a patch has been harvested, and the rest still stands.</summary>
    /// <param name="sowing">What was planted there.</param>
    public bool Halved(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        return sowing.PlantedAt is not null && sowing.Passing.Sum(p => Standing(p).Count + Bare(p).Count) is > 0 and var left && left < sowing.Passing.Sum(p => p.Beds.Count);
    }

    /// <summary>Gets a value indicating whether a crop stays in its beds although it may be ripe, because the plan crosses more beside it.</summary>
    /// <param name="planting">The crop.</param>
    public bool Keeps(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        if (!planting.Stays || planting.PlantedAt is null || Over(planting))
        {
            return false;
        }

        // What's crossed beside it is harvested first: what comes out decides how it goes on.
        if (use.Plantings.Exists(p => p != planting && !p.Stays && p.PlantedAt is not null && p.Beside == planting.Crop && p.IsIn(planting.Home, planting.Patch) && !Over(p)))
        {
            return true;
        }

        // A paused plan doesn't go on there, and other plans may need its beds.
        return !Done && !use.Paused
            && Later.FirstOrDefault(s => (s.Home, s.Patch) == (planting.Home, planting.Patch)) is { } next
            && next.Parts.Any(p => p.Beside == planting.Crop) && !next.Parts.Any(p => p.Beds.Exists(planting.Beds.Contains));
    }

    /// <summary>Gets a value indicating whether a crop of the plan stands in a bed.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    /// <param name="bed">The bed.</param>
    public bool Owns(Guid home, int patch, Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return use.Plantings.Exists(p => p is { PlantedAt: not null, HarvestedAt: null } && p.IsIn(home, patch) && Stands(p, bed));
    }

    /// <summary>Gets the beds with a crop that stays for more crosses beside it.</summary>
    public IEnumerable<Bed> Kept => use.Plantings.Where(Keeps).SelectMany(Standing);

    /// <summary>Gets the home a planting is at, or null when it's gone.</summary>
    /// <param name="id">The home.</param>
    public Estate? HomeOf(Guid id) => homes.FirstOrDefault(h => h.Id == id);

    /// <summary>Gets a patch, or null when it's gone.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public Planter? PlanterOf(Guid home, int patch) => HomeOf(home)?.Garden?.Planters.Find(p => p.Kind != PlanterKind.Flowerpot && p.Number == patch);

    /// <summary>Gets how many of an item are left of those its shopping trips bought. What it had at the start is planted first.</summary>
    /// <param name="item">The seed or soil.</param>
    public int LeftOfTrips(uint item)
    {
        var bought = use.Trips.SelectMany(t => t.Bought).Where(b => b.Item == item).Sum(b => b.Count);
        if (bought == 0)
        {
            return 0;
        }

        var planted = use.Plantings.Where(p => p.PlantedAt is not null).Sum(p => (!p.Crossed && Crops.Find(p.Crop)?.Seed == item ? p.Beds.Count + p.Temporary.Count - Bare(p).Count : 0)
            + (item == Soils.Potting ? p.Temporary.Count : 0) + p.Beds.Except(Bare(p).Select(b => b.Number)).Count(b => p.SoilOf(b) == item));
        return Math.Clamp(use.Had.GetValueOrDefault(item) + bought - planted, 0, bought);
    }

    /// <summary>
    /// Gets how many seeds of a crop the plan has bought by now, of those it also crosses: what's there and in the ground, less
    /// what was there before and what its own harvests gave.
    /// </summary>
    /// <param name="crop">The crop.</param>
    /// <param name="held">How many of an item the player has.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    public int Bought(int crop, Func<uint, int> held, HarvestLog? log)
    {
        ArgumentNullException.ThrowIfNull(held);
        var seed = Crops.Find(crop)!.Seed;
        var sown = use.Plantings.Where(p => p.PlantedAt is not null && p.Crop == crop).Sum(p => p.Beds.Count + p.Temporary.Count - Bare(p).Count);
        return Math.Max(0, held(seed) + sown - use.Had.GetValueOrDefault(seed) - Gave(log).GetValueOrDefault(crop));
    }

    /// <summary>Gets how many seeds of each crop its own harvests gave.</summary>
    /// <param name="log">What the player's harvests gave, or null.</param>
    public IReadOnlyDictionary<int, int> Gave(HarvestLog? log) =>
        (log is null
            ? use.Plantings.Where(p => !p.Grows).Select(p => (Crop: p.Gives, Count: p.Got ?? 0))
            : Harvests(log).SelectMany(h => h.Seeds.Select(s => (Crop: s.Key, Count: s.Value))))
        .GroupBy(g => g.Crop).ToDictionary(g => g.Key, g => g.Sum(c => c.Count));

    /// <summary>Gets what's still to be bought of the things the plan also grows itself: seeds to start with, and the last crops.</summary>
    /// <param name="held">How many of an item the player has.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <returns>For each crop how many of its seeds, and how many of the wanted crops.</returns>
    public (IReadOnlyDictionary<int, int> Seeds, int Last) Buys(Func<uint, int> held, HarvestLog? log)
    {
        ArgumentNullException.ThrowIfNull(held);
        var strategy = use.Strategy;
        var starts = strategy.Starts.Where(s => s.Value > 0).ToDictionary(s => s.Key, s => s.Value);
        if (!use.Crops && strategy.BuysLast > 0)
        {
            starts[use.Target] = starts.GetValueOrDefault(use.Target) + strategy.BuysLast;
        }

        var seeds = starts.ToDictionary(s => s.Key, s => Math.Max(0, s.Value - Bought(s.Key, held, log)));
        if (!use.Crops || strategy.BuysLast == 0)
        {
            return (seeds, 0);
        }

        // Never more than are still wanted, whatever else the player counts towards it.
        var buys = Math.Min(strategy.BuysLast, Math.Max(0, use.Wanted - use.Ready));
        return (seeds, Math.Clamp(buys - Extra(held, log), 0, buys));
    }

    /// <summary>
    /// Gets how many of the wanted crops the player got in another way since the plan began, and hasn't said yet whether
    /// they count. Onions they get another way count if they say so.
    /// </summary>
    /// <param name="held">How many of an item the player has.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <param name="others">The player's other plans, whose crops aren't this one's.</param>
    public int Elsewhere(Func<uint, int> held, HarvestLog? log, IEnumerable<CrossUse> others)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(others);
        if (!use.Crops || Done)
        {
            return 0;
        }

        // Those the plan buys at its end are its own.
        var theirs = others.Where(o => o != use && o.Target == use.Target && o.Crops).Sum(o => o.Ready + o.Strategy.BuysLast);
        return Math.Clamp(Extra(held, log) - use.Strategy.BuysLast - use.NotCounted - theirs, 0, Math.Max(0, use.Wanted - use.Ready));
    }

    // How many of the wanted crops there are that the plan didn't grow. A crop from its own garden isn't one that was bought.
    private int Extra(Func<uint, int> held, HarvestLog? log)
    {
        var item = Crops.Find(use.Target)!.Item;
        var grown = log is null ? use.Grown : Harvests(log).Sum(h => h.Crops.GetValueOrDefault(use.Target));
        return held(item) - use.Had.GetValueOrDefault(item) - grown - use.Counted;
    }

    /// <summary>Notes which patches have been planted and harvested.</summary>
    /// <param name="mine">Whether a patch is this plan's now, when there are more plans, or null.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <returns>Whether there was something new, and what was harvested.</returns>
    public (bool New, IReadOnlyList<CrossSowing> Harvested) Observe(Func<Guid, int, bool>? mine = null, HarvestLog? log = null)
    {
        // First what's over: the next one may grow the same crops there.
        var over = use.Plantings.FindAll(p => p.HarvestedAt is null && Over(p));
        foreach (var planting in over)
        {
            planting.HarvestedAt = now;

            // The two crops of a cross are seldom ripe on the same day, so it's often harvested on two visits.
            var gave = log is null ? [] : Harvests(log).Where(h => h.Home == planting.Home && h.Patch == planting.Patch && h.At >= planting.PlantedAt)
                .SelectMany(h => h.Each).Where(b => b.Crop == planting.Crop && planting.Beds.Contains(b.Bed)).ToList();
            planting.Got = gave.Count == 0 ? null : gave.Sum(b => planting.Grows ? b.Crops : b.Seed == planting.Gives ? 1 : 0);
            planting.Tried = planting.Grows ? 0 : gave.Count(b => b.Crosses);
            if (planting.Grows)
            {
                use.Grown += planting.Got ?? planting.UpTo;
            }
        }

        // The crops that stay are a harvest of their own.
        List<CrossSowing> harvested =
        [
            .. from sowing in Sowings
               from part in new[] { sowing.Passing, [.. sowing.Parts.Except(sowing.Passing)] }
               where part.Any(over.Contains) && part.All(p => p.HarvestedAt is not null)
               select new CrossSowing(part),
        ];
        var found = over.Count > 0;
        foreach (var (home, patch) in Later.Select(s => (s.Home, s.Patch)).Distinct().Where(p => mine?.Invoke(p.Home, p.Patch) != false).ToList())
        {
            if (Turn(home, patch, begins: true) is not { PlantedAt: null } sowing || PlanterOf(home, patch) is not { } planter)
            {
                continue;
            }

            // Crops of an earlier time, or others than the plan's, are none of it.
            var grown = planter.Beds.Where(b => b.Look != BedLook.Empty && sowing.CropOf(b.Number) is not null).ToList();
            var planted = grown.Where(b => b.Crop == sowing.CropOf(b.Number)!.Id && b.PlantedAt >= use.StartedAt).ToList();
            if (planted.Count > 0 && planted.Count == grown.Count)
            {
                var at = planted.Min(b => b.PlantedAt);
                foreach (var part in sowing.Parts)
                {
                    part.PlantedAt = at;
                }

                found = true;
            }
        }

        return (found, harvested);
    }

    /// <summary>Gets what there is to plant in a garden.</summary>
    /// <param name="home">The home.</param>
    /// <param name="harvests">Whether crops that are ready are harvested before that.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="holds">Whether nothing may be used in a bed, because a round broke off there (<see cref="RoundCheck.Holds"/>), or null.</param>
    /// <param name="mine">Whether a patch is this plan's now, when there are more plans, or null.</param>
    public CrossTending In(Estate home, bool harvests, Func<uint, int> held, Func<Bed, bool>? holds = null, Func<Guid, int, bool>? mine = null)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(held);
        var patches = use.Plantings.Where(p => p.Home == home.Id && !Over(p)).Select(p => p.Patch).ToHashSet();
        if (patches.Count == 0)
        {
            return CrossTending.None;
        }

        List<TendStep> steps = [];
        var lacks = 0u;
        foreach (var number in patches.Order().Where(p => !use.Paused && use.Asks is null && mine?.Invoke(home.Id, p) != false))
        {
            if (Turn(home.Id, number, harvests) is not { } sowing || PlanterOf(home.Id, number) is not { } planter || use.Fork?.Holds(sowing.Parts[0]) == true)
            {
                continue;
            }

            // A new step takes all of its beds. One that was begun goes on with those that haven't been planted since.
            var begun = sowing.PlantedAt is not null;
            bool Goes(Bed bed) => harvests && Ready(bed);
            if (!begun && !planter.Beds.All(b => sowing.CropOf(b.Number) is null || b.Look == BedLook.Empty || Goes(b)))
            {
                continue;
            }

            var open = sowing.Parts.SelectMany(p => planter.Beds.Where(b => p.Beds.Contains(b.Number) && holds?.Invoke(b) != true && Open(p, b))).Select(b => b.Number).ToHashSet();
            var standing = planter.Beds.Where(b => !open.Contains(b.Number) && b.Look is BedLook.Well or BedLook.Wilting or BedLook.Ready && !(Goes(b) && !b.Stays)).ToDictionary(b => b.Number, b => b.Crop);

            // The crops that stayed go once it's known what those beside them gave.
            List<TendStep> beds = [.. planter.Beds.Where(b => b.Stays && open.Contains(b.Number) && Goes(b)).Select(b => new TendStep(planter, b, TendJob.Harvest, b.Growing) { Awaits = true })];
            var waits = beds.Count;

            // Temporary seeds are for those who have enough. Without them one bed can't cross.
            if (!Plants(sowing.Parts.Any(p => p.Temporary.Exists(open.Contains))) && beds.Exists(s => s.Job == TendJob.Lend))
            {
                beds.RemoveRange(waits, beds.Count - waits);
                Plants(false);
            }

            // One bed alone can't be crossed, unless a crop that stayed stands beside it.
            if (begun || sowing.Grows || beds.Count - waits >= LeastBeds || beds.Skip(waits).Any(s => Garden.Beside(planter.Kind, s.Bed.Number).Any(n => standing.GetValueOrDefault(n) is var other && other != s.Crop!.Id && (other == sowing.Pair.One || other == sowing.Pair.Other))))
            {
                steps.AddRange(beds);
            }

            // Every bed after the first has a crop beside it to cross with. Without the next seed the ones after it wait too.
            bool Plants(bool temporary)
            {
                foreach (var turn in sowing.Order(planter.Kind, b => standing.GetValueOrDefault(b), open, temporary))
                {
                    var bed = planter.Beds.Find(b => b.Number == turn.Bed)!;
                    var crop = sowing.CropOf(turn.Bed)!;
                    var soil = turn.Temporary || (!temporary && sowing.Temporary(turn.Bed)) ? Soils.Potting : sowing.SoilOf(turn.Bed);
                    if (Left(crop.Seed) <= 0 || Left(soil) <= 0)
                    {
                        lacks = lacks != 0 || (temporary && !turn.Again) ? lacks : Left(crop.Seed) > 0 ? soil : Comes(crop) ? 0 : crop.Seed;
                        return false;
                    }

                    if (turn.Again)
                    {
                        beds.Add(new(planter, bed, TendJob.Remove, crop));
                    }

                    beds.Add(new(planter, bed, turn.Temporary ? TendJob.Lend : TendJob.Plant, crop, soil));
                }

                return true;
            }

            int Left(uint item) => held(item) - new CrossTending(patches, [.. steps, .. beds], 0).Takes(item);
        }

        return new(patches, steps, lacks);
    }

    /// <summary>
    /// Gets the temporary seeds that stand and have done their part: those beside them have been planted, so they're pulled out
    /// and planted again. Whoever plants by hand can't be held to do all of it at once.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="held">How many of an item the player has for it.</param>
    public IReadOnlyList<TendStep> Swaps(Estate home, Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(held);
        List<TendStep> steps = [];
        foreach (var sowing in Sowings.Where(s => s.Home == home.Id && s.PlantedAt is not null && !use.Paused))
        {
            foreach (var part in sowing.Parts.Where(p => p.Temporary.Count > 0 && !Over(p)))
            {
                var (planter, crop) = (PlanterOf(part), Crops.Find(part.Crop)!);
                foreach (var bed in planter?.Beds.Where(b => part.Temporary.Contains(b.Number) && Lent(part, b, crop)) ?? [])
                {
                    var beside = Garden.Beside(planter!.Kind, bed.Number).Where(n => sowing.CropOf(n) is not null).ToList();
                    var soil = part.SoilOf(bed.Number);
                    if (beside.Exists(n => planter.Beds.Exists(b => b.Number == n && b.Look == BedLook.Empty)) || held(crop.Seed) <= steps.Count(s => s.Job == TendJob.Plant && s.Crop == crop) || held(soil) <= steps.Count(s => s.Job == TendJob.Plant && s.Soil == soil))
                    {
                        continue;
                    }

                    steps.Add(new(planter, bed, TendJob.Remove, crop));
                    steps.Add(new(planter, bed, TendJob.Plant, crop, soil));
                }
            }
        }

        return steps;
    }

    // It was planted first and in plain soil, with nothing beside it yet to cross with.
    private bool Lent(CrossPlanting planting, Bed bed, Crop crop) =>
        Stands(planting, bed) && bed is { Beside: 0, Soil: Soils.Potting, Look: BedLook.Well } && now - bed.PlantedAt < crop.Grows / 2;

    // Seeds that a harvest is about to give don't have to be bought.
    private bool Comes(Crop crop) => use.Plantings.Exists(p => p is { Grows: false, PlantedAt: not null } && p.Gives == crop.Id && !Over(p));

    // The harvests in the plan's patches since it started.
    private IEnumerable<Harvest> Harvests(HarvestLog log) => log.Latest.Where(h => !h.Pot && h.At >= use.StartedAt && use.Plantings.Exists(p => p.PlantedAt is not null && p.IsIn(h.Home, h.Patch)));

    private Planter? PlanterOf(CrossPlanting planting) => PlanterOf(planting.Home, planting.Patch);

    // What a patch is at: the beds that were begun there, or the next ones once it's time for them. What's ready at that home
    // can count as harvested, and what the player plants early counts too.
    private CrossSowing? Turn(Guid home, int patch, bool harvests = false, bool begins = false)
    {
        var there = Sowings.Where(s => (s.Home, s.Patch) == (home, patch)).ToList();
        if (there.Find(s => s.PlantedAt is not null && !Passed(s) && Whole(s).Parts.Any(p => Bare(p).Count > 0)) is { } begun)
        {
            return Whole(begun);
        }

        if (there.Find(s => s.PlantedAt is null) is not { } next)
        {
            return null;
        }

        // Other crops of the plan may still stand in its beds.
        var stands = there.SelectMany(s => s.Parts).Where(p => p.PlantedAt is not null && !Over(p)).ToList();
        return stands.Exists(p => p.Beds.Exists(b => next.CropOf(b) is not null) && !(harvests && Over(p, home))) ? null
            : next.From <= now || begins || (harvests && stands.Exists(p => Over(p, home))) ? Whole(next)
            : null;
    }

    /// <summary>
    /// Gets a value indicating whether only the crops of a planting are left that stay, and what was crossed beside them has been
    /// harvested. The beds they still lack are then planted with what comes next (<see cref="Whole"/>).
    /// </summary>
    /// <param name="sowing">What was planted there.</param>
    public bool Passed(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        return sowing.PlantedAt is not null && sowing.Parts.Any(p => p.Stays && !Over(p)) && !sowing.Parts.All(p => p.Stays) && sowing.Passing.All(p => Over(p));
    }

    /// <summary>
    /// Gets what a patch is planted with, together with the beds that crops of an earlier visit still lack: those stay for what's
    /// crossed beside them, and nothing crosses in a bed of theirs that was left bare.
    /// </summary>
    /// <param name="sowing">What's planted there.</param>
    public CrossSowing Whole(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        List<CrossPlanting> lacks =
        [
            .. from other in Sowings.Where(s => (s.Home, s.Patch) == (sowing.Home, sowing.Patch) && s.Step < sowing.Step && Passed(s))
               from part in other.Parts
               where part.Stays && sowing.Parts.Any(p => p.Beside == part.Crop)
               let bare = Bare(part).Select(b => b.Number).Where(b => sowing.CropOf(b) is null).ToList()
               where bare.Count > 0
               select part.In(bare),
        ];
        return lacks.Count == 0 || Passed(sowing) ? sowing : new([.. sowing.Parts, .. lacks]);
    }

    // One of the crops that were planted then stands in a bed.
    private static bool Stands(CrossPlanting planting, Bed bed) => bed.Look != BedLook.Empty && bed.Crop == planting.Crop && planting.Beds.Contains(bed.Number) && bed.PlantedAt >= planting.PlantedAt;

    // One that was begun goes on with the beds that haven't been planted since, and with one whose temporary seed was just pulled out.
    private static bool Open(CrossPlanting planting, Bed bed) =>
        planting.Beds.Contains(bed.Number)
        && (planting.PlantedAt is not { } begun
            || (bed.Look == BedLook.Empty && (bed.EmptySince < begun || (planting.Temporary.Contains(bed.Number) && bed.EmptySince - begun < Crops.Find(planting.Crop)!.Grows / 2))));

    // It has been planted, and nothing of it is left in the patch.
    private bool Over(CrossPlanting planting, Guid? harvested = null)
    {
        if (planting.PlantedAt is null)
        {
            return false;
        }

        if (planting.HarvestedAt is not null)
        {
            return true;
        }

        if (PlanterOf(planting) is not { } planter)
        {
            return false;
        }

        bool Left(CrossPlanting part) => planter.Beds.Exists(b => Stands(part, b) && !(harvested == part.Home && Ready(b)));

        // One that lacks all of its seeds waits for them as long as what was planted with it stands.
        return !Left(planting)
            && (planter.Beds.Exists(b => planting.Beds.Contains(b.Number) && !Open(planting, b)) || !use.Plantings.Exists(p => p.Step == planting.Step && p.IsIn(planting.Home, planting.Patch) && Left(p)));
    }

    // Someone else's crop is theirs to harvest, and the plan waits for that.
    private bool Ready(Bed bed) => !bed.ByOthers && BedReading.Of(bed, now).State is BedState.Ready or BedState.Stays;
}
