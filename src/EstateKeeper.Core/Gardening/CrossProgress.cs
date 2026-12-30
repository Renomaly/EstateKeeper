using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a plan has Tend the garden do in one garden.</summary>
/// <param name="Patches">The numbers of the patches that are the plan's, until it's done with them.</param>
/// <param name="Steps">What to do now for the beds it plants, in order.</param>
/// <param name="Lacks">The first item that's missing for a patch whose turn it is, or 0.</param>
public sealed record CrossTending(IReadOnlySet<int> Patches, IReadOnlyList<TendStep> Steps, uint Lacks)
{
    /// <summary>Gets the beds that are harvested only once it's known what those beside them gave: that decides whether something is planted beside them first.</summary>
    public IReadOnlySet<Bed> After { get; init; } = new HashSet<Bed>();

    /// <summary>Gets the beds whose crops get a Fish Meal now.</summary>
    public IReadOnlySet<Bed> Feeds { get; init; } = new HashSet<Bed>();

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

    private readonly CrossSowings sowings = new();

    /// <summary>Gets the time it's worked out for.</summary>
    public DateTimeOffset Now => now;

    /// <summary>Gets a value indicating whether the player has what they wanted.</summary>
    public bool Done => use.DoneAt is not null;

    /// <summary>Gets everything it planted and is likely to plant, patch by patch and visit by visit.</summary>
    public IReadOnlyList<CrossSowing> Sowings => sowings.Of(use.Plantings);

    /// <summary>Gets what's in the ground and is harvested once it's ripe, the patch that's ready first in front.</summary>
    public IReadOnlyList<CrossSowing> Growing => [.. Sowings.Where(s => s.PlantedAt is not null && s.Parts.Any(p => !Over(p) && !Waits(p))).OrderBy(ReadyAt)];

    /// <summary>Gets what comes next, in order.</summary>
    public IReadOnlyList<CrossSowing> Later => [.. Sowings.Where(s => s.PlantedAt is null)];

    /// <summary>
    /// Gets what the plan's details are about: what's planted next or, once everything is, all that grows in the patch that's
    /// ready first. The two crops of a cross count together there, also when each has a harvest of its own.
    /// </summary>
    public CrossSowing? Shown
    {
        get
        {
            if ((Next ?? Later.FirstOrDefault()) is { } next)
            {
                return next;
            }

            var growing = Growing;
            return growing is not [var first, ..] ? null : new([.. growing.Where(first.IsBeside).SelectMany(s => s.Parts)]);
        }
    }

    /// <summary>Gets whether some cross isn't harvested yet. Until then nobody knows how many crops are missing in the end.</summary>
    public bool Crossing => Sowings.Any(s => !s.Grows && s.HarvestedAt is null);

    /// <summary>Gets the step it's at: the one that grows, else the next one, or the last one when it's done.</summary>
    public int Step => (Growing.OrderByDescending(s => s.Step).FirstOrDefault() ?? Later.FirstOrDefault() ?? Sowings.LastOrDefault())?.Step ?? 1;

    /// <summary>Gets how many steps it's likely to have. Growing the wanted crops themselves comes after them.</summary>
    public int Steps => Math.Max(1, use.Plantings.Where(p => !p.Grows).Select(p => p.Step).DefaultIfEmpty(use.Plantings.Count == 0 ? 1 : use.Plantings.Max(p => p.Step)).Max());

    /// <summary>Gets the first patch that can be planted now, or null when all of them have to wait for a harvest.</summary>
    public CrossSowing? Next => Later.FirstOrDefault(s => !Stored(s.Home, s.Patch) && Turn(s.Home, s.Patch) is { PlantedAt: null } turn && turn.Parts[0] == s.Parts[0]);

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
            : planter.Beds.Where(b => !b.Taken || there.Exists(p => Stands(p, b))).Select(b => b.Number).ToHashSet();
    }

    /// <summary>Gets how many seeds and soils everything takes that it still plants, and the seeds it's for.</summary>
    public IReadOnlyDictionary<uint, int> Takes
    {
        get
        {
            Dictionary<uint, int> takes = [];
            foreach (var planting in use.Full || use.Ends ? [] : use.Plantings.Where(p => !Over(p) && use.Fork?.Holds(p) != true))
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

                    if (planting is { PlantedAt: null, Meals: > 0 and var meals })
                    {
                        Add(TendPlan.Fertilizer, meals);
                    }
                }

                if (Standing(planting).Sum(b => Feeding(planting, b).Meals) is > 0 and var more)
                {
                    Add(TendPlan.Fertilizer, more);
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

    /// <summary>Gets what it plants next in each of its patches, for the week ahead: with both halves of a patch that's planted in halves. What a harvest gives can still change that.</summary>
    public IReadOnlyList<PlannedPatch> Ahead
    {
        get
        {
            var goes = !use.Rests && use.Asks is null && !Done;
            return
            [
                .. from place in use.Plantings.Where(p => !Over(p) && !Stored(p.Home, p.Patch)).Select(p => (p.Home, p.Patch)).Distinct()
                   let later = goes ? Later.Where(s => (s.Home, s.Patch) == place && use.Fork?.Holds(s.Parts[0]) != true).ToList() : []
                   let halves = later is [{ Parts: [{ Pace: not CrossPace.Whole }, ..] }, ..]
                   from next in halves ? later.TakeWhile((s, n) => n == 0 || !later.Take(n).Any(o => s.Parts.Any(p => p.Beds.Exists(b => o.CropOf(b) is not null)))) : [later.FirstOrDefault()]
                   let stays = use.Plantings.Where(p => p.IsIn(place.Home, place.Patch) && (halves ? p.PlantedAt is not null && !Over(p) && next.Parts.Any(o => o.Beside == p.Crop && !o.Beds.Exists(p.Beds.Contains)) : Keeps(p))).SelectMany(p => p.Beds).ToHashSet()
                   where next is not null || stays.Count > 0
                   select new PlannedPatch(place.Home, place.Patch, next is null ? DateTimeOffset.MaxValue : next.From > now ? next.From : now, next?.Step ?? 0, b => next?.CropOf(b), b => next?.SoilOf(b) ?? 0) { Stays = stays, Half = halves, Endless = use.Keeps },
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
            return use.Idle || Done || due >= now ? TimeSpan.Zero : now - due;
        }
    }

    /// <summary>Gets when the last crop of a patch is surely ready that's harvested then, or null when nobody knows.</summary>
    /// <param name="sowing">What was planted there.</param>
    public DateTimeOffset? ReadyAt(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        return sowing.Parts.Where(p => !Waits(p)).SelectMany(Standing).Max(b => b.RipeBy);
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

    /// <summary>Gets how many Fish Meals what grows is still to get.</summary>
    public int Meals => use.Plantings.Sum(p => Standing(p).Sum(b => Feeding(p, b).Meals));

    /// <summary>Gets when a crop in the ground is likely to be ripe with the Fish Meals that it's still to get, and how many those are.</summary>
    /// <param name="planting">The crop.</param>
    /// <param name="bed">Its bed.</param>
    public (DateTimeOffset? Ready, int Meals) Feeding(CrossPlanting planting, Bed bed)
    {
        ArgumentNullException.ThrowIfNull(planting);
        ArgumentNullException.ThrowIfNull(bed);
        return HomeOf(planting.Home)?.Garden is not null ? FishMeal.Left(bed, planting.Adopted || use.Rests || Stored(planting.Home, planting.Patch) ? CrossFeeding.None : use.Strategy.Feeds, now) : (bed.ReadyAt, 0);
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
        if ((!planting.Stays && planting.Pace == CrossPace.Whole) || planting.PlantedAt is null || Over(planting))
        {
            return false;
        }

        // Of two halves the one goes first that's planted again first, and the other stands beside it until then.
        if (!planting.Stays)
        {
            return (planting.Pace == CrossPace.Halves && Halves(planting).Any(Grows)) || HalfDone(planting).Any() || Partners(planting);
        }

        // What's crossed beside it is harvested first: what comes out decides how it goes on.
        if (use.Plantings.Exists(p => p != planting && !p.Stays && p.PlantedAt is not null && p.Beside == planting.Crop && p.IsIn(planting.Home, planting.Patch) && !Over(p)))
        {
            return true;
        }

        return Partners(planting);
    }

    // What's planted next in its patch is crossed with it. A paused plan doesn't go on there, and other plans may need its beds.
    private bool Partners(CrossPlanting planting) =>
        !Done && !use.Idle
        && (Later.FirstOrDefault(s => (s.Home, s.Patch) == (planting.Home, planting.Patch)) is { } next
            ? next.Parts.Any(p => p.Beside == planting.Crop) && !next.Parts.Any(p => p.Beds.Exists(planting.Beds.Contains))

            // One that keeps growing knows what's planted for a week ahead. Something comes beside it after that.
            : use.Keeps && planting.Stays);

    // The other half that was planted on the same visit, while it stands.
    private IEnumerable<CrossPlanting> Halves(CrossPlanting planting) =>
        Done || use.Idle ? [] : use.Plantings.Where(p => p != planting && p.Crop == planting.Beside && (p.PlantedAt - planting.PlantedAt)?.Duration() < CrossOutlook.Waits && p.IsIn(planting.Home, planting.Patch) && !Over(p));

    // What was begun beside it and still lacks some of its beds.
    private IEnumerable<CrossPlanting> HalfDone(CrossPlanting planting) =>
        Done || use.Idle ? [] : use.Plantings.Where(p => p.PlantedAt > planting.PlantedAt && p.Beside == planting.Crop && p.IsIn(planting.Home, planting.Patch) && !p.Beds.Exists(planting.Beds.Contains) && Bare(p).Count > 0);

    // Some of it isn't ripe yet.
    private bool Grows(CrossPlanting planting) => Standing(planting).Any(b => BedReading.Of(b, now).State is BedState.Growing or BedState.WaterSoon or BedState.Wilting);

    // It's left standing although it could be harvested. One of two halves that still grows is harvested in its turn.
    private bool Waits(CrossPlanting planting) => Keeps(planting) && (planting.Stays || !Grows(planting));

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

    /// <summary>Gets a patch, also one that's in the storeroom, or null when it's gone.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public Planter? PlanterOf(Guid home, int patch) => HomeOf(home)?.Garden is { } garden ? garden.Planters.Find(p => p.Place == patch) ?? garden.Stored.Find(p => p.Place == patch) : null;

    /// <summary>Gets whether a patch is in the storeroom. Until it's back there's nothing to do in it.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public bool Stored(Guid home, int patch) => PlanterOf(home, patch) is { } planter && HomeOf(home)!.Garden!.Stored.Contains(planter);

    /// <summary>Gets how many of an item are left of those its shopping trips bought. What it had at the start is planted first.</summary>
    /// <param name="item">The seed or soil.</param>
    public int LeftOfTrips(uint item)
    {
        var bought = CrossTrip.Of(use).GetValueOrDefault(item).Count;
        if (bought == 0)
        {
            return 0;
        }

        var planted = item == TendPlan.Fertilizer ? use.Plantings.Where(p => p.PlantedAt >= use.CountsFrom).Sum(p => p.Fed.Values.Sum()) : use.Plantings.Where(p => p.PlantedAt >= use.CountsFrom && !p.Adopted).Sum(p => (!p.Crossed && Crops.Find(p.Crop)?.Seed == item ? p.Beds.Count + p.Temporary.Count - Bare(p).Count : 0)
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
        var sown = use.Plantings.Where(p => p.PlantedAt >= use.CountsFrom && !p.Adopted && p.Crop == crop).Sum(p => p.Beds.Count + p.Temporary.Count - Bare(p).Count);
        return Math.Max(0, held(seed) + sown - use.Had.GetValueOrDefault(seed) - Gave(log).GetValueOrDefault(crop));
    }

    /// <summary>Gets how many seeds of each crop its own harvests gave: all of them, or this month's when it keeps growing.</summary>
    /// <param name="log">What the player's harvests gave, or null.</param>
    public IReadOnlyDictionary<int, int> Gave(HarvestLog? log) =>
        (log is null
            ? use.Plantings.Where(p => !p.Grows && !(p.HarvestedAt < use.CountsFrom)).Select(p => (Crop: p.Gives, Count: p.Got ?? 0))
            : Harvests(log).Where(h => h.At >= use.CountsFrom).SelectMany(h => h.Seeds.Select(s => (Crop: s.Key, Count: s.Value))))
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
        // The player took back that it was planted.
        var never = Sowings.Where(Never).SelectMany(s => s.Parts).ToList();
        never.ForEach(p => (p.PlantedAt, p.Since) = (null, null));

        // One that was thought to be harvested still stands, when they took that back.
        var stands = use.Plantings.FindAll(p => p.HarvestedAt is not null && StandsAfterAll(p));
        foreach (var planting in stands)
        {
            Count(planting, null, [], 0);
        }

        // What its beds got is only seen while they stand.
        var changed = false;
        foreach (var planting in use.Plantings.Where(p => p is { PlantedAt: not null, HarvestedAt: null, Adopted: false }))
        {
            foreach (var bed in Standing(planting).Where(b => b.Fertilized > planting.Fed.GetValueOrDefault(b.Number)))
            {
                (planting.Fed[bed.Number], changed) = (bed.Fertilized, true);
            }
        }

        // First what's over: the next one may grow the same crops there.
        var over = use.Plantings.FindAll(p => p.HarvestedAt is null && Over(p));
        foreach (var planting in over)
        {
            // The two crops of a cross are seldom ripe on the same day, so it's often harvested on two visits.
            var gave = Gave(planting, log);
            Count(planting, now, gave, gave.Count == 0 ? planting.Beds.Count : 0);
        }

        // What some beds gave while others still grow is there already.
        foreach (var planting in use.Plantings.Where(p => p is { Grows: true, PlantedAt: not null, HarvestedAt: null }))
        {
            var (before, gave) = (planting.Counts, Gave(planting, log).Sum(b => b.Crops));
            (planting.SoFar, changed) = (gave, changed || gave != before);
            use.Grown += planting.Counts - before;
        }

        // The crops that stay are a harvest of their own.
        List<CrossSowing> harvested =
        [
            .. from sowing in Sowings
               from part in new[] { sowing.Passing, [.. sowing.Parts.Except(sowing.Passing)] }
               where part.Any(over.Contains) && part.All(p => p.HarvestedAt is not null)
               select new CrossSowing(part),
        ];
        var found = changed || never.Count + stands.Count + over.Count > 0;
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

    /// <summary>The player set right what a bed gave. What the plan got from it is counted anew.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    /// <param name="bed">The bed's number.</param>
    /// <param name="crop">The crop that was harvested.</param>
    /// <param name="at">When that was.</param>
    /// <param name="log">What the player's harvests gave.</param>
    /// <returns>The harvest it belongs to, or null when that isn't one of the plan, or isn't over yet.</returns>
    public CrossSowing? Recount(Guid home, int patch, int bed, int crop, DateTimeOffset at, HarvestLog log)
    {
        if (use.Plantings.LastOrDefault(p => p is { PlantedAt: not null, HarvestedAt: not null } && p.IsIn(home, patch) && p.Crop == crop && p.Beds.Contains(bed) && Begun(p) < at && !(Again(p, bed) < at)) is not { } planting)
        {
            return null;
        }

        var gave = Gave(planting, log);
        Count(planting, planting.HarvestedAt, gave, planting.Unseen > 0 || gave.Count == 0 ? planting.Beds.Except(gave.Select(g => g.Bed)).Count() : 0);
        return Sowings.First(s => s.Parts.Contains(planting));
    }

    /// <summary>The player set right when crops in a patch were planted. Those of the plan stay its own.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    /// <param name="before">Its beds as they were before.</param>
    public void Moved(Guid home, Planter planter, Func<int, Bed> before)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(before);
        foreach (var sowing in Sowings.Where(s => (s.Home, s.Patch) == (home, planter.Place)))
        {
            var parts = sowing.Parts.Where(p => p is { PlantedAt: not null, HarvestedAt: null }).ToList();
            var stands = planter.Beds.FindAll(b => b.Look != BedLook.Empty && b.PlantedAt is not null && parts.Exists(p => b.Crop == p.Crop && Stands(p, before(b.Number))));
            if (stands.TrueForAll(b => b.PlantedAt == before(b.Number).PlantedAt))
            {
                continue;
            }

            // With all of its beds planted, that's when it was. Otherwise the bare ones still have to be told from harvested ones.
            var first = stands.Min(b => b.PlantedAt);
            foreach (var part in parts)
            {
                part.Since = first < Begun(part) ? first : part.Since;
                part.PlantedAt = stands.Count == parts.Sum(p => p.Beds.Count) ? first : part.PlantedAt;
            }
        }
    }

    // Writes down what a harvest gave, or that there was none after all.
    private void Count(CrossPlanting planting, DateTimeOffset? at, List<BedHarvest> gave, int unseen)
    {
        var before = Counts(planting);
        planting.HarvestedAt = at;
        planting.Got = gave.Count == 0 ? null : gave.Sum(b => planting.Grows ? b.Crops : b.Seed == planting.Gives ? 1 : 0);
        (planting.Tried, planting.Unseen) = planting.Grows ? (0, unseen) : (gave.Count(b => b.Crosses), 0);
        use.Grown += Counts(planting) - before;

        // It isn't done when there are fewer than the player was told.
        use.DoneAt = use is { Crops: true, Keeps: false } && Counts(planting) < before && use.Ready < use.Wanted ? null : use.DoneAt;
    }

    // How many of what the plan is for it gave. One for a number of seeds counts those in the bags instead.
    private int Counts(CrossPlanting planting) => use is { Keeps: true, Crops: false } ? planting is { Grows: false, HarvestedAt: not null } && planting.Gives == use.Target ? planting.Got ?? 0 : 0 : planting.Counts;

    // What the beds of a planting gave: all harvests until the plan planted there again. What was harvested in the same moment
    // as a crop was planted is the one before it.
    private List<BedHarvest> Gave(CrossPlanting planting, HarvestLog? log) => log is null ? [] :
        [.. Harvests(log).Where(h => planting.IsIn(h.Home, h.Place)).SelectMany(h => h.Each).Where(b => b.Crop == planting.Crop && planting.Beds.Contains(b.Bed) && b.At > Begun(planting) && !(Again(planting, b.Bed) < b.At))];

    // When the first of its crops can have been planted.
    private static DateTimeOffset? Begun(CrossPlanting planting) => planting.Since ?? planting.PlantedAt;

    // When the plan planted in one of its beds again, or null when it hasn't.
    private DateTimeOffset? Again(CrossPlanting planting, int bed) =>
        use.Plantings.Where(p => p != planting && p.PlantedAt > planting.PlantedAt && p.IsIn(planting.Home, planting.Patch) && p.Beds.Contains(bed)).Min(p => p.PlantedAt);

    // A patch that made way for another one took its crops along.
    private bool StandsAfterAll(CrossPlanting planting) =>
        !Stored(planting.Home, planting.Patch) && PlanterOf(planting)?.Beds.Exists(b => Stands(planting, b) && b.PlantedAt < planting.HarvestedAt && !(Again(planting, b.Number) <= b.PlantedAt)) == true;

    // What was planted at once with a crop, itself included.
    private IEnumerable<CrossPlanting> AtOnce(CrossPlanting planting) => use.Plantings.Where(p => p.PlantedAt is not null && (p.Step, p.Half) == (planting.Step, planting.Half) && p.IsIn(planting.Home, planting.Patch));

    // Nothing has been planted in any of its beds since it's said to have been.
    private bool Never(CrossSowing sowing) => sowing.PlantedAt is not null && sowing.Parts.SelectMany(AtOnce).All(p => p is { PlantedAt: not null, HarvestedAt: null } && PlanterOf(p) is { } planter
        && planter.Beds.Where(b => p.Beds.Contains(b.Number)).All(b => (b.Look == BedLook.Empty ? b.EmptySince : b.PlantedAt) < Begun(p)));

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
        var patches = use.Plantings.Where(p => p.Home == home.Id && !Over(p) && !Stored(p.Home, p.Patch)).Select(p => p.Patch).ToHashSet();
        if (patches.Count == 0)
        {
            return CrossTending.None;
        }

        List<TendStep> steps = [];
        var lacks = 0u;
        foreach (var number in patches.OrderBy(p => (p < 0, Math.Abs(p))).Where(p => !use.Rests && use.Asks is null && mine?.Invoke(home.Id, p) != false))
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

        return new(patches, steps, lacks) { After = After(home).ToHashSet(), Feeds = Hungry(home).Take(Math.Max(0, held(TendPlan.Fertilizer))).ToHashSet() };
    }

    /// <summary>Gets the beds of a garden whose crops the plan fertilises now, when the player is there.</summary>
    /// <param name="home">The home.</param>
    public IEnumerable<Bed> Hungry(Estate home) =>
        from planting in use.Rests ? [] : use.Plantings
        where planting is { PlantedAt: not null, HarvestedAt: null, Adopted: false } && planting.Home == home?.Id && !Stored(planting.Home, planting.Patch)
        from bed in Standing(planting)
        where FishMeal.Due(bed, use.Strategy.Feeds, now)
        select bed;

    /// <summary>Gets the same as work to do.</summary>
    /// <param name="home">The home.</param>
    public IReadOnlyList<TendStep> Feeds(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return [.. Hungry(home).Select(b => new TendStep(home.Garden!.Planters.First(p => p.Beds.Contains(b)), b, TendJob.Fertilize, b.Growing))];
    }

    // Of two crops that are ripe together, the second is harvested when the plan has decided what the first one's beds get.
    private IEnumerable<Bed> After(Estate home) =>
        from planting in use.Plantings
        where planting.Home == home.Id && planting is { PlantedAt: not null, Pace: not CrossPace.Whole } && !Over(planting) && !Waits(planting) && !Grows(planting)
        group planting by planting.Patch into patch
        from second in patch.Skip(1)
        from bed in Standing(second)
        select bed;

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
        foreach (var sowing in Sowings.Where(s => s.Home == home.Id && s.PlantedAt is not null && !use.Rests && !Stored(s.Home, s.Patch)))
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
    private IEnumerable<Harvest> Harvests(HarvestLog log) => log.Latest.Where(h => h.At >= use.StartedAt && use.Plantings.Exists(p => p.PlantedAt is not null && p.IsIn(h.Home, h.Place)));

    private Planter? PlanterOf(CrossPlanting planting) => PlanterOf(planting.Home, planting.Patch);

    // What a patch is at: the beds that were begun there, or the next ones once it's time for them. What's ready at that home
    // can count as harvested, and what the player plants early counts too.
    private CrossSowing? Turn(Guid home, int patch, bool harvests = false, bool begins = false)
    {
        var there = Sowings.Where(s => (s.Home, s.Patch) == (home, patch)).ToList();
        if (use.Plantings.Exists(p => p.IsIn(home, patch) && Bare(p).Count > 0) && there.Find(s => s.PlantedAt is not null && !Passed(s) && Whole(s).Parts.Any(p => Bare(p).Count > 0)) is { } begun)
        {
            return Whole(begun);
        }

        if (there.Find(s => s.PlantedAt is null) is not { } next)
        {
            return null;
        }

        // Other crops of the plan may still stand in its beds. Of a crop that stayed, one bed may go before the others.
        var stands = there.SelectMany(s => s.Parts).Where(p => p.PlantedAt is not null && !Over(p)).ToList();
        return stands.Exists(p => Standing(p).Any(b => next.CropOf(b.Number) is not null) && !(harvests && Over(p, home))) ? null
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
    /// Gets what a patch is planted with: both crops that went in at once, also when each is harvested by itself, and the beds
    /// that crops of an earlier visit still lack. Those stay for what's crossed beside them, and nothing crosses in a bed of
    /// theirs that was left bare.
    /// </summary>
    /// <param name="sowing">What's planted there.</param>
    public CrossSowing Whole(CrossSowing sowing)
    {
        ArgumentNullException.ThrowIfNull(sowing);
        if (sowing is { PlantedAt: not null, Parts: [{ Pace: not CrossPace.Whole } one, ..] })
        {
            return new([.. AtOnce(one).Where(p => sowing.Parts.Contains(p) || !Over(p))]);
        }

        // Seldom something stays there from an earlier visit.
        if (!use.Plantings.Exists(p => p is { Stays: true, PlantedAt: not null, HarvestedAt: null } && p.Step < sowing.Step && p.IsIn(sowing.Home, sowing.Patch)))
        {
            return sowing;
        }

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
    private static bool Stands(CrossPlanting planting, Bed bed) => bed.Look != BedLook.Empty && bed.Crop == planting.Crop && planting.Beds.Contains(bed.Number)
        && (bed.PlantedAt >= Begun(planting) || (planting.Adopted && bed.PlantedAt is null));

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
            && (planter.Beds.Exists(b => planting.Beds.Contains(b.Number) && !Open(planting, b)) || !use.Plantings.Exists(p => (p.Step, p.Half) == (planting.Step, planting.Half) && p.IsIn(planting.Home, planting.Patch) && Left(p)));
    }

    // Someone else's crop is theirs to harvest, and the plan waits for that.
    private bool Ready(Bed bed) => !bed.ByOthers && BedReading.Of(bed, now).State is BedState.Ready or BedState.Stays;
}
